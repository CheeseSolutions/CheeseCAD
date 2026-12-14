using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

internal static class Ui
{
    public static IBrush PanelBackground => AppTheme.Brush(ThemeKeys.Surface);
    public static IBrush HeaderBrush => AppTheme.Brush(ThemeKeys.TextMuted);
    public static IBrush ErrorBrush => AppTheme.Brush(ThemeKeys.Danger);
    public static IBrush WarningBrush => AppTheme.Brush(ThemeKeys.Warning);

    public static TextBlock Header(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        Foreground = HeaderBrush,
        Margin = new Thickness(8, 10, 8, 4),
    };

    public static string Mm(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>"NewBody" → "New body".</summary>
    public static string Words(string pascal) =>
        string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

    public static string Vec(Vec3 v) => $"({Mm(v.X)}, {Mm(v.Y)}, {Mm(v.Z)})";
}

/// <summary>Bodies (with visibility toggles), sketches and construction planes.</summary>
public sealed class BrowserPanel : UserControl
{
    private readonly StackPanel _content = new();
    private readonly HashSet<string> _hidden = [];
    private readonly Dictionary<string, bool> _sketchShown = new(StringComparer.Ordinal);
    private DesignSession? _session;

    public BrowserPanel()
    {
        Content = new ScrollViewer { Content = _content };
        Background = Ui.PanelBackground;
    }

    /// <summary>Body ids the user hid.</summary>
    public IReadOnlySet<string> Hidden => _hidden;

    /// <summary>Whether a sketch is shown when the user hasn't said (Fusion: until a feature uses it).</summary>
    public Func<string, bool>? SketchShownByDefault { get; set; }

    public bool SketchShown(string sketchId) =>
        _sketchShown.TryGetValue(sketchId, out var shown) ? shown : SketchShownByDefault?.Invoke(sketchId) ?? true;

    /// <summary>A body or sketch was shown or hidden.</summary>
    public event Action? VisibilityChanged;

    /// <summary>A body was clicked (index into the session's bodies).</summary>
    public event Action<int>? BodyClicked;

    /// <summary>A sketch was double-clicked (its feature id).</summary>
    public event Action<string>? SketchEditRequested;

    /// <summary>A body (id) was renamed.</summary>
    public event Action<string, string>? BodyRenamed;

    /// <summary>A sketch (feature id) was renamed.</summary>
    public event Action<string, string>? SketchRenamed;

    public void Update(DesignSession session)
    {
        _session = session;
        // Clearing the rows can end an in-place rename (its box loses focus), which updates again:
        // run that after this one instead of inside it, or the rows are added twice.
        if (_updating)
        {
            _updateAgain = true;
            return;
        }
        _updating = true;
        try
        {
            do
            {
                _updateAgain = false;
                Rebuild(_session);
            }
            while (_updateAgain);
        }
        finally
        {
            _updating = false;
        }
    }

    private bool _updating;
    private bool _updateAgain;

    private void Rebuild(DesignSession session)
    {
        _content.Children.Clear();
        _content.Children.Add(Ui.Header("Bodies"));
        for (var i = 0; i < session.Bodies.Count; i++)
        {
            var body = session.Bodies[i].Body;
            var index = i;
            var id = body.Id;
            var row = Row(
                "shell",
                body.Name,
                !_hidden.Contains(id),
                shown =>
                {
                    if (shown)
                    {
                        _hidden.Remove(id);
                    }
                    else
                    {
                        _hidden.Add(id);
                    }
                    VisibilityChanged?.Invoke();
                },
                name => BodyRenamed?.Invoke(id, name),
                $"{body.Id} · {Ui.Mm(body.Shape.Volume)} mm³ · {body.Faces.Count} faces\nClick: select · double-click: rename",
                click: () => BodyClicked?.Invoke(index),
                edit: null);
            _content.Children.Add(row);
        }
        if (session.Bodies.Count == 0)
        {
            _content.Children.Add(Muted("none"));
        }

        if (session.Result is { } result)
        {
            var sketches = session.Document.Root.Features
                .Where(f => result.State.Sketches.ContainsKey(f.Id))
                .ToList();
            _content.Children.Add(Ui.Header("Sketches"));
            foreach (var feature in sketches)
            {
                var solution = result.State.Sketches[feature.Id].Solution;
                var status = solution?.DegreesOfFreedom switch
                {
                    null => "",
                    0 => "✓",
                    var n => $"{n} DOF",
                };
                var id = feature.Id;
                _content.Children.Add(Row(
                    "sketch",
                    feature.Name,
                    SketchShown(id),
                    shown =>
                    {
                        _sketchShown[id] = shown;
                        VisibilityChanged?.Invoke();
                    },
                    name => SketchRenamed?.Invoke(id, name),
                    $"{(status.Length == 0 ? "" : status == "✓" ? "Fully constrained · " : status + " · ")}Double-click the name: rename · the icon: edit",
                    click: null,
                    edit: () => SketchEditRequested?.Invoke(id),
                    suffix: status));
            }
            var planes = session.Document.Root.Features.Where(f => result.State.Planes.ContainsKey(f.Id)).ToList();
            if (planes.Count > 0)
            {
                _content.Children.Add(Ui.Header("Construction"));
                foreach (var plane in planes)
                {
                    _content.Children.Add(Item("plane", plane.Name));
                }
            }
        }
    }

    /// <summary>
    /// A browser row: visibility eye, icon, name and a faint status after it. Double-clicking the
    /// name renames it in place (as does the context menu's Rename); double-clicking the icon edits.
    /// </summary>
    private StackPanel Row(string icon, string name, bool shown, Action<bool> setShown, Action<string> rename, string tip,
        Action? click, Action? edit, string suffix = "")
    {
        void Toggle()
        {
            setShown(!shown);
            if (_session is { } session)
            {
                Update(session);
            }
        }
        var eye = new Border
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(6, 0, 2, 0),
            CornerRadius = new CornerRadius(3),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = Icons.Make(shown ? "shown" : "hidden", 14),
            Opacity = shown ? 0.85 : 0.45,
        };
        eye.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        eye.Child.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(eye, shown ? "Hide" : "Show");
        eye.PointerEntered += (_, _) => eye.Opacity = 1;
        eye.PointerExited += (_, _) => eye.Opacity = shown ? 0.85 : 0.45;
        eye.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(eye).Properties.IsLeftButtonPressed)
            {
                Toggle();
                e.Handled = true;
            }
        };
        var image = Icons.Make(icon, 16);
        image.VerticalAlignment = VerticalAlignment.Center;
        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        label.Inlines!.Add(new Run(name));
        if (suffix.Length > 0)
        {
            // Status, not part of the name: faint, smaller, italic.
            label.Inlines.Add(new Run("  " + suffix)
            {
                Foreground = AppTheme.Brush(ThemeKeys.TextMuted),
                FontStyle = FontStyle.Italic,
                FontSize = 11,
            });
        }
        ToolTip.SetTip(label, tip);
        // Hidden items fade, as in the viewport they're gone.
        image.Opacity = shown ? 1 : 0.45;
        label.Opacity = shown ? 1 : 0.55;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Children = { eye, image, label } };

        void StartRename()
        {
            // Fluent's TextBox is 32 px tall with its text at the top: size it to the row instead.
            var box = new TextBox
            {
                Text = name,
                MinWidth = 140,
                MinHeight = 0,
                FontSize = 12,
                Padding = new Thickness(4, 2),
                Margin = new Thickness(2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                AcceptsReturn = false,
            };
            var done = false;
            void Finish(bool keep)
            {
                if (done)
                {
                    return;
                }
                done = true;
                var text = box.Text?.Trim() ?? "";
                if (keep && text.Length > 0 && text != name)
                {
                    rename(text);
                }
                else if (_session is { } session)
                {
                    Update(session);
                }
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    Finish(e.Key == Key.Enter);
                    e.Handled = true;
                }
            };
            // Commit when focus really goes elsewhere. Decide after the event: the press that
            // started the rename (a double-click) can still move focus once, right after it opens.
            var opened = DateTime.UtcNow;
            box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (done || box.IsFocused)
                {
                    return;
                }
                if (box.IsAttachedToVisualTree() && DateTime.UtcNow - opened < TimeSpan.FromMilliseconds(500))
                {
                    box.Focus();
                    return;
                }
                Finish(true);
            });
            row.Children[row.Children.IndexOf(label)] = box;
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Loaded);
        }

        if (click is not null)
        {
            label.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(label).Properties.IsLeftButtonPressed)
                {
                    click();
                    e.Handled = true;
                }
            };
        }
        label.DoubleTapped += (_, e) =>
        {
            StartRename();
            e.Handled = true;
        };
        var menu = new ContextMenu();
        if (edit is not null)
        {
            image.DoubleTapped += (_, e) =>
            {
                edit();
                e.Handled = true;
            };
            var editItem = new MenuItem { Header = "Edit" };
            editItem.Click += (_, _) => edit();
            menu.Items.Add(editItem);
        }
        var renameItem = new MenuItem { Header = "Rename" };
        renameItem.Click += (_, _) => StartRename();
        menu.Items.Add(renameItem);
        var toggle = new MenuItem { Header = shown ? "Hide" : "Show" };
        toggle.Click += (_, _) => Toggle();
        menu.Items.Add(toggle);
        row.ContextMenu = menu;
        return row;
    }

    private static StackPanel Item(string icon, string text)
    {
        var image = Icons.Make(icon, 16);
        image.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(12, 2, 8, 2),
            Background = Brushes.Transparent,
            Children = { image, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
        };
    }

    private static TextBlock Muted(string text) => new() { Text = text, Margin = new Thickness(12, 2), Foreground = AppTheme.Brush(ThemeKeys.TextMuted) };
}

/// <summary>Editable parameter table: name, expression, value.</summary>
public sealed class ParametersPanel : UserControl
{
    private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(8, 0) };
    private readonly StackPanel _root = new();
    private DesignSession? _session;

    public ParametersPanel()
    {
        _root.Children.Add(Ui.Header("Parameters"));
        _root.Children.Add(_grid);
        Content = _root;
    }

    /// <summary>Reports problems with an edit (e.g. a bad expression).</summary>
    public event Action<string>? Message;

    public void Update(DesignSession session)
    {
        _session = session;
        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        ParameterValues? values = null;
        string? error = null;
        try
        {
            values = session.Document.EvaluateParameters();
        }
        catch (Exception e) when (e is ModelException or ExpressionException)
        {
            error = e.Message;
        }

        var row = 0;
        foreach (var parameter in session.Document.Parameters)
        {
            AddRow(row++, parameter.Name, parameter.Expression.Text, values?.All.GetValueOrDefault(parameter.Name).ToString() ?? "?", parameter.Comment);
        }
        // Empty row to add a parameter.
        AddNewRow(row++);
        if (error is not null)
        {
            _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = error, Foreground = Ui.ErrorBrush, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(text, row);
            Grid.SetColumnSpan(text, 3);
            _grid.Children.Add(text);
        }
    }

    private void AddRow(int row, string name, string expression, string value, string? comment)
    {
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var label = new TextBlock
        {
            Text = name,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            Background = Brushes.Transparent,
        };
        ToolTip.SetTip(label, comment is null ? "Double-click to rename" : $"{comment}\nDouble-click to rename");
        void StartRename()
        {
            var nameBox = new TextBox { Text = name, MinWidth = 70, MinHeight = 24, FontSize = 12, Padding = new Thickness(4, 1), Margin = new Thickness(0, 1, 8, 1), VerticalContentAlignment = VerticalAlignment.Center };
            var done = false;
            void Finish(bool keep)
            {
                if (done)
                {
                    return;
                }
                done = true;
                var text = nameBox.Text?.Trim() ?? "";
                if (keep && text.Length > 0 && text != name)
                {
                    Rename(name, text);
                }
                else
                {
                    Update(_session!);
                }
            }
            nameBox.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    Finish(e.Key == Key.Enter);
                    e.Handled = true;
                }
            };
            nameBox.LostFocus += (_, _) => Finish(true);
            _grid.Children[_grid.Children.IndexOf(label)] = nameBox;
            Place(nameBox, row, 0, add: false);
            Dispatcher.UIThread.Post(() =>
            {
                nameBox.Focus();
                nameBox.SelectAll();
            }, DispatcherPriority.Loaded);
        }
        label.DoubleTapped += (_, e) =>
        {
            StartRename();
            e.Handled = true;
        };
        var renameItem = new MenuItem { Header = "Rename" };
        renameItem.Click += (_, _) => StartRename();
        var deleteItem = new MenuItem { Header = "Delete" };
        deleteItem.Click += (_, _) => Delete(name);
        label.ContextMenu = new ContextMenu { Items = { renameItem, deleteItem } };
        var box = new TextBox
        {
            Text = expression,
            MinWidth = 60,
            MinHeight = 24,
            Margin = new Thickness(0, 1),
            FontSize = 12,
            Padding = new Thickness(4, 1),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        void Commit()
        {
            var text = box.Text?.Trim() ?? "";
            if (text.Length == 0 || text == expression)
            {
                box.Text = expression;
                return;
            }
            Change($"Change {name}", name, text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = expression;
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => Commit();
        var result = new TextBlock
        {
            Text = value == expression ? "" : value,
            Foreground = AppTheme.Brush(ThemeKeys.TextMuted),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            FontSize = 12,
        };
        Place(label, row, 0);
        Place(box, row, 1);
        Place(result, row, 2);
    }

    private void AddNewRow(int row)
    {
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var name = new TextBox { PlaceholderText = "name", MinWidth = 70, MinHeight = 24, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12, Padding = new Thickness(4, 2), Margin = new Thickness(0, 4, 8, 0) };
        var expression = new TextBox { PlaceholderText = "= expression, Enter to add", MinHeight = 24, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12, Padding = new Thickness(4, 2), Margin = new Thickness(0, 4, 0, 0) };
        expression.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }
            e.Handled = true;
            var n = name.Text?.Trim() ?? "";
            var x = expression.Text?.Trim() ?? "";
            if (!ParameterEvaluator.IsValidName(n))
            {
                Message?.Invoke($"'{n}' isn't a valid parameter name.");
                return;
            }
            if (_session!.Document.Parameters.Any(p => p.Name == n))
            {
                Message?.Invoke($"There already is a parameter '{n}'.");
                return;
            }
            Change($"Add {n}", n, x.Length == 0 ? "0 mm" : x);
        };
        Place(name, row, 0);
        Place(expression, row, 1);
        Grid.SetColumnSpan(expression, 2);
    }

    private void Rename(string name, string newName)
    {
        var session = _session!;
        if (!ParameterEvaluator.IsValidName(newName))
        {
            Message?.Invoke($"'{newName}' isn't a valid parameter name.");
            Update(session);
            return;
        }
        if (session.Document.Parameters.Any(p => p.Name == newName))
        {
            Message?.Invoke($"There already is a parameter '{newName}'.");
            Update(session);
            return;
        }
        session.Edit($"Rename {name} to {newName}", d => d.RenameParameter(name, newName));
    }

    private void Delete(string name)
    {
        var session = _session!;
        if (session.Document.ParameterUsers(name) is { Count: > 0 } users)
        {
            Message?.Invoke($"Can't delete {name}: {string.Join(", ", users)} use{(users.Count == 1 ? "s" : "")} it.");
            return;
        }
        session.Edit($"Delete {name}", d => d.RemoveParameter(name));
    }

    private void Change(string undoName, string name, string expression)
    {
        var session = _session!;
        // Validate on a copy first so a bad expression never reaches the document.
        try
        {
            var trial = Document.FromJson(session.Document.ToJson());
            trial.SetParameter(name, expression);
            trial.EvaluateParameters();
        }
        catch (Exception e) when (e is ModelException or ExpressionException or System.Text.Json.JsonException)
        {
            Message?.Invoke($"{name}: {e.Message}");
            Update(session);
            return;
        }
        session.Edit(undoName, d => d.SetParameter(name, expression));
    }

    private void Place(Control control, int row, int column, bool add = true)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        if (add)
        {
            _grid.Children.Add(control);
        }
    }
}

/// <summary>Details of the current selection (or of a feature clicked in the timeline).</summary>
public sealed class PropertiesPanel : UserControl
{
    private readonly SelectableTextBlock _text = new() { Margin = new Thickness(8, 0, 8, 8), TextWrapping = TextWrapping.Wrap, FontSize = 12 };

    public PropertiesPanel()
    {
        Content = new StackPanel { Children = { Ui.Header("Selection"), _text } };
    }

    public void ShowText(string text) => _text.Text = text;

    public void ShowSelection(DesignSession session, IReadOnlyCollection<PickId> selection)
    {
        if (selection.Count == 0)
        {
            _text.Text = "Nothing selected.\nClick faces, edges or vertices; Ctrl/Shift-click adds.";
            return;
        }
        var text = new StringBuilder();
        foreach (var id in selection.Take(8))
        {
            Describe(session, id, text);
            text.AppendLine();
        }
        if (selection.Count > 8)
        {
            text.AppendLine($"… and {selection.Count - 8} more");
        }
        Summarise(session, selection, text);
        _text.Text = text.ToString().TrimEnd();
    }

    private static void Describe(DesignSession session, PickId id, StringBuilder text)
    {
        if (id.Body >= session.Bodies.Count)
        {
            return;
        }
        var body = session.Bodies[id.Body].Body;
        switch (id.Kind)
        {
            case PickKind.Body:
                var b = body.Shape.Bounds;
                text.AppendLine($"{body.Name} ({body.Id})");
                text.AppendLine($"  volume {Ui.Mm(body.Shape.Volume)} mm³, area {Ui.Mm(body.Shape.Area)} mm²");
                text.AppendLine($"  size {Ui.Mm(b.Size.X)} × {Ui.Mm(b.Size.Y)} × {Ui.Mm(b.Size.Z)} mm");
                text.AppendLine($"  {body.Faces.Count} faces, {body.Edges.Count} edges");
                break;
            case PickKind.Face when id.Index < body.Faces.Count:
                var face = body.Faces[id.Index];
                text.AppendLine($"{body.Name} · face {id.Index} · {face.Type}");
                text.AppendLine($"  area {Ui.Mm(face.Area)} mm²");
                if (face.Type == SurfaceType.Plane)
                {
                    text.AppendLine($"  normal {Ui.Vec(face.Normal)}");
                }
                else if (face.Radius > 0)
                {
                    text.AppendLine($"  radius {Ui.Mm(face.Radius)} mm, axis {Ui.Vec(face.Axis)}");
                }
                // Topological names: which feature made this face, and how.
                foreach (var name in body.FaceNames[id.Index].Order(StringComparer.Ordinal))
                {
                    var slash = name.IndexOf('/');
                    var feature = slash > 0 ? session.FeatureName(name[..slash]) : "";
                    text.AppendLine($"  ⟨{name}⟩ {feature} {(slash > 0 ? name[(slash + 1)..] : "")}");
                }
                break;
            case PickKind.Edge when id.Index < body.Edges.Count:
                var edge = body.Edges[id.Index];
                text.AppendLine($"{body.Name} · edge {id.Index} · {edge.Type}");
                text.AppendLine($"  length {Ui.Mm(edge.Length)} mm");
                if (edge.Radius > 0)
                {
                    text.AppendLine($"  radius {Ui.Mm(edge.Radius)} mm");
                }
                text.AppendLine($"  between faces {edge.Face1} and {edge.Face2}");
                break;
            case PickKind.Vertex:
                var vertices = body.Shape.Vertices();
                if (id.Index < vertices.Length)
                {
                    text.AppendLine($"{body.Name} · vertex {id.Index}");
                    text.AppendLine($"  at {Ui.Vec(vertices[id.Index])}");
                }
                break;
        }
    }

    /// <summary>Quick measurements for multi-selections.</summary>
    private static void Summarise(DesignSession session, IReadOnlyCollection<PickId> selection, StringBuilder text)
    {
        if (selection.Count < 2)
        {
            return;
        }
        var faces = selection.Where(s => s.Kind == PickKind.Face).ToList();
        var edges = selection.Where(s => s.Kind == PickKind.Edge).ToList();
        var vertices = selection.Where(s => s.Kind == PickKind.Vertex).ToList();
        text.AppendLine("Measure");
        if (faces.Count > 1)
        {
            text.AppendLine($"  total area {Ui.Mm(faces.Sum(f => session.Bodies[f.Body].Body.Faces[f.Index].Area))} mm²");
        }
        if (edges.Count > 1)
        {
            text.AppendLine($"  total length {Ui.Mm(edges.Sum(e => session.Bodies[e.Body].Body.Edges[e.Index].Length))} mm");
        }
        if (selection.Count == 2 && selection.All(p => p.Body < session.Bodies.Count))
        {
            try
            {
                var targets = selection.Select(p => p.Kind switch
                {
                    PickKind.Face => new MeasureTarget(session.Bodies[p.Body].Body, TopologyKind.Face, p.Index),
                    PickKind.Edge => new MeasureTarget(session.Bodies[p.Body].Body, TopologyKind.Edge, p.Index),
                    PickKind.Vertex => new MeasureTarget(session.Bodies[p.Body].Body, TopologyKind.Vertex, p.Index),
                    _ => MeasureTarget.Whole(session.Bodies[p.Body].Body),
                }).ToList();
                foreach (var (label, value) in Model.Measure.Of(targets))
                {
                    text.AppendLine($"  {label.ToLowerInvariant()} {value}");
                }
            }
            catch (KernelException e)
            {
                text.AppendLine($"  ({e.Message})");
            }
        }
    }
}

/// <summary>
/// The feature timeline along the bottom, Fusion style. Drag a feature to reorder it,
/// drag the amber marker to roll back; double-click edits.
/// </summary>
public sealed class TimelineStrip : UserControl
{
    private const double DragThreshold = 6;
    private static IBrush MarkerBrush => AppTheme.Brush(ThemeKeys.Accent);
    private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(6, 4) };
    private readonly List<(Feature Feature, Control Item)> _features = [];
    private Border _marker = new();
    private Control? _pressed;
    private Point _pressedAt;
    private bool _dragging;

    public TimelineStrip()
    {
        Content = new ScrollViewer
        {
            Content = _items,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Background = Ui.PanelBackground;
    }

    public event Action<Feature>? FeatureClicked;
    public event Action<Feature>? SuppressToggled;
    public event Action<Feature>? DeleteRequested;

    /// <summary>Double-click or "Edit" on a feature.</summary>
    public event Action<Feature>? EditRequested;

    /// <summary>A feature dragged to a new timeline index.</summary>
    public event Action<Feature, int>? MoveRequested;

    /// <summary>The roll-back marker moved: features from this index on are rolled back (null = end).</summary>
    public event Action<int?>? MarkerMoved;

    public void Update(DesignSession session)
    {
        _items.Children.Clear();
        _features.Clear();
        var statuses = session.Result?.Features.ToDictionary(f => f.FeatureId) ?? [];
        var root = session.Document.Root;
        var active = root.ActiveCount;
        _marker = new Border
        {
            Width = 5,
            Background = MarkerBrush,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(2, 0),
            Cursor = new Cursor(StandardCursorType.SizeWestEast),
        };
        ToolTip.SetTip(_marker, "Roll-back marker: drag to roll the timeline back or forward");
        Hook(_marker, null);

        for (var index = 0; index < root.Features.Count; index++)
        {
            if (index == active)
            {
                _items.Children.Add(_marker);
            }
            var feature = root.Features[index];
            var status = statuses.GetValueOrDefault(feature.Id);
            var problem = status?.State is FeatureState.Error or FeatureState.Warning;
            var problemBrush = status?.State == FeatureState.Error ? Ui.ErrorBrush : Ui.WarningBrush;
            var content = new Grid
            {
                Children =
                {
                    new StackPanel
                    {
                        Children =
                        {
                            Icon(feature),
                            new TextBlock { Text = feature.Name, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center },
                        },
                    },
                    new TextBlock
                    {
                        Text = status?.State == FeatureState.Error ? "✖" : "⚠",
                        Foreground = problemBrush,
                        FontSize = 10,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        IsVisible = problem,
                    },
                },
            };
            var item = new Border
            {
                Child = content,
                BorderBrush = problem ? problemBrush : AppTheme.Brush(ThemeKeys.BorderStrong),
                BorderThickness = new Thickness(problem ? 2 : 1),
                Background = AppTheme.Brush(ThemeKeys.Raised),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 2),
                MinWidth = 58,
                Opacity = feature.Suppressed || index >= active ? 0.4 : 1,
            };
            var tip = $"{feature.DisplayType} {feature.Name} ({feature.Id})";
            if (index >= active)
            {
                tip += "\nRolled back (after the marker)";
            }
            if (status is not null)
            {
                tip += $"\n{status.State}, {status.Duration.TotalMilliseconds:F1} ms{(status.FromCache ? " (cached)" : "")}";
                if (status.Message is not null)
                {
                    tip += "\n" + status.Message;
                }
                if (problem)
                {
                    tip += "\nDouble-click to edit and repair its references.";
                }
            }
            ToolTip.SetTip(item, tip);
            Hook(item, feature);

            var edit = new MenuItem { Header = feature is SketchFeature ? "Edit sketch" : "Edit" };
            edit.Click += (_, _) => EditRequested?.Invoke(feature);
            var rollHere = new MenuItem { Header = "Roll back to here" };
            var position = index + 1;
            rollHere.Click += (_, _) => MarkerMoved?.Invoke(position >= root.Features.Count ? null : position);
            var rollEnd = new MenuItem { Header = "Roll to end", IsEnabled = root.Marker is not null };
            rollEnd.Click += (_, _) => MarkerMoved?.Invoke(null);
            var suppress = new MenuItem { Header = feature.Suppressed ? "Unsuppress" : "Suppress" };
            suppress.Click += (_, _) => SuppressToggled?.Invoke(feature);
            var delete = new MenuItem { Header = "Delete" };
            delete.Click += (_, _) => DeleteRequested?.Invoke(feature);
            item.ContextMenu = new ContextMenu { Items = { edit, new Separator(), rollHere, rollEnd, new Separator(), suppress, delete } };
            _features.Add((feature, item));
            _items.Children.Add(item);
        }
        if (active >= root.Features.Count)
        {
            _items.Children.Add(_marker);
        }
    }

    private void Hook(Control control, Feature? feature)
    {
        control.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
            {
                return;
            }
            if (feature is not null && e.ClickCount == 2)
            {
                EditRequested?.Invoke(feature);
                e.Handled = true;
                return;
            }
            _pressed = control;
            _pressedAt = e.GetPosition(_items);
            _dragging = false;
            e.Pointer.Capture(control);
            e.Handled = true;
        };
        control.PointerMoved += (_, e) =>
        {
            if (_pressed != control)
            {
                return;
            }
            var at = e.GetPosition(_items);
            if (!_dragging && Math.Abs(at.X - _pressedAt.X) > DragThreshold)
            {
                _dragging = true;
                control.Opacity = 0.6;
            }
            if (_dragging)
            {
                // Snap to the gap it would drop into, not the pointer: the drop is always between features.
                var gap = GapX(Slot(at.X, control), control);
                control.RenderTransform = new TranslateTransform(gap - control.Bounds.Center.X, 0);
            }
        };
        control.PointerReleased += (_, e) =>
        {
            if (_pressed != control)
            {
                return;
            }
            _pressed = null;
            e.Pointer.Capture(null);
            control.RenderTransform = null;
            if (!_dragging)
            {
                if (feature is not null)
                {
                    FeatureClicked?.Invoke(feature);
                }
                return;
            }
            var slot = Slot(e.GetPosition(_items).X, control);
            if (feature is null)
            {
                MarkerMoved?.Invoke(slot >= _features.Count ? null : slot);
            }
            else if (slot != _features.FindIndex(f => f.Feature == feature))
            {
                MoveRequested?.Invoke(feature, slot);
            }
            else
            {
                control.Opacity = 1;
            }
        };
    }

    /// <summary>The drop slot: how many features (other than the dragged one) lie left of <paramref name="x"/>.</summary>
    private int Slot(double x, Control dragged) => _features.Count(f => f.Item != dragged && f.Item.Bounds.Center.X < x);

    /// <summary>Where slot <paramref name="slot"/>'s gap is: midway between the features either side of it.</summary>
    private double GapX(int slot, Control dragged)
    {
        var others = _features.Where(f => f.Item != dragged).Select(f => f.Item.Bounds).ToList();
        if (others.Count == 0)
        {
            return dragged.Bounds.Center.X;
        }
        var gap = _items.Spacing + _marker.Width + _marker.Margin.Left + _marker.Margin.Right;
        return slot == 0 ? others[0].Left - gap / 2
            : slot >= others.Count ? others[^1].Right + gap / 2
            : (others[slot - 1].Right + others[slot].Left) / 2;
    }

    private static Control Icon(Feature feature)
    {
        var name = feature switch
        {
            PatternFeature { Kind: PatternKind.Linear } => "linear",
            PatternFeature => "circular",
            OffsetPlaneFeature => "plane",
            _ => feature.DisplayType.ToLowerInvariant(),
        };
        var icon = Icons.Make(Icons.Has(name) ? name : "sketch", 20);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        return icon;
    }
}
