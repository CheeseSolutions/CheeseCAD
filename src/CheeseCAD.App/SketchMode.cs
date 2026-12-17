using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Model.Sketching.Editing;
using CheeseCAD.Rendering;
using CheeseSolutions.Avalonia;

namespace CheeseCAD.App;

/// <summary>A sketch shown (dimmed) while not being edited.</summary>
public sealed record SketchDisplay(Plane3 Plane, IReadOnlyDictionary<string, SketchCurve> Curves, IReadOnlySet<string> Construction);

/// <summary>
/// Editing one sketch in the viewport: forwards viewport input to a <see cref="SketchEditor"/>
/// in sketch-plane coordinates, owns the sketch toolbar and the inline dimension box.
/// Changes go through the session (undoable, rebuilt live).
/// </summary>
public sealed class SketchMode : IViewportTool, IDisposable
{
    private readonly DesignSession _session;
    private readonly Viewport _viewport;
    private readonly SketchOverlay _overlay;
    private readonly Canvas _inputLayer;
    private readonly Action _finish;
    private readonly TextBlock _status = new() { FontSize = 12, Margin = new Thickness(4, 4, 4, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 900 };
    private readonly Dictionary<SketchTool, Button> _toolButtons = [];
    private readonly Dictionary<ConstraintCommand, Button> _constraintButtons = [];
    private TextBox? _dimensionBox;
    private readonly List<TextBox> _inputBoxes = [];
    /// <summary>The text each value box was last given; anything else in it was typed.</summary>
    private readonly Dictionary<TextBox, string> _shownText = [];
    private string _inputStage = "";
    private int _shownActive = -1;
    private Border? _pickList;
    private IDisposable? _longPress;
    private Point _pressAt;
    private Point _pointer;
    private bool _projecting;
    private Button? _lassoButton;
    private Button? _projectButton;

    public SketchMode(DesignSession session, string sketchId, Plane3 plane, Viewport viewport, SketchOverlay overlay, Canvas inputLayer, Action finish)
    {
        _session = session;
        _viewport = viewport;
        _overlay = overlay;
        _inputLayer = inputLayer;
        _finish = finish;
        Plane = plane;
        Editor = new SketchEditor(session.Document, sketchId, commit: (name, change) => session.Edit(name, _ => change()));
        Editor.Changed += OnEditorChanged;
        Editor.EditDimensionRequested += EditDimension;
        session.Document.Changed += OnDocumentChanged;
        RibbonTab = BuildRibbon();
        Status = new Border
        {
            Background = AppTheme.LiveBrush(ThemeKeys.Raised, 0.85),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = _status,
        };
        OnEditorChanged();
    }

    public SketchEditor Editor { get; }

    public Plane3 Plane { get; }

    /// <summary>The SKETCH ribbon tab's content.</summary>
    public Control RibbonTab { get; }

    /// <summary>Sketch state and the active tool's hint, shown over the viewport.</summary>
    public Control Status { get; }

    public string SketchId => Editor.SketchId;

    /// <summary>Construction entity ids (drawn dashed).</summary>
    public IReadOnlySet<string> Construction => Editor.Feature.Entities.Where(e => e.Construction).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

    // ---------------------------------------------------------------- coordinates

    /// <summary>The sketch-plane point under a viewport point.</summary>
    public Vec2? ToSketch(Point screen)
    {
        var (origin, direction) = _viewport.RayAt(screen);
        var n = Plane.Normal;
        var d = new Vec3(direction.X, direction.Y, direction.Z);
        var denominator = Vec3.Dot(d, n);
        if (Math.Abs(denominator) < 1e-9)
        {
            return null;
        }
        var o = new Vec3(origin.X, origin.Y, origin.Z);
        var t = Vec3.Dot(Plane.Origin - o, n) / denominator;
        return Plane.ToLocal(o + d * t);
    }

    /// <summary>Size of one viewport pixel on the sketch plane near a viewport point.</summary>
    public double PixelAt(Point screen) =>
        ToSketch(screen) is { } a && ToSketch(screen + new Point(1, 0)) is { } b ? Math.Max((b - a).Length, 1e-9) : 0.1;

    public Point? ToScreen(Vec2 p)
    {
        var w = Plane.ToWorld(p);
        return _viewport.ToScreen(new Vector3((float)w.X, (float)w.Y, (float)w.Z));
    }

    // ---------------------------------------------------------------- viewport input

    public void PointerMoved(Point position, KeyModifiers modifiers)
    {
        _pointer = position;
        if (_longPress is not null && Math.Abs(position.X - _pressAt.X) + Math.Abs(position.Y - _pressAt.Y) > 4)
        {
            CancelLongPress();
        }
        if (_projecting)
        {
            _viewport.HoverAt(position);
            return;
        }
        if (ToSketch(position) is { } p)
        {
            Editor.PointerMoved(p, PixelAt(position));
        }
    }

    public void PointerPressed(Point position, KeyModifiers modifiers, int clickCount)
    {
        _pointer = position;
        _pressAt = position;
        CloseDimensionBox();
        ClosePickList();
        if (_projecting)
        {
            _viewport.PickAt(position, ProjectPicked);
            return;
        }
        // Double-clicking a dimension edits it, whatever the tool (dropping what the first click started).
        if (clickCount == 2 && Editor.Candidates.FirstOrDefault(c => c.Kind == SketchItemKind.Constraint
                && Editor.Feature.Constraints.Any(d => d.Id == c.Ref && d is SketchDimension)) is { Ref: not null } item)
        {
            if (Editor.Tool != SketchTool.Select)
            {
                Editor.Finish();
            }
            EditDimension(item.Ref);
            return;
        }
        if (ToSketch(position) is { } p)
        {
            Editor.PointerPressed(p, PixelAt(position), Additive(modifiers));
        }
        // Holding still over several overlapping items opens a list to pick from.
        if (Editor.Tool == SketchTool.Select && Editor.Candidates.Count > 1)
        {
            _longPress = DispatcherTimer.RunOnce(() =>
            {
                _longPress = null;
                Editor.AbortPress();
                ShowPickList(position, Additive(modifiers));
            }, TimeSpan.FromMilliseconds(500));
        }
    }

    private void CancelLongPress()
    {
        _longPress?.Dispose();
        _longPress = null;
    }

    public void PointerReleased(Point position, KeyModifiers modifiers)
    {
        CancelLongPress();
        if (_projecting)
        {
            return;
        }
        if (ToSketch(position) is { } p)
        {
            Editor.PointerReleased(p, PixelAt(position), Additive(modifiers));
        }
    }

    private static bool Additive(KeyModifiers modifiers) => modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Shift);

    public bool KeyDown(Key key, KeyModifiers modifiers)
    {
        var plain = modifiers == KeyModifiers.None;
        switch (key)
        {
            case Key.Escape when _pickList is not null:
                ClosePickList();
                return true;
            case Key.Escape when _projecting:
                SetProjecting(false);
                return true;
            case Key.Escape:
                Editor.Cancel();
                return true;
            case Key.Enter when Editor.Tool == SketchTool.Mirror:
                Editor.MirrorNext();
                return true;
            case Key.Enter when Editor.Tool == SketchTool.Dimension:
                Editor.PlaceDimension(null);
                return true;
            case Key.Enter:
                Editor.Finish();
                return true;
            case Key.Tab when _inputBoxes.Count > 0:
                Editor.NextInput();
                return true;
            case Key.Tab:
                Editor.CycleCandidates();
                return true;
            case Key.Delete or Key.Back:
                Editor.DeleteSelection();
                return true;
            case Key.A when modifiers == KeyModifiers.Control:
                Editor.SelectAll();
                return true;
            case Key.L when plain:
                Editor.Tool = SketchTool.Line;
                return true;
            case Key.R when plain:
                Editor.Tool = SketchTool.Rectangle;
                return true;
            case Key.R when modifiers == KeyModifiers.Shift:
                Editor.Tool = SketchTool.CenterRectangle;
                return true;
            case Key.C when plain:
                Editor.Tool = SketchTool.Circle;
                return true;
            case Key.A when plain:
                Editor.Tool = SketchTool.Arc;
                return true;
            case Key.A when modifiers == KeyModifiers.Shift:
                Editor.Tool = SketchTool.ThreePointArc;
                return true;
            case Key.F when modifiers == KeyModifiers.Shift:
                Editor.Tool = SketchTool.Fillet;
                return true;
            case Key.T when plain:
                Editor.Tool = SketchTool.Trim;
                return true;
            case Key.E when plain:
                Editor.Tool = SketchTool.Extend;
                return true;
            case Key.O when plain:
                Offset();
                return true;
            case Key.M when plain:
                Editor.BeginMirror();
                return true;
            case Key.P when plain:
                Editor.Tool = SketchTool.Point;
                return true;
            case Key.D when plain:
                Dimension();
                return true;
            case Key.X when plain:
                Editor.ToggleConstruction();
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- dimensions

    /// <summary>D: dimensions a fitting selection right away, otherwise starts the Dimension tool.</summary>
    private void Dimension()
    {
        if (Editor.Selection.Count > 0 && Editor.AddDimension() is { } id)
        {
            EditDimension(id);
            return;
        }
        Editor.Tool = SketchTool.Dimension;
    }

    /// <summary>Opens the inline box for a dimension's value (a number or a parameter expression).</summary>
    public void EditDimension(string constraintId)
    {
        CloseDimensionBox();
        if (Editor.Feature.Constraints.FirstOrDefault(c => c.Id == constraintId) is not SketchDimension dimension)
        {
            return;
        }
        var pixel = PixelAt(new Point(_viewport.Bounds.Width / 2, _viewport.Bounds.Height / 2));
        var anchor = Editor.Annotations(pixel).FirstOrDefault(a => a.Item.Ref == constraintId)?.Anchor;
        var at = anchor is { } a ? ToScreen(a) ?? _pointer : _pointer;
        var angle = dimension is AngleDimension;
        var unit = angle ? "deg" : "mm";
        // Show the unit with the value, and treat a bare number as being in it.
        var shown = dimension.Value.Text.Trim();
        if (double.TryParse(shown, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            shown = $"{shown} {unit}";
        }
        OpenValueBox(at, shown, text =>
        {
            var value = text.Trim();
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                value = $"{value} {unit}";
            }
            return Editor.SetDimension(constraintId, value);
        }, angle ? "angle, e.g. 45 or 45 deg" : "length, e.g. 20 (mm), 1 in, wall * 2");
    }

    private void Offset()
    {
        // Starts at 2 mm (a typical printed wall); the box then edits the new parameter.
        if (Editor.Offset(2) is { } parameter)
        {
            OpenValueBox(_pointer, "2 mm", text => Editor.SetParameter(parameter, text), $"{parameter} (negative: other side)", parameter);
        }
    }

    private void OpenValueBox(Point at, string initial, Func<string, bool> apply, string? label = null, string parameter = "")
    {
        CloseDimensionBox();
        var box = new TextBox
        {
            Text = initial,
            Width = 150,
            FontSize = 13,
            PlaceholderText = label ?? "value or expression",
            Background = AppTheme.Brush(ThemeKeys.Background),
        };
        ToolTip.SetTip(box, (label is null ? "" : label + "\n") + "Plain numbers are mm (angles: degrees). Enter applies · Esc closes · parameters work, e.g. wall * 2");
        var suggestions = new ReferenceSuggestions(box, () => ReferenceSuggestions.Parameters(_session.Document, parameter));
        Canvas.SetLeft(suggestions.View, at.X - 75);
        Canvas.SetTop(suggestions.View, at.Y - 14);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                if (apply(box.Text ?? ""))
                {
                    CloseDimensionBox();
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseDimensionBox();
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => CloseDimensionBox(focusViewport: false);
        _inputLayer.Children.Add(suggestions.View);
        _dimensionBox = box;
        // Focus once laid out (and after the click that opened it has finished with the viewport).
        Dispatcher.UIThread.Post(() =>
        {
            if (_dimensionBox == box)
            {
                box.Focus();
                box.SelectAll();
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>What holds a value box and its suggestions on the input layer.</summary>
    private static Control Cell(TextBox box) => (Control)box.Parent!;

    private void CloseDimensionBox(bool focusViewport = true)
    {
        if (_dimensionBox is { } box)
        {
            _dimensionBox = null;
            _inputLayer.Children.Remove(Cell(box));
            if (focusViewport)
            {
                _viewport.Focus();
            }
        }
    }

    // ---------------------------------------------------------------- sizes while drawing

    private static IBrush LockedBorder => AppTheme.Brush(AppTheme.Selection);

    /// <summary>
    /// Value boxes for the shape being drawn (Fusion-style): they follow the preview, show
    /// its live sizes, and what's typed in them fixes that size (Tab: next box, Enter: place).
    /// </summary>
    private void SyncInputs()
    {
        var inputs = Editor.DrawInputs;
        var stage = inputs.Count == 0 ? "" : $"{Editor.DrawStep}:{string.Join(",", inputs.Select(i => i.Name))}";
        if (stage != _inputStage)
        {
            var hadFocus = _inputBoxes.Any(b => b.IsFocused);
            RemoveInputBoxes();
            _inputStage = stage;
            for (var i = 0; i < inputs.Count; i++)
            {
                _inputBoxes.Add(InputBox(i, inputs[i]));
            }
            _shownActive = -1;
            if (inputs.Count == 0 && hadFocus)
            {
                _viewport.Focus();
            }
        }
        for (var i = 0; i < inputs.Count; i++)
        {
            var (box, input) = (_inputBoxes[i], inputs[i]);
            if (ToScreen(input.Anchor) is { } at)
            {
                Canvas.SetLeft(Cell(box), at.X - box.Width / 2);
                Canvas.SetTop(Cell(box), at.Y - 13);
            }
            if (!Typed(box) && box.Text != input.Text)
            {
                box.Text = input.Text;
                _shownText[box] = input.Text;
                if (box.IsFocused)
                {
                    box.SelectAll();
                }
            }
            box.BorderBrush = input.Locked is null ? AppTheme.Brush(ThemeKeys.BorderStrong) : LockedBorder;
            box.FontWeight = input.Locked is null ? FontWeight.Normal : FontWeight.SemiBold;
        }
        if (inputs.Count > 0 && Editor.ActiveInput != _shownActive && Editor.ActiveInput < _inputBoxes.Count)
        {
            _shownActive = Editor.ActiveInput;
            var active = _inputBoxes[_shownActive];
            // New boxes get into the visual tree on the next layout pass.
            Dispatcher.UIThread.Post(() =>
            {
                if (_inputBoxes.Contains(active))
                {
                    active.Focus();
                    active.SelectAll();
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private TextBox InputBox(int index, DrawInput input)
    {
        var box = new TextBox
        {
            Width = input.IsAngle ? 76 : 88,
            MinHeight = 24,
            FontSize = 12,
            Padding = new Thickness(5, 2),
            Background = AppTheme.Brush(ThemeKeys.Background),
            Text = input.Text,
        };
        ToolTip.SetTip(box, $"{input.Name}: type a value or expression (plain numbers are {(input.IsAngle ? "degrees" : "mm")}), "
            + "e.g. 20, 1 in, wall * 2. Tab: next size · Enter: place · Esc: stop drawing. Typed sizes become dimensions.");
        _shownText[box] = input.Text;
        var suggestions = new ReferenceSuggestions(box, () => ReferenceSuggestions.Parameters(_session.Document));
        box.GotFocus += (_, _) =>
        {
            if (_inputBoxes.IndexOf(box) is >= 0 and var i)
            {
                _shownActive = i;
                Editor.SelectInput(i);
            }
        };
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (suggestions.Takes(e.Key))
            {
                return;
            }
            switch (e.Key)
            {
                case Key.Tab:
                    if (Commit(index, box))
                    {
                        Editor.NextInput();
                    }
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (Commit(index, box))
                    {
                        Editor.PlaceAtInputs();
                    }
                    e.Handled = true;
                    break;
                case Key.Escape:
                    Editor.Cancel();
                    _viewport.Focus();
                    e.Handled = true;
                    break;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _inputLayer.Children.Add(suggestions.View);
        return box;
    }

    /// <summary>Fixes the size typed into a box (if anything was typed); false if it isn't a valid value.</summary>
    private bool Commit(int index, TextBox box)
    {
        if (!Typed(box))
        {
            return true;
        }
        if (!Editor.LockInput(index, box.Text ?? ""))
        {
            box.SelectAll();
            return false;
        }
        // Shown again from the editor (as the locked value) from now on.
        _shownText[box] = box.Text ?? "";
        return true;
    }

    private bool Typed(TextBox box) => _shownText.TryGetValue(box, out var shown) && (box.Text ?? "") != shown;

    private void RemoveInputBoxes()
    {
        // A focused box that goes away would leave the keyboard nowhere (Esc would reach nothing).
        if (_inputBoxes.Any(b => b.IsFocused))
        {
            _viewport.Focus();
        }
        foreach (var box in _inputBoxes)
        {
            _inputLayer.Children.Remove(Cell(box));
        }
        _inputBoxes.Clear();
        _shownText.Clear();
        _inputStage = "";
    }

    // ---------------------------------------------------------------- pick list

    private string Describe(SketchItem item) => item.Kind switch
    {
        SketchItemKind.Point => item.Ref == "origin" ? "Origin" : $"Point {item.Ref}",
        SketchItemKind.Curve when item.Ref is "x-axis" or "y-axis" => item.Ref == "x-axis" ? "X axis" : "Y axis",
        SketchItemKind.Curve => $"{Editor.Solution.Curves.GetValueOrDefault(item.Ref)?.GetType().Name.Replace("Curve", "") ?? "Curve"} {item.Ref}",
        _ => Editor.Feature.Constraints.FirstOrDefault(c => c.Id == item.Ref) is { } c
            ? $"{c.GetType().Name.Replace("Constraint", "").Replace("Dimension", " dimension")} {c.Id}"
            : item.Ref,
    };

    /// <summary>Lists the items under the cursor; hovering one previews it, clicking selects it.</summary>
    private void ShowPickList(Point at, bool additive)
    {
        ClosePickList();
        var items = Editor.Candidates.ToList();
        var list = new StackPanel();
        foreach (var (item, index) in items.Select((x, i) => (x, i)))
        {
            var button = new Button
            {
                Content = Describe(item),
                FontSize = 12,
                Padding = new Thickness(8, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                Focusable = false,
            };
            button.PointerEntered += (_, _) => Editor.SetCandidate(index);
            button.Click += (_, _) =>
            {
                ClosePickList();
                Editor.SelectCandidate(item, additive);
                _viewport.Focus();
            };
            list.Children.Add(button);
        }
        _pickList = new Border
        {
            Background = AppTheme.Brush(ThemeKeys.Raised),
            BorderBrush = AppTheme.Brush(ThemeKeys.BorderStrong),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(2),
            Child = list,
        };
        Canvas.SetLeft(_pickList, at.X + 12);
        Canvas.SetTop(_pickList, at.Y + 12);
        _inputLayer.Children.Add(_pickList);
    }

    private void ClosePickList()
    {
        if (_pickList is { } list)
        {
            _pickList = null;
            _inputLayer.Children.Remove(list);
        }
    }

    // ---------------------------------------------------------------- project

    private void SetProjecting(bool on)
    {
        _projecting = on;
        if (on)
        {
            Editor.Tool = SketchTool.Select;
        }
        else
        {
            _viewport.HoverAt(null);
        }
        OnEditorChanged();
    }

    private void ProjectPicked(PickId? hit)
    {
        if (hit is not { } h || h.Body >= _session.Bodies.Count)
        {
            return;
        }
        var body = _session.Bodies[h.Body];
        SketchCurve? curve = null;
        if (h.Kind == PickKind.Vertex && 3 * h.Index + 2 < body.Geometry.Vertices.Length)
        {
            var v = body.Geometry.Vertices;
            curve = new PointCurve(Plane.ToLocal(new Vec3(v[3 * h.Index], v[3 * h.Index + 1], v[3 * h.Index + 2])));
        }
        else if (h.Kind == PickKind.Edge && h.Index < body.Body.Edges.Count)
        {
            curve = Projected(body.Body.Edges[h.Index]);
        }
        if (curve is null)
        {
            _status.Text = "Project: only lines, circles and arcs parallel to the sketch (and vertices) can be projected.";
            return;
        }
        Editor.Project([curve]);
    }

    private SketchCurve? Projected(EdgeInfo edge)
    {
        switch (edge.Type)
        {
            case CurveType.Line:
                var (a, b) = (Plane.ToLocal(edge.Start), Plane.ToLocal(edge.End));
                return (b - a).Length > 1e-9 ? new LineCurve(a, b) : null;
            case CurveType.Circle when Math.Abs(Vec3.Dot(edge.Direction.Normalized(), Plane.Normal)) > 0.999:
                var center = Plane.ToLocal(edge.Center);
                if ((edge.Start - edge.End).Length < 1e-9)
                {
                    return new CircleCurve(center, edge.Radius);
                }
                double Angle(Vec3 p) => Plane.ToLocal(p) is var q ? Math.Atan2(q.Y - center.Y, q.X - center.X) : 0;
                var (s, e, m) = (Angle(edge.Start), Angle(edge.End), Angle(edge.Middle));
                static double Norm(double x) => (x % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
                return Norm(m - s) <= Norm(e - s)
                    ? new ArcCurve(center, edge.Radius, s, s + Norm(e - s))
                    : new ArcCurve(center, edge.Radius, e, e + Norm(s - e));
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- toolbar

    private StackPanel BuildRibbon()
    {
        Button Tool(SketchTool tool, string icon, string label, string tip)
        {
            var button = Ribbon.Big(icon, label, tip, click: () => Run(() => Editor.Tool = tool));
            _toolButtons[tool] = button;
            return button;
        }

        Button SmallTool(SketchTool tool, string icon, string tip)
        {
            var button = Ribbon.Small(icon, tip, click: () => Run(() => Editor.Tool = tool));
            _toolButtons[tool] = button;
            return button;
        }

        Button Act(string icon, string label, string tip, Action action) => Ribbon.Big(icon, label, tip, click: () => Run(action));

        Button MirrorButton()
        {
            var button = Ribbon.Big("sketch-mirror", "Mirror",
                "Mirror (M): click the geometry, Enter, then click the line to mirror about. With the geometry and a construction line or axis already selected, it mirrors at once",
                click: () => Run(() => Editor.BeginMirror()));
            _toolButtons[SketchTool.Mirror] = button;
            return button;
        }

        Control Family(string label, params (SketchTool Tool, string Icon, string Name, string Tip)[] tools)
        {
            var (main, control) = Ribbon.Split(label, [.. tools.Select(t => new Ribbon.Variant(t.Icon, t.Name, t.Tip, () => Run(() => Editor.Tool = t.Tool)))]);
            foreach (var t in tools)
            {
                _toolButtons[t.Tool] = main;
            }
            return control;
        }

        Button Constraint(ConstraintCommand command, string icon, string tip)
        {
            var button = Ribbon.Small(icon, $"{SketchEditor.Words(command)}: {tip}\nWith a fitting selection it's applied at once; otherwise click the items.",
                click: () => Run(() => Editor.BeginConstraint(command)));
            _constraintButtons[command] = button;
            return button;
        }

        var finish = Ribbon.Big("finish", "Finish", "Finish the sketch (Ctrl+Enter)", click: () => _finish());
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Ribbon.SmallGroup("SELECT",
                    SmallTool(SketchTool.Select, "select", "Select (Esc): click, box-select (drag right-to-left: crossing), drag to move. Tab or holding still picks among overlapping items."),
                    (_lassoButton = Ribbon.Small("lasso", "Lasso: dragging on empty space draws a lasso instead of a box", click: () => Run(() =>
                    {
                        Editor.Lasso = !Editor.Lasso;
                        OnEditorChanged();
                    })))),
                Ribbon.Group("CREATE",
                    Tool(SketchTool.Line, "line", "Line", "Line chain (L): click points; Enter or Esc ends"),
                    Family("Rectangle",
                        (SketchTool.Rectangle, "rectangle", "2-point rectangle", "Two-point rectangle: click two corners (R)"),
                        (SketchTool.CenterRectangle, "center-rectangle", "Center rectangle", "Center rectangle: click the centre, then a corner (Shift+R)")),
                    Tool(SketchTool.Circle, "circle", "Circle", "Center-diameter circle (C)"),
                    Family("Arc",
                        (SketchTool.ThreePointArc, "three-point-arc", "3-point arc", "Arc through three points: start, end, a point on it (Shift+A)"),
                        (SketchTool.Arc, "arc", "Center point arc", "Center arc: centre, start, end, counter-clockwise (A)"),
                        (SketchTool.TangentArc, "tangent-arc", "Tangent arc", "Tangent arc continuing a line or arc from its end")),
                    Family("Polygon",
                        (SketchTool.Polygon, "polygon", "Inscribed polygon", "Regular polygon, corners on a circle: click the centre, then a corner; type the sides and diameter (Tab between them)"),
                        (SketchTool.CircumscribedPolygon, "polygon-circumscribed", "Circumscribed polygon", "Regular polygon around a circle (e.g. a hex nut across flats): click the centre, then the middle of a side")),
                    Tool(SketchTool.Point, "point", "Point", "Point (P), e.g. for hole centres")),
                Ribbon.Group("MODIFY",
                    Tool(SketchTool.Fillet, "sketch-fillet", "Fillet", "Round the corner of two lines, then type the radius (Shift+F)"),
                    Tool(SketchTool.Trim, "trim", "Trim", "Remove the clicked piece between intersections (T)"),
                    Tool(SketchTool.Extend, "extend", "Extend", "Extend a line to the next curve (E)"),
                    Act("offset", "Offset", "Offset the selected curves (chains stay joined), then type the distance (O)", Offset),
                    MirrorButton(),
                    (_projectButton = Act("project", "Project", "Project model edges and vertices onto the sketch: click them, Esc ends", () => SetProjecting(!_projecting)))),
                Ribbon.SmallGroup("CONSTRAINTS",
                    Constraint(ConstraintCommand.Coincident, "coincident", "two points, or a point and a curve"),
                    Constraint(ConstraintCommand.Horizontal, "horizontal", "lines, or two points"),
                    Constraint(ConstraintCommand.Vertical, "vertical", "lines, or two points"),
                    Constraint(ConstraintCommand.Parallel, "parallel", "two lines"),
                    Constraint(ConstraintCommand.Perpendicular, "perpendicular", "two lines"),
                    Constraint(ConstraintCommand.Tangent, "tangent", "a circle/arc and a line or circle/arc"),
                    Constraint(ConstraintCommand.Equal, "equal", "lines, or circles/arcs"),
                    Constraint(ConstraintCommand.Concentric, "concentric", "two circles/arcs"),
                    Constraint(ConstraintCommand.Midpoint, "midpoint", "a point and a line"),
                    Constraint(ConstraintCommand.Symmetric, "symmetric", "two points and a line or centre point, or two lines and the line between them"),
                    Constraint(ConstraintCommand.Fix, "fix", "points or curves")),
                Ribbon.Group("DIMENSION",
                    Tool(SketchTool.Dimension, "dimension", "Dimension", "Dimension (D): click a line, circle or arc (or two items; two concentric circles give the gap between them), then click where the label goes, and type the value. Drag labels to move them; double-click to edit")),
                Ribbon.Group("EDIT",
                    Act("construction", "Constr.", "Toggle construction on the selected curves (X)", () => Editor.ToggleConstruction()),
                    Act("delete", "Delete", "Delete the selection (Del)", () => Editor.DeleteSelection())),
                Ribbon.Group("FINISH", finish),
            },
        };
    }

    private void Run(Action action)
    {
        if (_projecting)
        {
            SetProjecting(false);
        }
        action();
        _viewport.Focus();
    }

    private void OnEditorChanged()
    {
        // Variants of a family share one button: it's active while any of them is.
        foreach (var group in _toolButtons.GroupBy(kv => kv.Value))
        {
            Ribbon.SetActive(group.Key, group.Any(kv => kv.Key == Editor.Tool) && !_projecting);
        }
        foreach (var (command, button) in _constraintButtons)
        {
            Ribbon.SetActive(button, Editor.Tool == SketchTool.Constrain && Editor.ActiveConstraint == command);
        }
        if (_lassoButton is not null)
        {
            Ribbon.SetActive(_lassoButton, Editor.Lasso);
        }
        if (_projectButton is not null)
        {
            Ribbon.SetActive(_projectButton, _projecting);
        }
        var solution = Editor.Solution;
        var unsolved = solution.Status != Sketch.SolveStatus.Success;
        var state = solution.Conflicting.Count > 0 ? $"over-constrained: {SketchConstraint.Describe(Editor.Feature.Constraints, solution.Conflicting)} (red)"
            : unsolved ? "can't be solved with the current values; showing the last shape that could"
            : solution.DegreesOfFreedom switch
            {
                null => "no constraints",
                0 => "fully constrained",
                var n => $"{n} DOF",
            };
        if (!unsolved && solution.Conflicting.Count == 0 && solution.Redundant.Count > 0)
        {
            state += $" · redundant: {SketchConstraint.Describe(Editor.Feature.Constraints, solution.Redundant)} (orange; delete them)";
        }
        var name = Editor.Feature.Name;
        var selection = Editor.Selection.Count > 0 ? $" · {Editor.Selection.Count} selected" : "";
        var hover = Editor.Candidates.Count > 1 ? $" · {Editor.CandidateIndex % Editor.Candidates.Count + 1}/{Editor.Candidates.Count} under cursor (Tab)" : "";
        var hint = _projecting ? "Project: click model edges or vertices; Esc ends." : Editor.Message ?? Editor.Hint;
        _status.Text = $"{name} · {state}{selection}{hover} — {hint}";
        // The pointer tells what a click does: crosshair to draw, hand to pick, arrow to select.
        _viewport.ToolCursor = _projecting ? Viewport.PickCursor : Editor.Tool switch
        {
            SketchTool.Select => null,
            SketchTool.Dimension or SketchTool.Constrain or SketchTool.Mirror or SketchTool.Trim or SketchTool.Extend or SketchTool.Fillet => Viewport.PickCursor,
            _ => Viewport.DrawCursor,
        };
        SyncInputs();
        _status.Foreground = AppTheme.Brush(solution.Conflicting.Count > 0 || unsolved ? ThemeKeys.Danger : solution.Redundant.Count > 0 ? ThemeKeys.Warning : ThemeKeys.Text);
        _overlay.InvalidateVisual();
    }

    private void OnDocumentChanged()
    {
        // Undo/redo can remove the sketch altogether.
        if (_session.Document.Root.Find(SketchId) is not SketchFeature)
        {
            _finish();
            return;
        }
        Editor.Refresh();
    }

    public void Dispose()
    {
        _viewport.ToolCursor = null;
        RemoveInputBoxes();
        CloseDimensionBox(focusViewport: false);
        ClosePickList();
        CancelLongPress();
        _viewport.HoverAt(null);
        Editor.Changed -= OnEditorChanged;
        Editor.EditDimensionRequested -= EditDimension;
        _session.Document.Changed -= OnDocumentChanged;
    }
}

/// <summary>
/// Draws sketches over the 3D view: the one being edited with constraint state colours
/// (blue = free, white = fully constrained, orange dashed = construction), selection,
/// hover, previews, snaps, constraint glyphs and dimensions; other sketches dimmed.
/// </summary>
public sealed class SketchOverlay : Control
{
    private static IBrush Free => AppTheme.Brush(ThemeKeys.Accent);
    private static IBrush Fixed => AppTheme.Brush(ThemeKeys.Text);
    private static IBrush ConstructionBrush => AppTheme.Brush(AppTheme.Construction);
    private static IBrush SelectedBrush => AppTheme.Brush(AppTheme.Selection);
    private static IBrush HoverBrush => AppTheme.Brush(AppTheme.PreSelection);
    private static IBrush PreviewBrush => AppTheme.Brush(ThemeKeys.TextMuted);
    private static IBrush RemovedBrush => AppTheme.Brush(ThemeKeys.Danger);
    private static IBrush DimBrush => AppTheme.Brush(ThemeKeys.TextFaint);
    private static IBrush AnnotationBack => AppTheme.Brush(ThemeKeys.Background, 0.85);
    private static IBrush DimensionBrush => AppTheme.Brush(ThemeKeys.Text);
    private static IBrush XAxisBrush => AppTheme.Brush(AppTheme.AxisX, 0.55);
    private static IBrush YAxisBrush => AppTheme.Brush(AppTheme.AxisY, 0.55);

    private readonly Viewport _viewport;

    public SketchOverlay(Viewport viewport)
    {
        _viewport = viewport;
        IsHitTestVisible = false;
        ClipToBounds = true;
        AppTheme.Follow(this);
    }

    public IReadOnlyList<SketchDisplay> Inactive { get; set; } = [];

    public SketchMode? Active { get; set; }

    public override void Render(DrawingContext context)
    {
        var dimPen = new Pen(DimBrush, 1.2);
        foreach (var sketch in Inactive)
        {
            foreach (var (id, curve) in sketch.Curves)
            {
                DrawCurve(context, p => Project(sketch.Plane, p), curve, sketch.Construction.Contains(id) ? new Pen(DimBrush, 1, DashStyle.Dash) : dimPen);
            }
        }
        if (Active is { } mode)
        {
            DrawActive(context, mode);
        }
    }

    private Point? Project(Plane3 plane, Vec2 p)
    {
        var w = plane.ToWorld(p);
        return _viewport.ToScreen(new Vector3((float)w.X, (float)w.Y, (float)w.Z));
    }

    private void DrawActive(DrawingContext context, SketchMode mode)
    {
        var editor = mode.Editor;
        var solution = editor.Solution;
        var construction = mode.Construction;
        var hovered = editor.Hovered;
        var selection = editor.Selection;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var pixel = mode.PixelAt(center);
        Point? P(Vec2 p) => mode.ToScreen(p);

        // Sketch axes through the origin.
        var reach = pixel * Math.Max(Bounds.Width, Bounds.Height) * 4;
        DrawSegment(context, P(new Vec2(-reach, 0)), P(new Vec2(reach, 0)), new Pen(XAxisBrush, 1));
        DrawSegment(context, P(new Vec2(0, -reach)), P(new Vec2(0, reach)), new Pen(YAxisBrush, 1));

        IBrush StateBrush(string reference) => solution.IsFixed(reference) ? Fixed : Free;

        // Trimming: only the piece a click removes lights up, not the whole curve under the pointer.
        var trimming = editor.Tool == SketchTool.Trim && editor.Preview.Count > 0;

        foreach (var (id, curve) in solution.Curves)
        {
            if (curve is PointCurve)
            {
                continue;
            }
            var item = new SketchItem(SketchItemKind.Curve, id);
            var isHovered = hovered == item && !trimming;
            var isConstruction = construction.Contains(id);
            var brush = selection.Contains(item) ? SelectedBrush : isHovered ? HoverBrush : isConstruction ? ConstructionBrush : StateBrush(id);
            var width = isHovered || selection.Contains(item) ? 2.6 : 1.6;
            DrawCurve(context, P, curve, new Pen(brush, width, isConstruction ? DashStyle.Dash : null));
        }
        foreach (var axis in new[] { "x-axis", "y-axis" })
        {
            var item = new SketchItem(SketchItemKind.Curve, axis);
            if (hovered == item || selection.Contains(item))
            {
                var d = axis == "x-axis" ? new Vec2(reach, 0) : new Vec2(0, reach);
                DrawSegment(context, P(d * -1), P(d), new Pen(hovered == item ? HoverBrush : SelectedBrush, 2));
            }
        }

        var previewPen = trimming ? new Pen(RemovedBrush, 4) : new Pen(PreviewBrush, 1.4, DashStyle.Dash);
        foreach (var preview in editor.Preview)
        {
            DrawCurve(context, P, preview, previewPen);
        }

        // Points: one square per location (the first reference there decides its state).
        var drawn = new List<Vec2>();
        foreach (var (reference, position) in editor.AllPoints())
        {
            var item = new SketchItem(SketchItemKind.Point, reference);
            var highlighted = hovered == item ? HoverBrush : selection.Contains(item) ? SelectedBrush : null;
            if (highlighted is null && drawn.Any(d => (d - position).Length < 1e-9))
            {
                continue;
            }
            drawn.Add(position);
            if (P(position) is not { } s)
            {
                continue;
            }
            var size = highlighted is null ? 2.5 : 4;
            var brush = highlighted ?? (reference == "origin" ? Fixed : StateBrush(reference));
            context.FillRectangle(brush, new Rect(s.X - size, s.Y - size, 2 * size, 2 * size));
        }

        foreach (var annotation in editor.Annotations(pixel))
        {
            var flag = solution.Conflicting.Contains(annotation.Item.Ref) ? AppTheme.Brush(ThemeKeys.Danger)
                : solution.Redundant.Contains(annotation.Item.Ref) ? AppTheme.Brush(ThemeKeys.Warning)
                : null;
            DrawAnnotation(context, mode, annotation, hovered == annotation.Item, selection.Contains(annotation.Item), flag);
        }
        if (editor.DimensionPreview is { } pending)
        {
            DrawAnnotation(context, mode, pending, hovered: true, selected: false);
        }

        if (editor.Snap is { } snap && P(snap.Position) is { } snapAt)
        {
            if (snap.PointRef is not null)
            {
                context.DrawEllipse(null, new Pen(SelectedBrush, 1.5), snapAt, 7, 7);
            }
            else if (snap.SecondCurveRef is not null)
            {
                // Where two curves cross: a cross in a ring.
                var pen = new Pen(SelectedBrush, 1.5);
                context.DrawEllipse(null, pen, snapAt, 6, 6);
                context.DrawLine(pen, snapAt + new Point(-4, -4), snapAt + new Point(4, 4));
                context.DrawLine(pen, snapAt + new Point(-4, 4), snapAt + new Point(4, -4));
            }
            else if (snap.CurveRef is not null)
            {
                context.DrawEllipse(null, new Pen(SelectedBrush, 1.2), snapAt, 4, 4);
            }
            if (snap.Horizontal || snap.Vertical)
            {
                DrawLabel(context, snapAt + new Point(14, 14), snap.Horizontal ? "H" : "V", SelectedBrush, 11);
            }
        }

        if (editor.LassoPath is { Count: > 1 } lasso)
        {
            var points = lasso.Select(P).ToList();
            if (points.All(x => x is not null))
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(points[0]!.Value, true);
                    foreach (var x in points.Skip(1))
                    {
                        g.LineTo(x!.Value);
                    }
                    g.EndFigure(true);
                }
                var tint = AppTheme.Color(ThemeKeys.Accent);
                context.DrawGeometry(new SolidColorBrush(tint, 0.12), new Pen(new SolidColorBrush(tint), 1, DashStyle.Dash), geometry);
            }
        }

        if (editor.SelectionBox is { } box && P(box.A) is { } a && P(box.B) is { } b)
        {
            var rect = new Rect(a, b).Normalize();
            var tint = AppTheme.Color(box.Crossing ? ThemeKeys.Success : ThemeKeys.Accent);
            context.FillRectangle(new SolidColorBrush(tint, 0.12), rect);
            context.DrawRectangle(new Pen(new SolidColorBrush(tint), 1, box.Crossing ? DashStyle.Dash : null), rect);
        }
    }

    /// <param name="flag">Colour of a redundant or conflicting constraint (framed, so it stands out); null for a sound one.</param>
    private static void DrawAnnotation(DrawingContext context, SketchMode mode, Annotation annotation, bool hovered, bool selected, IBrush? flag = null)
    {
        var brush = selected ? SelectedBrush : hovered ? HoverBrush : flag ?? DimensionBrush;
        var thin = new Pen(brush, 0.8);
        foreach (var (p, q) in annotation.Extensions)
        {
            DrawSegment(context, mode.ToScreen(p), mode.ToScreen(q), thin);
        }
        if (annotation.Arc is { } arc)
        {
            var n = Math.Max(8, (int)(arc.Sweep * 24));
            var points = Enumerable.Range(0, n + 1)
                .Select(i => arc.Start + arc.Sweep * i / n)
                .Select(t => mode.ToScreen(new Vec2(arc.Center.X + arc.Radius * Math.Cos(t), arc.Center.Y + arc.Radius * Math.Sin(t))))
                .ToList();
            for (var i = 1; i < points.Count; i++)
            {
                DrawSegment(context, points[i - 1], points[i], new Pen(brush, 1));
            }
        }
        if (annotation.IsDimension && annotation.From is { } from && annotation.To is { } to)
        {
            var (a, b) = (mode.ToScreen(from), mode.ToScreen(to));
            DrawSegment(context, a, b, new Pen(brush, 1));
            if (a is { } pa && b is { } pb && (pb - pa) is var d && Math.Sqrt(d.X * d.X + d.Y * d.Y) is var length && length > 1)
            {
                // Arrowheads pointing at the measured ends.
                var u = new Point(d.X / length, d.Y / length);
                var w = new Point(-u.Y, u.X);
                foreach (var (tip, sign) in new[] { (pa, 1.0), (pb, -1.0) })
                {
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(tip, true);
                        g.LineTo(tip + new Point((u.X * 7 + w.X * 2.5) * sign, (u.Y * 7 + w.Y * 2.5) * sign) * 1);
                        g.LineTo(tip + new Point((u.X * 7 - w.X * 2.5) * sign, (u.Y * 7 - w.Y * 2.5) * sign));
                        g.EndFigure(true);
                    }
                    context.DrawGeometry(brush, null, geometry);
                }
            }
        }
        if (mode.ToScreen(annotation.Anchor) is { } at)
        {
            DrawLabel(context, at, annotation.Text, brush, annotation.IsDimension ? 12 : 10, framed: !annotation.IsDimension || hovered || selected || flag is not null);
        }
    }

    private static void DrawLabel(DrawingContext context, Point center, string text, IBrush brush, double size, bool framed = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
        var rect = new Rect(center.X - formatted.Width / 2 - 3, center.Y - formatted.Height / 2 - 1, formatted.Width + 6, formatted.Height + 2);
        context.DrawRectangle(AnnotationBack, framed ? new Pen(brush, 0.8) : null, rect, 3, 3);
        context.DrawText(formatted, new Point(rect.X + 3, rect.Y + 1));
    }

    private static void DrawSegment(DrawingContext context, Point? a, Point? b, IPen pen)
    {
        if (a is { } p && b is { } q)
        {
            context.DrawLine(pen, p, q);
        }
    }

    private static void DrawCurve(DrawingContext context, Func<Vec2, Point?> project, SketchCurve curve, IPen pen)
    {
        var points = Tessellate(curve).Select(project).ToList();
        if (points.Count < 2 || points.Any(p => p is null))
        {
            return;
        }
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(points[0]!.Value, false);
            foreach (var p in points.Skip(1))
            {
                g.LineTo(p!.Value);
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }

    private static IEnumerable<Vec2> Tessellate(SketchCurve curve)
    {
        static Vec2 On(Vec2 c, double r, double a) => new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        switch (curve)
        {
            case LineCurve l:
                return [l.Start, l.End];
            case CircleCurve c:
                return Enumerable.Range(0, 97).Select(i => On(c.Center, c.Radius, 2 * Math.PI * i / 96));
            case ArcCurve a:
                var sweep = a.EndAngle - a.StartAngle;
                sweep = sweep % (2 * Math.PI) is var s && s <= 0 ? s + 2 * Math.PI : s;
                var n = Math.Max(8, (int)(sweep / (2 * Math.PI) * 96));
                return Enumerable.Range(0, n + 1).Select(i => On(a.Center, a.Radius, a.StartAngle + sweep * i / n));
            default:
                return [];
        }
    }
}
