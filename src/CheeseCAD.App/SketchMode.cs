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
    private TextBox? _dimensionBox;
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
        Toolbar = BuildToolbar();
        OnEditorChanged();
    }

    public SketchEditor Editor { get; }

    public Plane3 Plane { get; }

    public Control Toolbar { get; }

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
        if (clickCount == 2 && Editor.Tool == SketchTool.Select && Editor.Hovered is { Kind: SketchItemKind.Constraint } item
            && Editor.Feature.Constraints.FirstOrDefault(c => c.Id == item.Ref) is SketchDimension)
        {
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
            case Key.Enter:
                Editor.Finish();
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
                Editor.Mirror();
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

    private void Dimension()
    {
        if (Editor.AddDimension() is { } id)
        {
            EditDimension(id);
        }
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
        OpenValueBox(at, dimension.Value.Text, text => Editor.SetDimension(constraintId, text));
    }

    private void Offset()
    {
        // Starts at 2 mm (a typical printed wall); the box then edits the new parameter.
        if (Editor.Offset(2) is { } parameter)
        {
            OpenValueBox(_pointer, "2 mm", text => Editor.SetParameter(parameter, text), $"{parameter} (negative: other side)");
        }
    }

    private void OpenValueBox(Point at, string initial, Func<string, bool> apply, string? label = null)
    {
        CloseDimensionBox();
        var box = new TextBox
        {
            Text = initial,
            Width = 150,
            FontSize = 13,
            PlaceholderText = label ?? "value or expression",
            Background = new SolidColorBrush(Color.FromRgb(24, 26, 30)),
        };
        ToolTip.SetTip(box, (label is null ? "" : label + "\n") + "Enter applies · Esc closes · use parameters, e.g. wall * 2");
        Canvas.SetLeft(box, at.X - 75);
        Canvas.SetTop(box, at.Y - 14);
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
        _inputLayer.Children.Add(box);
        _dimensionBox = box;
        box.AttachedToVisualTree += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
    }

    private void CloseDimensionBox(bool focusViewport = true)
    {
        if (_dimensionBox is { } box)
        {
            _dimensionBox = null;
            _inputLayer.Children.Remove(box);
            if (focusViewport)
            {
                _viewport.Focus();
            }
        }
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
            Background = new SolidColorBrush(Color.FromArgb(240, 30, 32, 36)),
            BorderBrush = Brushes.Gray,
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

    private Control BuildToolbar()
    {
        Button Make(string text, string tip, Action action)
        {
            var button = new Button { Content = text, FontSize = 12, Padding = new Thickness(7, 3), Margin = new Thickness(1), MinWidth = 0, Focusable = false };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) =>
            {
                action();
                _viewport.Focus();
            };
            return button;
        }

        Button Tool(SketchTool tool, string text, string tip)
        {
            var button = Make(text, tip, () => Editor.Tool = tool);
            _toolButtons[tool] = button;
            return button;
        }

        Button Constraint(ConstraintCommand command, string text, string tip) => Make(text, $"{command}: {tip}", () => Editor.Apply(command));

        static Control Gap() => new Border { Width = 10 };

        var tools = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Tool(SketchTool.Select, "Select", "Select, box-select (right-to-left: crossing) and drag (Esc); hold still to pick from overlapping items"),
                (_lassoButton = Make("Lasso", "Drag on empty space draws a lasso instead of a box", () =>
                {
                    Editor.Lasso = !Editor.Lasso;
                    OnEditorChanged();
                })),
                Tool(SketchTool.Line, "Line", "Line chain (L); Enter ends"),
                Tool(SketchTool.Rectangle, "Rect", "Two-point rectangle (R)"),
                Tool(SketchTool.CenterRectangle, "Center rect", "Center rectangle (Shift+R)"),
                Tool(SketchTool.Circle, "Circle", "Center-radius circle (C)"),
                Tool(SketchTool.Arc, "Arc", "Center arc, counter-clockwise (A)"),
                Tool(SketchTool.ThreePointArc, "3pt arc", "Arc through three points: start, end, a point on it (Shift+A)"),
                Tool(SketchTool.TangentArc, "Tangent arc", "Arc continuing a line or arc from its end"),
                Tool(SketchTool.Point, "Point", "Point (P)"),
                Gap(),
                Tool(SketchTool.Fillet, "Fillet", "Round the corner of two lines; then type the radius (Shift+F)"),
                Tool(SketchTool.Trim, "Trim", "Remove the clicked piece between intersections (T)"),
                Tool(SketchTool.Extend, "Extend", "Extend a line to the next curve (E)"),
                Make("Offset", "Offset the selected curves (chains stay joined); then type the distance (O)", Offset),
                Make("Mirror", "Mirror the selection about the selected axis or construction line (M)", () => Editor.Mirror()),
                (_projectButton = Make("Project", "Project model edges and vertices onto the sketch: click them, Esc ends", () => SetProjecting(!_projecting))),
                Gap(),
                Make("Dimension", "Dimension the selection, then type a value or expression (D)", Dimension),
                Make("Construction", "Toggle construction on selected curves (X)", () => Editor.ToggleConstruction()),
                Make("Delete", "Delete selection (Del)", () => Editor.DeleteSelection()),
                Gap(),
                Constraint(ConstraintCommand.Coincident, "⦿", "two points, or a point and a curve"),
                Constraint(ConstraintCommand.Horizontal, "H", "lines, or two points"),
                Constraint(ConstraintCommand.Vertical, "V", "lines, or two points"),
                Constraint(ConstraintCommand.Parallel, "∥", "two lines"),
                Constraint(ConstraintCommand.Perpendicular, "⊥", "two lines"),
                Constraint(ConstraintCommand.Tangent, "T", "a circle/arc and a line or circle/arc"),
                Constraint(ConstraintCommand.Equal, "=", "lines, or circles/arcs"),
                Constraint(ConstraintCommand.Concentric, "◎", "two circles/arcs"),
                Constraint(ConstraintCommand.Midpoint, "M", "a point and a line"),
                Constraint(ConstraintCommand.Symmetric, "S", "two points and a line or centre point"),
                Constraint(ConstraintCommand.Fix, "Fix", "points or curves"),
                Gap(),
                Make("Finish sketch", "Leave the sketch (Ctrl+Enter)", () => _finish()),
            },
        };
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 30, 32, 36)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Children = { tools, _status } },
        };
    }

    private void OnEditorChanged()
    {
        var active = new SolidColorBrush(Color.FromRgb(46, 104, 170));
        foreach (var (tool, button) in _toolButtons)
        {
            button.Background = tool == Editor.Tool && !_projecting ? active : null;
        }
        _lassoButton?.Background = Editor.Lasso ? active : null;
        _projectButton?.Background = _projecting ? active : null;
        var solution = Editor.Solution;
        var state = solution.Conflicting.Count > 0 ? $"over-constrained ({string.Join(", ", solution.Conflicting)})"
            : solution.DegreesOfFreedom switch
            {
                null => "no constraints",
                0 => "fully constrained",
                var n => $"{n} DOF",
            };
        var name = Editor.Feature.Name;
        var selection = Editor.Selection.Count > 0 ? $" · {Editor.Selection.Count} selected" : "";
        var hover = Editor.Candidates.Count > 1 ? $" · {Editor.CandidateIndex % Editor.Candidates.Count + 1}/{Editor.Candidates.Count} under cursor (Tab)" : "";
        var hint = _projecting ? "Project: click model edges or vertices; Esc ends." : Editor.Message ?? Editor.Hint;
        _status.Text = $"{name} · {state}{selection}{hover} — {hint}";
        _status.Foreground = solution.Conflicting.Count > 0 ? Brushes.OrangeRed : Brushes.LightGray;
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
    private static readonly IBrush Free = new SolidColorBrush(Color.FromRgb(90, 170, 255));
    private static readonly IBrush Fixed = new SolidColorBrush(Color.FromRgb(235, 235, 235));
    private static readonly IBrush ConstructionBrush = new SolidColorBrush(Color.FromRgb(235, 150, 70));
    private static readonly IBrush SelectedBrush = new SolidColorBrush(Color.FromRgb(255, 200, 60));
    private static readonly IBrush HoverBrush = new SolidColorBrush(Color.FromRgb(255, 240, 170));
    private static readonly IBrush PreviewBrush = new SolidColorBrush(Color.FromRgb(170, 190, 210));
    private static readonly IBrush DimBrush = new SolidColorBrush(Color.FromArgb(150, 150, 170, 190));
    private static readonly IBrush AnnotationBack = new SolidColorBrush(Color.FromArgb(215, 24, 26, 30));
    private static readonly IBrush DimensionBrush = new SolidColorBrush(Color.FromRgb(210, 210, 210));
    private static readonly IBrush XAxisBrush = new SolidColorBrush(Color.FromArgb(140, 220, 80, 80));
    private static readonly IBrush YAxisBrush = new SolidColorBrush(Color.FromArgb(140, 90, 200, 90));

    private readonly Viewport _viewport;

    public SketchOverlay(Viewport viewport)
    {
        _viewport = viewport;
        IsHitTestVisible = false;
        ClipToBounds = true;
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

        foreach (var (id, curve) in solution.Curves)
        {
            if (curve is PointCurve)
            {
                continue;
            }
            var item = new SketchItem(SketchItemKind.Curve, id);
            var isConstruction = construction.Contains(id);
            var brush = selection.Contains(item) ? SelectedBrush : hovered == item ? HoverBrush : isConstruction ? ConstructionBrush : StateBrush(id);
            var width = hovered == item || selection.Contains(item) ? 2.6 : 1.6;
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

        foreach (var preview in editor.Preview)
        {
            DrawCurve(context, P, preview, new Pen(PreviewBrush, 1.4, DashStyle.Dash));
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
            DrawAnnotation(context, mode, annotation, hovered == annotation.Item, selection.Contains(annotation.Item));
        }

        if (editor.Snap is { } snap && P(snap.Position) is { } snapAt)
        {
            if (snap.PointRef is not null)
            {
                context.DrawEllipse(null, new Pen(SelectedBrush, 1.5), snapAt, 7, 7);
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
                var tint = Color.FromRgb(90, 150, 255);
                context.DrawGeometry(new SolidColorBrush(tint, 0.12), new Pen(new SolidColorBrush(tint), 1, DashStyle.Dash), geometry);
            }
        }

        if (editor.SelectionBox is { } box && P(box.A) is { } a && P(box.B) is { } b)
        {
            var rect = new Rect(a, b).Normalize();
            var tint = box.Crossing ? Color.FromRgb(90, 200, 120) : Color.FromRgb(90, 150, 255);
            context.FillRectangle(new SolidColorBrush(tint, 0.12), rect);
            context.DrawRectangle(new Pen(new SolidColorBrush(tint), 1, box.Crossing ? DashStyle.Dash : null), rect);
        }
    }

    private void DrawAnnotation(DrawingContext context, SketchMode mode, Annotation annotation, bool hovered, bool selected)
    {
        var brush = selected ? SelectedBrush : hovered ? HoverBrush : DimensionBrush;
        if (annotation.IsDimension && annotation.From is { } from && annotation.To is { } to)
        {
            var (a, b) = (mode.ToScreen(from), mode.ToScreen(to));
            DrawSegment(context, a, b, new Pen(brush, 1));
            foreach (var end in new[] { a, b })
            {
                if (end is { } e)
                {
                    context.DrawEllipse(brush, null, e, 2, 2);
                }
            }
        }
        if (mode.ToScreen(annotation.Anchor) is { } at)
        {
            DrawLabel(context, at, annotation.Text, brush, annotation.IsDimension ? 12 : 10, framed: !annotation.IsDimension || hovered || selected);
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
