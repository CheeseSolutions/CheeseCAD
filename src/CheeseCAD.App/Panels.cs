using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Rendering;

namespace CheeseCAD.App;

internal static class Ui
{
    public static readonly IBrush PanelBackground = new SolidColorBrush(Color.FromRgb(36, 38, 42));
    public static readonly IBrush HeaderBrush = new SolidColorBrush(Color.FromRgb(160, 165, 175));
    public static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(230, 90, 80));
    public static readonly IBrush WarningBrush = new SolidColorBrush(Color.FromRgb(230, 180, 60));

    public static TextBlock Header(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        Foreground = HeaderBrush,
        Margin = new Thickness(8, 10, 8, 4),
    };

    public static string Mm(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Vec(Vec3 v) => $"({Mm(v.X)}, {Mm(v.Y)}, {Mm(v.Z)})";
}

/// <summary>Bodies (with visibility toggles), sketches and construction planes.</summary>
public sealed class BrowserPanel : UserControl
{
    private readonly StackPanel _content = new();
    private readonly HashSet<string> _hidden = [];

    public BrowserPanel()
    {
        Content = new ScrollViewer { Content = _content };
        Background = Ui.PanelBackground;
    }

    /// <summary>Body ids the user hid.</summary>
    public IReadOnlySet<string> Hidden => _hidden;

    public event Action? VisibilityChanged;

    /// <summary>A body was clicked (index into the session's bodies).</summary>
    public event Action<int>? BodyClicked;

    /// <summary>A sketch was double-clicked (its feature id).</summary>
    public event Action<string>? SketchEditRequested;

    public void Update(DesignSession session)
    {
        _content.Children.Clear();
        _content.Children.Add(Ui.Header("Bodies"));
        for (var i = 0; i < session.Bodies.Count; i++)
        {
            var body = session.Bodies[i].Body;
            var index = i;
            var check = new CheckBox { IsChecked = !_hidden.Contains(body.Id), Margin = new Thickness(8, 0, 0, 0), MinWidth = 0 };
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true)
                {
                    _hidden.Remove(body.Id);
                }
                else
                {
                    _hidden.Add(body.Id);
                }
                VisibilityChanged?.Invoke();
            };
            var label = new TextBlock
            {
                Text = $"{body.Name}",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(label, $"{body.Id} · {Ui.Mm(body.Shape.Volume)} mm³ · {body.Faces.Count} faces");
            label.PointerPressed += (_, e) =>
            {
                BodyClicked?.Invoke(index);
                e.Handled = true;
            };
            _content.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { check, label } });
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
                    0 => "  ✓ fully constrained",
                    var n => $"  {n} DOF",
                };
                var item = Item(feature.Name + status);
                ToolTip.SetTip(item, "Double-click to edit");
                var id = feature.Id;
                item.DoubleTapped += (_, _) => SketchEditRequested?.Invoke(id);
                _content.Children.Add(item);
            }
            var planes = session.Document.Root.Features.Where(f => result.State.Planes.ContainsKey(f.Id)).ToList();
            if (planes.Count > 0)
            {
                _content.Children.Add(Ui.Header("Construction"));
                foreach (var plane in planes)
                {
                    _content.Children.Add(Item(plane.Name));
                }
            }
        }
    }

    private static TextBlock Item(string text) => new() { Text = text, Margin = new Thickness(12, 2, 8, 2) };

    private static TextBlock Muted(string text) => new() { Text = text, Margin = new Thickness(12, 2), Foreground = Brushes.Gray };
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
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        if (comment is not null)
        {
            ToolTip.SetTip(label, comment);
        }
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
            Foreground = Brushes.Gray,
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

    private void Place(Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        _grid.Children.Add(control);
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
        if (vertices.Count == 2)
        {
            var a = session.Bodies[vertices[0].Body].Body.Shape.Vertices()[vertices[0].Index];
            var b = session.Bodies[vertices[1].Body].Body.Shape.Vertices()[vertices[1].Index];
            var d = b - a;
            text.AppendLine($"  distance {Ui.Mm(d.Length)} mm (Δ {Ui.Mm(Math.Abs(d.X))}, {Ui.Mm(Math.Abs(d.Y))}, {Ui.Mm(Math.Abs(d.Z))})");
        }
        if (faces.Count == 2)
        {
            var (f1, f2) = (session.Bodies[faces[0].Body].Body.Faces[faces[0].Index], session.Bodies[faces[1].Body].Body.Faces[faces[1].Index]);
            if (f1.Type == SurfaceType.Plane && f2.Type == SurfaceType.Plane)
            {
                var cos = Math.Clamp(Vec3.Dot(f1.Normal, f2.Normal), -1, 1);
                var angle = Math.Acos(cos) * 180 / Math.PI;
                text.AppendLine($"  angle between normals {Ui.Mm(angle)}°");
                if (Math.Abs(Math.Abs(cos) - 1) < 1e-9)
                {
                    text.AppendLine($"  distance {Ui.Mm(Math.Abs(Vec3.Dot(f2.Center - f1.Center, f1.Normal)))} mm (parallel)");
                }
            }
        }
    }
}

/// <summary>The feature timeline along the bottom, Fusion style.</summary>
public sealed class TimelineStrip : UserControl
{
    private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(6, 4) };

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

    /// <summary>Double-click or "Edit sketch" on a sketch.</summary>
    public event Action<Feature>? EditRequested;

    public void Update(DesignSession session)
    {
        _items.Children.Clear();
        var statuses = session.Result?.Features.ToDictionary(f => f.FeatureId) ?? [];
        foreach (var feature in session.Document.Root.Features)
        {
            var status = statuses.GetValueOrDefault(feature.Id);
            var border = status?.State switch
            {
                FeatureState.Error => Ui.ErrorBrush,
                FeatureState.Warning => Ui.WarningBrush,
                _ => new SolidColorBrush(Color.FromRgb(70, 74, 82)),
            };
            var button = new Button
            {
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = Glyph(feature.DisplayType), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = feature.Name, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
                BorderBrush = border,
                BorderThickness = new Thickness(status?.State is FeatureState.Error or FeatureState.Warning ? 2 : 1),
                Padding = new Thickness(6, 2),
                MinWidth = 58,
                Opacity = feature.Suppressed ? 0.45 : 1,
            };
            var tip = $"{feature.DisplayType} {feature.Name} ({feature.Id})";
            if (status is not null)
            {
                tip += $"\n{status.State}, {status.Duration.TotalMilliseconds:F1} ms{(status.FromCache ? " (cached)" : "")}";
                if (status.Message is not null)
                {
                    tip += "\n" + status.Message;
                }
            }
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => FeatureClicked?.Invoke(feature);
            var suppress = new MenuItem { Header = feature.Suppressed ? "Unsuppress" : "Suppress" };
            suppress.Click += (_, _) => SuppressToggled?.Invoke(feature);
            var delete = new MenuItem { Header = "Delete" };
            delete.Click += (_, _) => DeleteRequested?.Invoke(feature);
            var menu = new ContextMenu { Items = { suppress, delete } };
            if (feature is SketchFeature)
            {
                var edit = new MenuItem { Header = "Edit sketch" };
                edit.Click += (_, _) => EditRequested?.Invoke(feature);
                menu.Items.Insert(0, edit);
                button.DoubleTapped += (_, _) => EditRequested?.Invoke(feature);
            }
            button.ContextMenu = menu;
            _items.Children.Add(button);
        }
    }

    private static string Glyph(string type) => type switch
    {
        "Sketch" => "✎",
        "Extrude" => "⬆",
        "Revolve" => "↻",
        "Fillet" => "◜",
        "Chamfer" => "◸",
        "Shell" => "▢",
        "Combine" => "⊕",
        "Plane" => "▱",
        _ => "•",
    };
}
