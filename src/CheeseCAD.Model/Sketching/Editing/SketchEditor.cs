using System.Globalization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using static CheeseCAD.Model.Sketching.Editing.SketchGeometry;

namespace CheeseCAD.Model.Sketching.Editing;

public enum SketchItemKind
{
    Point,
    Curve,
    Constraint,
}

/// <summary>Something selectable in a sketch: a point (<c>e3.start</c>, <c>origin</c>), a curve (<c>e3</c>, <c>x-axis</c>) or a constraint (<c>c4</c>).</summary>
public readonly record struct SketchItem(SketchItemKind Kind, string Ref)
{
    public override string ToString() => $"{Kind} {Ref}";
}

public enum SketchTool
{
    Select,
    Line,
    Rectangle,
    CenterRectangle,
    Circle,
    Arc,
    ThreePointArc,
    TangentArc,
    Point,
    Fillet,
    Trim,
    Extend,
    /// <summary>Regular polygon with its corners on a construction circle: centre, then a corner.</summary>
    Polygon,
    /// <summary>Regular polygon around a construction circle: centre, then the middle of a side.</summary>
    CircumscribedPolygon,
    /// <summary>Click the items to dimension, then click where the label goes.</summary>
    Dimension,
    /// <summary>Click the items for <see cref="SketchEditor.ActiveConstraint"/>; it's added as soon as they fit.</summary>
    Constrain,
    /// <summary>Click the geometry to mirror, then (after Enter) the line to mirror about.</summary>
    Mirror,
}

public enum ConstraintCommand
{
    Coincident,
    Horizontal,
    Vertical,
    Parallel,
    Perpendicular,
    Tangent,
    Equal,
    Concentric,
    Midpoint,
    Symmetric,
    Fix,
}

/// <summary>
/// A constraint glyph or dimension to draw. Dimensions have a measuring line from
/// <see cref="From"/> to <see cref="To"/>.
/// </summary>
public sealed record Annotation(SketchItem Item, Vec2 Anchor, string Text, bool IsDimension, Vec2? From = null, Vec2? To = null)
{
    /// <summary>Thin lines: extension lines from the measured geometry, leaders to a moved label.</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B)> Extensions { get; init; } = [];

    /// <summary>For angles: the arc the angle is measured along (start and sweep in radians).</summary>
    public (Vec2 Center, double Radius, double Start, double Sweep)? Arc { get; init; }
}

/// <summary>Where the cursor snapped while drawing, and what will be inferred from it.</summary>
/// <param name="SecondCurveRef">With <paramref name="CurveRef"/>: the point is where the two curves cross.</param>
public sealed record SnapResult(
    Vec2 Position,
    string? PointRef = null,
    string? CurveRef = null,
    bool Horizontal = false,
    bool Vertical = false,
    string? SecondCurveRef = null);

/// <summary>
/// Interactive sketch editing, independent of any UI toolkit. The host feeds it pointer
/// positions in sketch-plane coordinates plus the size of a screen pixel there; it
/// keeps the solved sketch, selection, hover candidates (cycled with Tab), drawing
/// previews and annotations up to date. Every change is one undoable transaction on
/// the document, and is checked by solving first: changes that would over-constrain
/// the sketch are refused with a message.
/// </summary>
public sealed partial class SketchEditor
{
    private const double PickPixels = 8;
    private const double AngleSnap = 2.5 * Math.PI / 180;

    private readonly Document _document;
    private readonly Func<ParameterValues> _parameters;
    private readonly Action<string, Action> _commit;
    private readonly HashSet<SketchItem> _selection = [];
    private readonly List<SketchItem> _candidates = [];
    private readonly List<Vec2> _clicks = [];
    private readonly List<SnapResult> _snaps = [];
    private SketchSolution? _dragSolution;
    private (Vec2 Start, SketchItem Item, Dictionary<string, Vec2> Origins)? _drag;
    private Vec2? _boxStart;
    private SketchItem? _clickItem;
    private Vec2 _pointer;
    private double _pixel = 0.1;
    private SketchTool _tool;
    private (string Id, Vec2 Start, Vec2 Offset)? _labelDrag;
    private readonly Dictionary<string, Vec2> _labelOverride = new(StringComparer.Ordinal);
    private string? _chainEnd;
    private string? _chainFirst;

    public SketchEditor(Document document, string sketchId, Func<ParameterValues>? parameters = null, Action<string, Action>? commit = null)
    {
        _document = document;
        SketchId = sketchId;
        _parameters = parameters ?? (() => document.EvaluateParameters());
        _commit = commit ?? document.Transact;
        if (document.Root.Find(sketchId) is not SketchFeature)
        {
            throw new ArgumentException($"'{sketchId}' isn't a sketch.", nameof(sketchId));
        }
        Refresh();
    }

    public string SketchId { get; }

    /// <summary>The sketch being edited (looked up each time: undo replaces the document's features).</summary>
    public SketchFeature Feature => _document.Root.Find(SketchId) as SketchFeature
        ?? throw new InvalidOperationException($"Sketch {SketchId} no longer exists.");

    /// <summary>The solved sketch; while dragging, the drag's live solution.</summary>
    public SketchSolution Solution { get; private set; } = null!;

    /// <summary>Last problem or hint for the user (cleared by the next successful action).</summary>
    public string? Message { get; private set; }

    public IReadOnlySet<SketchItem> Selection => _selection;

    /// <summary>Everything under the cursor, best first; <see cref="Hovered"/> is the one Tab has cycled to.</summary>
    public IReadOnlyList<SketchItem> Candidates => _candidates;

    public int CandidateIndex { get; private set; }

    public SketchItem? Hovered => _candidates.Count == 0 ? null : _candidates[CandidateIndex % _candidates.Count];

    /// <summary>Geometry the active tool would create (drawn dashed).</summary>
    public IReadOnlyList<SketchCurve> Preview { get; private set; } = [];

    public SnapResult? Snap { get; private set; }

    /// <summary>Box selection in progress: corners, and whether it's a crossing box (dragged right to left).</summary>
    public (Vec2 A, Vec2 B, bool Crossing)? SelectionBox => _boxStart is { } s && (_pointer - s).Length > 3 * _pixel
        ? (s, _pointer, _pointer.X < s.X)
        : null;

    public bool IsDragging => _dragSolution is not null;

    /// <summary>Raised after anything visible changed.</summary>
    public event Action? Changed;

    public SketchTool Tool
    {
        get => _tool;
        set
        {
            if (_tool is SketchTool.Dimension or SketchTool.Constrain or SketchTool.Mirror && value != _tool)
            {
                _selection.Clear();
            }
            MirrorPickingLine = false;
            _tool = value;
            if (value != SketchTool.Constrain)
            {
                ActiveConstraint = null;
            }
            ResetTool();
            Message = Hint;
            Changed?.Invoke();
        }
    }

    /// <summary>What the active tool expects next.</summary>
    public string Hint => DrawInputs.Count > 0
        ? ToolHint + " Or type sizes: Tab moves between them, Enter places."
        : ToolHint;

    private string ToolHint => _tool switch
    {
        SketchTool.Line => _clicks.Count == 0 ? "Line: click the start point." : "Line: click the next point; Enter or Esc ends the chain.",
        SketchTool.Rectangle => _clicks.Count == 0 ? "Rectangle: click the first corner." : "Rectangle: click the opposite corner.",
        SketchTool.CenterRectangle => _clicks.Count == 0 ? "Center rectangle: click the centre." : "Center rectangle: click a corner.",
        SketchTool.Circle => _clicks.Count == 0 ? "Circle: click the centre." : "Circle: click a point on the circle.",
        SketchTool.Arc => _clicks.Count switch
        {
            0 => "Arc: click the centre.",
            1 => "Arc: click the start point.",
            _ => "Arc: click the end point (counter-clockwise).",
        },
        SketchTool.ThreePointArc => _clicks.Count switch
        {
            0 => "3-point arc: click the start point.",
            1 => "3-point arc: click the end point.",
            _ => "3-point arc: click a point the arc passes through.",
        },
        SketchTool.TangentArc => _clicks.Count == 0 ? "Tangent arc: click the end of a line or arc." : "Tangent arc: click the end point.",
        SketchTool.Polygon => _clicks.Count == 0 ? $"Polygon ({PolygonSides} sides): click the centre." : "Polygon: click a corner.",
        SketchTool.CircumscribedPolygon => _clicks.Count == 0 ? $"Polygon ({PolygonSides} sides): click the centre." : "Polygon: click the middle of a side.",
        SketchTool.Point => "Point: click to place.",
        SketchTool.Fillet => "Fillet: click a corner where two lines meet.",
        SketchTool.Trim => "Trim: click the piece of a curve to remove (between intersections).",
        SketchTool.Extend => "Extend: click a line near the end to extend to the next curve.",
        SketchTool.Dimension when DimensionPreview is not null => "Dimension: click where the label goes (or click another item to change what's measured). Esc ends.",
        SketchTool.Dimension => _selection.Count == 0
            ? "Dimension: click a line, circle or arc, or two points, a point and a line, two lines (angle, or distance if parallel), or two circles/arcs. Esc ends."
            : "Dimension: click the next item. Esc ends.",
        SketchTool.Constrain when ActiveConstraint is { } c => _selection.Count == 0
            ? $"{Words(c)}: click {Expectation(c)}. Esc ends."
            : $"{Words(c)}: {_selection.Count} picked — click the rest ({Expectation(c)}). Esc ends.",
        SketchTool.Mirror when MirrorPickingLine => "Mirror: click the line or axis to mirror about. Esc ends.",
        SketchTool.Mirror => _selection.Count == 0
            ? "Mirror: click the geometry to mirror, then Enter and click the mirror line (or click an axis right away). Esc ends."
            : $"Mirror: {_selection.Count} picked — click more, or Enter and then click the mirror line. Esc ends.",
        _ when Lasso => "Select (lasso): click; drag on empty space to lasso; Tab cycles overlapping items.",
        _ => "Select: click or box-select; drag to move; Tab cycles overlapping items.",
    };

    /// <summary>Re-solves after an outside change (undo, parameter edit).</summary>
    public void Refresh()
    {
        var feature = Feature;
        Solution = feature.Solve(_parameters());
        _selection.RemoveWhere(item => !Exists(item));
        _candidates.RemoveAll(item => !Exists(item));
        Changed?.Invoke();
    }

    private bool Exists(SketchItem item) => item.Kind switch
    {
        SketchItemKind.Constraint => Feature.Constraints.Any(c => c.Id == item.Ref),
        SketchItemKind.Point => item.Ref == "origin" || TryPoint(item.Ref, out _),
        _ => item.Ref is "x-axis" or "y-axis" || Solution.Curves.ContainsKey(item.Ref),
    };

    // ---------------------------------------------------------------- pointer input

    /// <param name="p">Cursor in sketch coordinates.</param>
    /// <param name="pixel">Size of one screen pixel at the cursor, in sketch units.</param>
    public void PointerMoved(Vec2 p, double pixel)
    {
        _pointer = p;
        _pixel = pixel;
        if (_labelDrag is { } label)
        {
            if (_labelOverride.ContainsKey(label.Id) || (p - label.Start).Length > 3 * pixel)
            {
                _labelOverride[label.Id] = label.Offset + (p - label.Start);
                Changed?.Invoke();
            }
            return;
        }
        if (_drag is { } drag)
        {
            if (_dragSolution is null && (p - drag.Start).Length < 3 * pixel)
            {
                return;
            }
            if (DragTowards(drag.Origins, p - drag.Start) is { } solution)
            {
                _dragSolution = solution;
                Solution = solution;
            }
            Changed?.Invoke();
            return;
        }
        if (_boxStart is null && _lassoPath is null)
        {
            UpdateCandidates(p);
        }
        if (_lassoPath is { } path && (path.Count == 0 || (path[^1] - p).Length > 2 * pixel))
        {
            path.Add(p);
        }
        if (_tool is SketchTool.Trim or SketchTool.Extend or SketchTool.Fillet)
        {
            // These act on existing geometry: show what a click would do.
            Snap = null;
            Preview = _tool switch
            {
                SketchTool.Trim => TrimPlan(p) is { } plan ? [plan.Removed] : [],
                SketchTool.Extend => ExtendPlan(p) is { } ext ? [new LineCurve(ext.From, ext.To)] : [],
                _ => FilletPlan(p, null) is { } fillet ? [fillet.Arc] : [],
            };
        }
        else if (_tool is not (SketchTool.Select or SketchTool.Dimension or SketchTool.Constrain or SketchTool.Mirror))
        {
            Snap = Constrained(SnapAt(p, _clicks.Count > 0 ? _clicks[^1] : null));
            Preview = BuildPreview(Snap.Position);
        }
        Changed?.Invoke();
    }

    public void PointerPressed(Vec2 p, double pixel, bool additive)
    {
        PointerMoved(p, pixel);
        switch (_tool)
        {
            case SketchTool.Trim:
                Trim(p);
                return;
            case SketchTool.Extend:
                Extend(p);
                return;
            case SketchTool.Fillet:
                Fillet(p);
                return;
            case SketchTool.Dimension:
                DimensionClick(p);
                return;
            case SketchTool.Constrain:
                ConstrainClick();
                return;
            case SketchTool.Mirror:
                MirrorClick();
                return;
            case not SketchTool.Select:
                Click(Snap ?? new SnapResult(p));
                return;
        }
        if (Hovered is { Kind: SketchItemKind.Point or SketchItemKind.Curve } item && item.Ref is not ("origin" or "x-axis" or "y-axis"))
        {
            _drag = (p, item, DragOrigins(item));
        }
        else if (Hovered is { Kind: SketchItemKind.Constraint } dimensionItem
                 && Feature.Constraints.FirstOrDefault(c => c.Id == dimensionItem.Ref) is SketchDimension dimension
                 && LabelOffset(dimension) is { } offset)
        {
            // Dimension labels can be dragged anywhere.
            _labelDrag = (dimension.Id, p, offset);
            _clickItem = dimensionItem;
        }
        else if (Hovered is { } fixedItem)
        {
            // Constraints, the origin and the axes: selectable, not draggable.
            _clickItem = fixedItem;
        }
        else if (Lasso)
        {
            _lassoPath = [p];
        }
        else
        {
            _boxStart = p;
        }
    }

    public void PointerReleased(Vec2 p, double pixel, bool additive)
    {
        _pointer = p;
        _pixel = pixel;
        if (_labelDrag is { } label)
        {
            _labelDrag = null;
            _clickItem = null;
            if (_labelOverride.Remove(label.Id, out var offset))
            {
                MoveLabel(label.Id, offset);
            }
            else
            {
                SelectClicked(new SketchItem(SketchItemKind.Constraint, label.Id), additive);
            }
            return;
        }
        if (_drag is { } drag)
        {
            _drag = null;
            if (_dragSolution is { } solution)
            {
                _dragSolution = null;
                CommitSolution("Drag", solution);
                return;
            }
            SelectClicked(drag.Item, additive);
            return;
        }
        if (_clickItem is { } clicked)
        {
            _clickItem = null;
            SelectClicked(clicked, additive);
            return;
        }
        if (_lassoPath is { } path)
        {
            _lassoPath = null;
            if (path.Count >= 3)
            {
                LassoSelect(path, additive);
            }
            else
            {
                SelectClicked(null, additive);
            }
            UpdateCandidates(p);
            Changed?.Invoke();
            return;
        }
        if (_boxStart is { } start)
        {
            var box = SelectionBox;
            _boxStart = null;
            if (box is { } b)
            {
                BoxSelect(b.A, b.B, b.Crossing, additive);
            }
            else if (_tool == SketchTool.Select)
            {
                SelectClicked(null, additive);
            }
            UpdateCandidates(p);
            Changed?.Invoke();
        }
    }

    /// <summary>Tab: the next of the overlapping items under the cursor becomes the hovered one.</summary>
    public void CycleCandidates()
    {
        if (_candidates.Count > 1)
        {
            CandidateIndex = (CandidateIndex + 1) % _candidates.Count;
            Changed?.Invoke();
        }
    }

    /// <summary>Picks a specific candidate (e.g. from a disambiguation list) as if clicked.</summary>
    public void SelectCandidate(SketchItem item, bool additive) => SelectClicked(item, additive);

    /// <summary>Esc: cancels the tool's current step, then the tool, then the selection.</summary>
    public void Cancel()
    {
        _lassoPath = null;
        _boxStart = null;
        _clickItem = null;
        if (_labelDrag is { } label)
        {
            _labelDrag = null;
            _labelOverride.Remove(label.Id);
            Changed?.Invoke();
            return;
        }
        if (_drag is not null)
        {
            _drag = null;
            _dragSolution = null;
            Refresh();
            return;
        }
        if (_tool != SketchTool.Select)
        {
            // One Esc ends the tool (and whatever it was in the middle of): back to selecting.
            Tool = SketchTool.Select;
            return;
        }
        _selection.Clear();
        Message = Hint;
        Changed?.Invoke();
    }

    /// <summary>Enter: ends a line chain.</summary>
    public void Finish()
    {
        ResetTool();
        Message = Hint;
        Changed?.Invoke();
    }

    public void SelectAll()
    {
        foreach (var id in Solution.Curves.Keys)
        {
            _selection.Add(new SketchItem(Solution.Curves[id] is PointCurve ? SketchItemKind.Point : SketchItemKind.Curve, id));
        }
        Changed?.Invoke();
    }

    private void SelectClicked(SketchItem? item, bool additive)
    {
        if (!additive)
        {
            _selection.Clear();
        }
        if (item is { } i && !_selection.Remove(i))
        {
            _selection.Add(i);
        }
        Changed?.Invoke();
    }

    private void BoxSelect(Vec2 a, Vec2 b, bool crossing, bool additive)
    {
        if (!additive)
        {
            _selection.Clear();
        }
        var (min, max) = (new Vec2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Vec2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
        bool Inside(Vec2 p) => p.X >= min.X && p.X <= max.X && p.Y >= min.Y && p.Y <= max.Y;
        foreach (var (id, curve) in Solution.Curves)
        {
            var samples = Samples(curve).ToList();
            var hit = crossing ? samples.Any(Inside) : samples.All(Inside);
            if (hit)
            {
                _selection.Add(new SketchItem(curve is PointCurve ? SketchItemKind.Point : SketchItemKind.Curve, id));
            }
        }
    }

    /// <summary>How far the dragged points had got (cursor offset of the last solution shown).</summary>
    private Vec2 _dragDelta;

    /// <summary>
    /// Moves the dragged points towards <paramref name="delta"/> from where they started. Each step
    /// starts from the last solution and must move the geometry continuously: a sketch often has
    /// several solutions (a polygon can fold, an arc flip), and solving from scratch can jump to
    /// another one. A step that jumps is split into smaller ones; if that doesn't help, the
    /// geometry stays where it was.
    /// </summary>
    private SketchSolution? DragTowards(Dictionary<string, Vec2> origins, Vec2 delta)
    {
        var current = _dragSolution ?? Solution;
        var reached = _dragSolution is null ? new Vec2(0, 0) : _dragDelta;
        SketchSolution? last = null;
        var time = System.Diagnostics.Stopwatch.StartNew();
        for (var guard = 0; guard < 64 && (delta - reached).Length > 1e-12; guard++)
        {
            // A big sketch pulled where it can't go takes many tiny steps; the next pointer move carries on from here.
            if (last is not null && time.ElapsedMilliseconds > 60)
            {
                break;
            }
            var step = delta - reached;
            // A step about as long as the geometry is big can land on another solution (a
            // hexagon folds into a triangle when its corner jumps across it), so take small ones.
            var most = MaxDragStep(current, origins);
            if (step.Length > most)
            {
                step *= most / step.Length;
            }
            SketchSolution? next = null;
            for (var split = 0; split < 6 && (split == 0 || time.ElapsedMilliseconds < 120); split++)
            {
                next = DragStep(current, origins, reached, reached + step);
                if (next is not null)
                {
                    break;
                }
                step /= 2;
            }
            if (next is null)
            {
                break;
            }
            reached += step;
            current = next;
            last = next;
        }
        if (last is not null)
        {
            _dragDelta = reached;
        }
        return last;
    }

    /// <summary>
    /// The longest drag step that keeps to the current solution: a quarter of the smallest
    /// line or radius at the dragged points (but at least a couple of pixels). Only curves
    /// there count, so a tiny fillet elsewhere doesn't slow every drag down.
    /// </summary>
    private double MaxDragStep(SketchSolution solution, Dictionary<string, Vec2> origins)
    {
        var floor = 2 * _pixel;
        var dragged = new List<Vec2>();
        foreach (var reference in origins.Keys)
        {
            var dot = reference.IndexOf('.');
            var (id, role) = dot < 0 ? (reference, "") : (reference[..dot], reference[(dot + 1)..]);
            if (solution.Curves.TryGetValue(id, out var curve))
            {
                dragged.AddRange(Points(curve).Where(p => p.Role == role).Select(p => p.Position));
            }
        }
        var smallest = double.PositiveInfinity;
        foreach (var curve in solution.Curves.Values)
        {
            if (!Points(curve).Any(p => dragged.Any(d => (d - p.Position).Length <= 1e-6 * floor)))
            {
                continue;
            }
            var size = curve switch
            {
                LineCurve l => (l.End - l.Start).Length,
                CircleCurve c => c.Radius,
                ArcCurve a => a.Radius,
                _ => double.PositiveInfinity,
            };
            if (size >= floor)
            {
                smallest = Math.Min(smallest, size);
            }
        }
        return Math.Max(floor, smallest / 4);
    }

    /// <summary>One continuous drag step from <paramref name="fromDelta"/> (solved as <paramref name="from"/>) to <paramref name="delta"/>; null if it can't be solved or jumps.</summary>
    private SketchSolution? DragStep(SketchSolution from, Dictionary<string, Vec2> origins, Vec2 fromDelta, Vec2 delta)
    {
        var start = Feature.Entities.Select(e => from.Curves.TryGetValue(e.Id, out var c) ? SketchEntity.FromCurve(e, c) : e).ToList();
        var moved = origins.ToDictionary(kv => kv.Key, kv => kv.Value + delta, StringComparer.Ordinal);
        var limit = 4 * (delta - fromDelta).Length + 2 * _pixel;
        // Hold the dragged points under the cursor; if the constraints don't allow that,
        // let the solver settle as close as it can.
        foreach (var pin in new[] { true, false })
        {
            var solution = SketchSolver.Solve(start, Feature.Constraints, _parameters(), moved, pin);
            if (solution.Succeeded && Jump(from, solution) <= limit && !Collapses(from, solution))
            {
                return solution;
            }
        }
        return null;
    }

    /// <summary>
    /// Whether a line or circle shrinks to (nearly) nothing between two solutions. Where
    /// geometry degenerates, the sketch's solutions meet (a regular polygon shrunk to a dot
    /// is also a folded one), so the drag must not pass through there: it could come out
    /// as another shape. Geometry that already was that small may stay so.
    /// </summary>
    private bool Collapses(SketchSolution a, SketchSolution b)
    {
        var floor = 2 * _pixel;
        foreach (var (id, before) in a.Curves)
        {
            if (!b.Curves.TryGetValue(id, out var after))
            {
                continue;
            }
            var (sizeBefore, sizeAfter) = (before, after) switch
            {
                (LineCurve l, LineCurve m) => ((l.End - l.Start).Length, (m.End - m.Start).Length),
                (CircleCurve c, CircleCurve d) => (c.Radius, d.Radius),
                (ArcCurve c, ArcCurve d) => (c.Radius, d.Radius),
                _ => (0.0, 0.0),
            };
            if (sizeAfter < floor && sizeAfter < sizeBefore)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The furthest any defining point (end, centre; radius change) moved between two solutions.</summary>
    private static double Jump(SketchSolution a, SketchSolution b)
    {
        var most = 0.0;
        foreach (var (id, before) in a.Curves)
        {
            if (!b.Curves.TryGetValue(id, out var after))
            {
                continue;
            }
            var moved = (before, after) switch
            {
                (LineCurve l, LineCurve m) => Math.Max((l.Start - m.Start).Length, (l.End - m.End).Length),
                (PointCurve q, PointCurve r) => (q.Position - r.Position).Length,
                (CircleCurve c, CircleCurve d) => (c.Center - d.Center).Length + Math.Abs(c.Radius - d.Radius),
                (ArcCurve c, ArcCurve d) => Math.Max((c.Center - d.Center).Length, Math.Max((c.Start - d.Start).Length, (c.End - d.End).Length)),
                _ => 0,
            };
            most = Math.Max(most, moved);
        }
        return most;
    }

    private Dictionary<string, Vec2> DragOrigins(SketchItem item)
    {
        if (item.Kind == SketchItemKind.Point && TryPoint(item.Ref, out var p))
        {
            return new(StringComparer.Ordinal) { [item.Ref] = p };
        }
        if (item.Kind == SketchItemKind.Curve && Solution.Curves.TryGetValue(item.Ref, out var curve))
        {
            // Moving a curve moves its points; circles and arcs move by their centre.
            var points = curve is CircleCurve or ArcCurve
                ? Points(curve).Where(x => x.Role == "center")
                : Points(curve);
            return points.ToDictionary(x => x.Role.Length == 0 ? item.Ref : $"{item.Ref}.{x.Role}", x => x.Position, StringComparer.Ordinal);
        }
        return new(StringComparer.Ordinal);
    }

    // ---------------------------------------------------------------- hit testing

    private void UpdateCandidates(Vec2 p)
    {
        var found = HitTest(p, PickPixels * _pixel);
        // Keep the Tab choice only while the cursor stays over the same items.
        if (!found.ToHashSet().SetEquals(_candidates))
        {
            CandidateIndex = 0;
        }
        else if (Hovered is { } h)
        {
            CandidateIndex = Math.Max(0, found.IndexOf(h));
        }
        _candidates.Clear();
        _candidates.AddRange(found);
    }

    /// <summary>Items within <paramref name="tolerance"/> of <paramref name="p"/>: points, then constraints, then curves, nearest first.</summary>
    public List<SketchItem> HitTest(Vec2 p, double tolerance)
    {
        var hits = new List<(int Priority, double Distance, SketchItem Item)>();
        var seenPoints = new List<Vec2>();
        foreach (var (reference, position) in AllPoints())
        {
            var d = (position - p).Length;
            // One entry per location: coincident points are the same point.
            if (d <= tolerance && !seenPoints.Any(s => (s - position).Length < 1e-9))
            {
                seenPoints.Add(position);
                hits.Add((0, d, new SketchItem(SketchItemKind.Point, reference)));
            }
        }
        foreach (var annotation in Annotations(_pixel))
        {
            // Labels are hit anywhere on their text (roughly 6.5 px per character at 12 px).
            var offset = annotation.Anchor - p;
            var halfWidth = Math.Max(tolerance * 1.5, (annotation.Text.Length * 3.4 + 4) * _pixel);
            if (Math.Abs(offset.X) <= halfWidth && Math.Abs(offset.Y) <= Math.Max(tolerance, 9 * _pixel))
            {
                hits.Add((1, offset.Length, annotation.Item));
            }
        }
        foreach (var (id, curve) in Solution.Curves)
        {
            if (curve is PointCurve)
            {
                continue;
            }
            var d = (Closest(curve, p) - p).Length;
            if (d <= tolerance)
            {
                hits.Add((2, d, new SketchItem(SketchItemKind.Curve, id)));
            }
        }
        foreach (var (axis, direction) in new[] { ("x-axis", new Vec2(1, 0)), ("y-axis", new Vec2(0, 1)) })
        {
            var d = (ClosestOnLine(Vec2.Zero, direction, p) - p).Length;
            if (d <= tolerance)
            {
                hits.Add((3, d, new SketchItem(SketchItemKind.Curve, axis)));
            }
        }
        return [.. hits.OrderBy(h => h.Priority).ThenBy(h => h.Distance).Select(h => h.Item)];
    }

    /// <summary>Every named point of the solved sketch (origin first).</summary>
    public IEnumerable<(string Ref, Vec2 Position)> AllPoints()
    {
        yield return ("origin", Vec2.Zero);
        foreach (var (id, curve) in Solution.Curves)
        {
            foreach (var (role, position) in Points(curve))
            {
                yield return (role.Length == 0 ? id : $"{id}.{role}", position);
            }
        }
    }

    public bool TryPoint(string reference, out Vec2 position)
    {
        if (reference == "origin")
        {
            position = Vec2.Zero;
            return true;
        }
        var dot = reference.IndexOf('.');
        var (id, role) = dot < 0 ? (reference, "") : (reference[..dot], reference[(dot + 1)..]);
        if (Solution.Curves.TryGetValue(id, out var curve))
        {
            foreach (var (r, p) in Points(curve))
            {
                if (r == role)
                {
                    position = p;
                    return true;
                }
            }
        }
        position = default;
        return false;
    }

    private SketchCurve? CurveOf(string reference) => reference switch
    {
        "x-axis" => new LineCurve(Vec2.Zero, new Vec2(1, 0)),
        "y-axis" => new LineCurve(Vec2.Zero, new Vec2(0, 1)),
        _ => Solution.Curves.GetValueOrDefault(reference),
    };

    // ---------------------------------------------------------------- drawing tools

    /// <summary>
    /// Where a click at <paramref name="p"/> lands: on a point, where two curves (or a curve
    /// and an axis) cross, level/plumb with the previous click, or on a curve or axis.
    /// </summary>
    public SnapResult SnapAt(Vec2 p, Vec2? previous)
    {
        var tolerance = PickPixels * _pixel;
        var point = AllPoints()
            .Select(x => (x.Ref, x.Position, Distance: (x.Position - p).Length))
            .Where(x => x.Distance <= tolerance)
            .OrderBy(x => x.Distance)
            .FirstOrDefault();
        if (point.Ref is not null)
        {
            return new SnapResult(point.Position, PointRef: point.Ref);
        }

        var snapped = p;
        var (horizontal, vertical) = (false, false);
        if (previous is { } q && (p - q).Length > tolerance)
        {
            var angle = Math.Abs(Math.Atan2(p.Y - q.Y, p.X - q.X));
            if (Math.Min(angle, Math.PI - angle) < AngleSnap)
            {
                snapped = new Vec2(p.X, q.Y);
                horizontal = true;
            }
            else if (Math.Abs(angle - Math.PI / 2) < AngleSnap)
            {
                snapped = new Vec2(q.X, p.Y);
                vertical = true;
            }
        }

        // The axes reach as far as anyone draws.
        var near = Solution.Curves
            .Where(c => c.Value is not PointCurve)
            .Append(new("x-axis", new LineCurve(new Vec2(-1e6, 0), new Vec2(1e6, 0))))
            .Append(new("y-axis", new LineCurve(new Vec2(0, -1e6), new Vec2(0, 1e6))))
            .Select(c => (c.Key, Curve: c.Value, Position: Closest(c.Value, p)))
            .Select(c => (c.Key, c.Curve, c.Position, Distance: (c.Position - p).Length))
            .Where(c => c.Distance <= tolerance)
            .OrderBy(c => c.Distance)
            .ToList();
        var crossing = near
            .SelectMany((a, i) => near.Skip(i + 1).SelectMany(b => Intersections(a.Curve, b.Curve).Select(q => (A: a.Key, B: b.Key, Position: q))))
            .Where(x => (x.Position - p).Length <= tolerance)
            .OrderBy(x => (x.Position - p).Length)
            .FirstOrDefault();
        if (crossing.A is not null)
        {
            return new SnapResult(crossing.Position, CurveRef: crossing.A, SecondCurveRef: crossing.B);
        }
        if (near.Count > 0 && !horizontal && !vertical)
        {
            return new SnapResult(near[0].Position, CurveRef: near[0].Key);
        }
        return new SnapResult(snapped, Horizontal: horizontal, Vertical: vertical);
    }

    private void ResetTool()
    {
        _clicks.Clear();
        _snaps.Clear();
        _chainEnd = null;
        _chainFirst = null;
        Preview = [];
        Snap = null;
        ClearInputs();
    }

    private void Click(SnapResult snap)
    {
        var p = snap.Position;
        if (_clicks.Count > 0 && (p - _clicks[^1]).Length < 2 * _pixel)
        {
            return;
        }
        _clicks.Add(p);
        _snaps.Add(snap);
        Message = null;
        DrawStep++;
        switch (_tool)
        {
            case SketchTool.ThreePointArc when _clicks.Count == 3:
                CreateThreePointArc();
                break;
            case SketchTool.TangentArc when _clicks.Count == 1 && TangentStart(snap.Position) is null:
                Message = "Tangent arc: start on the end of a line or arc.";
                ResetTool();
                break;
            case SketchTool.TangentArc when _clicks.Count == 2:
                CreateTangentArc();
                break;
            case SketchTool.Point:
                CreatePoint();
                break;
            case SketchTool.Line when _clicks.Count == 2:
                CreateLine();
                break;
            case SketchTool.Rectangle or SketchTool.CenterRectangle when _clicks.Count == 2:
                CreateRectangle(centered: _tool == SketchTool.CenterRectangle);
                break;
            case SketchTool.Circle when _clicks.Count == 2:
                CreateCircle();
                break;
            case SketchTool.Arc when _clicks.Count == 3:
                CreateArc();
                break;
            case SketchTool.Polygon or SketchTool.CircumscribedPolygon when _clicks.Count == 2:
                CreatePolygon();
                break;
        }
        Message ??= Hint;
        Preview = BuildPreview(p);
        Changed?.Invoke();
    }

    private List<SketchCurve> BuildPreview(Vec2 p)
    {
        if (_clicks.Count == 0)
        {
            return [];
        }
        var a = _clicks[0];
        switch (_tool)
        {
            case SketchTool.Line:
                return [new LineCurve(_clicks[^1], p)];
            case SketchTool.Rectangle:
                return RectangleLines(a, p);
            case SketchTool.CenterRectangle:
                return RectangleLines(a - (p - a), p);
            case SketchTool.Circle when (p - a).Length > 0:
                return [new CircleCurve(a, (p - a).Length)];
            case SketchTool.Polygon or SketchTool.CircumscribedPolygon when (p - a).Length > 0:
                return [new CircleCurve(a, (p - a).Length), .. PolygonLines(a, p)];
            case SketchTool.Arc when _clicks.Count == 1 && (p - a).Length > 0:
                return [new LineCurve(a, p)];
            case SketchTool.Arc when _clicks.Count == 2:
                var r = (_clicks[1] - a).Length;
                var a0 = Math.Atan2(_clicks[1].Y - a.Y, _clicks[1].X - a.X);
                var a1 = Math.Atan2(p.Y - a.Y, p.X - a.X);
                return r > 0 ? [new ArcCurve(a, r, a0, a0 + Normalize(a1 - a0))] : [];
            case SketchTool.ThreePointArc when _clicks.Count == 1:
                return [new LineCurve(a, p)];
            case SketchTool.ThreePointArc when _clicks.Count == 2:
                return ThreePointArc(_clicks[0], _clicks[1], p) is { } arc ? [arc.Arc] : [new LineCurve(_clicks[0], _clicks[1])];
            case SketchTool.TangentArc when TangentStart(a) is { } start:
                return TangentArcTo(start.Position, start.Direction, p) is { } tangent ? [tangent.Arc] : [new LineCurve(a, p)];
            default:
                return [];
        }
    }

    private static List<SketchCurve> RectangleLines(Vec2 a, Vec2 c)
    {
        var (b, d) = (new Vec2(c.X, a.Y), new Vec2(a.X, c.Y));
        return [new LineCurve(a, b), new LineCurve(b, c), new LineCurve(c, d), new LineCurve(d, a)];
    }

    /// <summary>Constraints implied by where a new point landed.</summary>
    private static IEnumerable<SketchConstraint> Inferred(SketchFeature f, SnapResult snap, string newPoint)
    {
        if (snap.PointRef is { } other)
        {
            yield return new CoincidentConstraint { Id = f.NewConstraintId(), A = newPoint, B = other };
        }
        else if (snap.CurveRef is { } curve)
        {
            yield return new PointOnConstraint { Id = f.NewConstraintId(), Point = newPoint, Curve = curve };
            if (snap.SecondCurveRef is { } second)
            {
                yield return new PointOnConstraint { Id = f.NewConstraintId(), Point = newPoint, Curve = second };
            }
        }
    }

    private void CreatePoint()
    {
        var snap = _snaps[0];
        Change("Point", (f, entities, constraints) =>
        {
            var id = f.NewEntityId();
            entities.Add(new SketchPoint { Id = id, Position = (snap.Position.X, snap.Position.Y) });
            constraints.AddRange(Inferred(f, snap, id));
        });
        ResetTool();
    }

    private void CreateLine()
    {
        var (startSnap, endSnap) = (_snaps[0], _snaps[1]);
        var previousEnd = _chainEnd;
        string? lineId = null;
        var ok = Change("Line", (f, entities, constraints) =>
        {
            lineId = f.NewEntityId();
            entities.Add(new SketchLine { Id = lineId, Start = (startSnap.Position.X, startSnap.Position.Y), End = (endSnap.Position.X, endSnap.Position.Y) });
            if (previousEnd is not null)
            {
                constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{lineId}.start", B = previousEnd });
            }
            else
            {
                constraints.AddRange(Inferred(f, startSnap, $"{lineId}.start"));
            }
            constraints.AddRange(Inferred(f, endSnap, $"{lineId}.end"));
            if (endSnap.Horizontal)
            {
                constraints.Add(new HorizontalConstraint { Id = f.NewConstraintId(), A = lineId });
            }
            else if (endSnap.Vertical)
            {
                constraints.Add(new VerticalConstraint { Id = f.NewConstraintId(), A = lineId });
            }
            LineDimensions(f, constraints, lineId);
        });
        if (!ok)
        {
            ResetTool();
            return;
        }
        _chainFirst ??= $"{lineId}.start";
        // Closing the loop (or landing on existing geometry) ends the chain.
        var closed = endSnap.PointRef is not null && (endSnap.PointRef == _chainFirst || previousEnd is null && endSnap.PointRef == startSnap.PointRef);
        if (closed || endSnap.PointRef is not null && previousEnd is not null)
        {
            ResetTool();
            return;
        }
        _chainEnd = $"{lineId}.end";
        ClearInputs();
        _clicks.RemoveAt(0);
        _snaps.RemoveAt(0);
        _snaps[0] = _snaps[0] with { PointRef = _chainEnd, CurveRef = null, SecondCurveRef = null };
    }

    private void CreateRectangle(bool centered)
    {
        var (first, second) = (_snaps[0], _snaps[1]);
        var (a, c) = centered ? (first.Position - (second.Position - first.Position), second.Position) : (first.Position, second.Position);
        if (Math.Abs(a.X - c.X) < 1e-9 || Math.Abs(a.Y - c.Y) < 1e-9)
        {
            Message = "A rectangle needs width and height.";
            ResetTool();
            return;
        }
        Change(centered ? "Center rectangle" : "Rectangle", (f, entities, constraints) =>
        {
            var lines = RectangleLines(a, c).Cast<LineCurve>().ToList();
            var ids = lines.Select(_ => f.NewEntityId()).ToList();
            for (var i = 0; i < 4; i++)
            {
                entities.Add(new SketchLine { Id = ids[i], Start = (lines[i].Start.X, lines[i].Start.Y), End = (lines[i].End.X, lines[i].End.Y) });
            }
            for (var i = 0; i < 4; i++)
            {
                constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{ids[i]}.end", B = $"{ids[(i + 1) % 4]}.start" });
            }
            constraints.Add(new HorizontalConstraint { Id = f.NewConstraintId(), A = ids[0] });
            constraints.Add(new VerticalConstraint { Id = f.NewConstraintId(), A = ids[1] });
            constraints.Add(new HorizontalConstraint { Id = f.NewConstraintId(), A = ids[2] });
            constraints.Add(new VerticalConstraint { Id = f.NewConstraintId(), A = ids[3] });
            if (centered)
            {
                var center = f.NewEntityId();
                entities.Add(new SketchPoint { Id = center, Position = (first.Position.X, first.Position.Y), Construction = true });
                constraints.Add(new SymmetricConstraint { Id = f.NewConstraintId(), A = $"{ids[0]}.start", B = $"{ids[2]}.start", About = center });
                constraints.AddRange(Inferred(f, first, center));
            }
            else
            {
                constraints.AddRange(Inferred(f, first, $"{ids[0]}.start"));
            }
            constraints.AddRange(Inferred(f, second, $"{ids[2]}.start"));
            if (Locked("Width", out var width))
            {
                constraints.Add(new DistanceDimension { Id = f.NewConstraintId(), A = $"{ids[0]}.start", B = $"{ids[0]}.end", Value = width.Text });
            }
            if (Locked("Height", out var height))
            {
                constraints.Add(new DistanceDimension { Id = f.NewConstraintId(), A = $"{ids[1]}.start", B = $"{ids[1]}.end", Value = height.Text });
            }
        });
        ResetTool();
    }

    private void CreateCircle()
    {
        var (center, rim) = (_snaps[0], _snaps[1]);
        var radius = (rim.Position - center.Position).Length;
        Change("Circle", (f, entities, constraints) =>
        {
            var id = f.NewEntityId();
            entities.Add(new SketchCircle { Id = id, Center = (center.Position.X, center.Position.Y), Radius = radius });
            constraints.AddRange(Inferred(f, center, $"{id}.center"));
            if (rim.PointRef is { } through)
            {
                constraints.Add(new PointOnConstraint { Id = f.NewConstraintId(), Point = through, Curve = id });
            }
            if (Locked("Diameter", out var diameter))
            {
                constraints.Add(new DiameterDimension { Id = f.NewConstraintId(), Curve = id, Value = diameter.Text });
            }
        });
        ResetTool();
    }

    private void CreateArc()
    {
        var (center, start, end) = (_snaps[0], _snaps[1], _snaps[2]);
        var c = center.Position;
        var radius = (start.Position - c).Length;
        var a0 = Math.Atan2(start.Position.Y - c.Y, start.Position.X - c.X);
        var a1 = Math.Atan2(end.Position.Y - c.Y, end.Position.X - c.X);
        var sweep = Normalize(a1 - a0);
        if (radius < 1e-9 || sweep < 1e-6)
        {
            Message = "An arc needs a radius and a sweep.";
            ResetTool();
            return;
        }
        Change("Arc", (f, entities, constraints) =>
        {
            var id = f.NewEntityId();
            entities.Add(new SketchArc
            {
                Id = id,
                Center = (c.X, c.Y),
                Radius = radius,
                StartAngle = a0 * 180 / Math.PI,
                EndAngle = (a0 + sweep) * 180 / Math.PI,
            });
            constraints.AddRange(Inferred(f, center, $"{id}.center"));
            constraints.AddRange(Inferred(f, start, $"{id}.start"));
            // The third click gives the direction; a point that isn't on the arc can't be its end too. Joining them
            // anyway would drag the rest of the sketch along.
            if (end.PointRef is { } p && Math.Abs((end.Position - c).Length - radius) < PickPixels * _pixel)
            {
                constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{id}.end", B = p });
            }
            if (Locked("Radius", out var lockedRadius))
            {
                constraints.Add(new RadiusDimension { Id = f.NewConstraintId(), Curve = id, Value = lockedRadius.Text });
            }
        });
        ResetTool();
    }

    // ---------------------------------------------------------------- commands on the selection

    private List<SketchItem> Selected(SketchItemKind kind) => [.. _selection.Where(s => s.Kind == kind).OrderBy(s => s.Ref, StringComparer.Ordinal)];

    private bool IsLine(string reference) => CurveOf(reference) is LineCurve;

    private bool IsCircular(string reference) => CurveOf(reference) is CircleCurve or ArcCurve;

    /// <summary>Applies a constraint to the selected items. Returns false (with <see cref="Message"/>) if they don't fit.</summary>
    public bool Apply(ConstraintCommand command)
    {
        var made = Plan(command);
        if (made.Count == 0)
        {
            Message = $"{Words(command)}: select {Expectation(command)}.";
            Changed?.Invoke();
            return false;
        }
        return Change(Words(command), (f, _, constraints) => constraints.AddRange(made.Select(m => m(f))));
    }

    /// <summary>
    /// The constraint button: applies to the selection when it fits, otherwise starts the
    /// constraint tool, which adds the constraint as soon as the clicked items fit.
    /// </summary>
    public void BeginConstraint(ConstraintCommand command)
    {
        if (_selection.Count > 0 && Plan(command).Count > 0)
        {
            if (Apply(command))
            {
                _selection.Clear();
                Changed?.Invoke();
            }
            return;
        }
        Tool = SketchTool.Constrain;
        ActiveConstraint = command;
        // A selection that can't be part of this constraint is dropped.
        if (_selection.Any(i => i.Kind == SketchItemKind.Constraint) || _selection.Count >= MaxItems(command))
        {
            _selection.Clear();
        }
        Message = Hint;
        Changed?.Invoke();
    }

    /// <summary>The constraint the <see cref="SketchTool.Constrain"/> tool adds.</summary>
    public ConstraintCommand? ActiveConstraint { get; private set; }

    private SketchItem? ClickedItem() => _candidates
        .Where(c => c.Kind != SketchItemKind.Constraint)
        .Select(c => (SketchItem?)c)
        .FirstOrDefault(c => c == Hovered) ?? _candidates.Where(c => c.Kind != SketchItemKind.Constraint).Select(c => (SketchItem?)c).FirstOrDefault();

    private void ConstrainClick()
    {
        if (ActiveConstraint is not { } command || ClickedItem() is not { } item)
        {
            return;
        }
        if (!_selection.Remove(item))
        {
            _selection.Add(item);
        }
        if (Plan(command).Count == 0 && _selection.Count >= MaxItems(command))
        {
            // Can't become a valid set any more: start over from this item.
            _selection.Clear();
            _selection.Add(item);
        }
        if (Plan(command).Count > 0)
        {
            var ok = Apply(command);
            _selection.Clear();
            if (ok)
            {
                Message = $"{Words(command)} added. Click the next items, or Esc.";
            }
            Changed?.Invoke();
            return;
        }
        Message = Hint;
        Changed?.Invoke();
    }

    private static int MaxItems(ConstraintCommand command) => command switch
    {
        ConstraintCommand.Fix => 1,
        ConstraintCommand.Symmetric => 3,
        _ => 2,
    };

    /// <summary>A command's name as words ("Perpendicular", "Midpoint").</summary>
    public static string Words(ConstraintCommand command) => command.ToString();

    private List<Func<SketchFeature, SketchConstraint>> Plan(ConstraintCommand command)
    {
        var points = Selected(SketchItemKind.Point).Select(s => s.Ref).ToList();
        var curves = Selected(SketchItemKind.Curve).Select(s => s.Ref).ToList();
        var lines = curves.Where(IsLine).ToList();
        var circular = curves.Where(IsCircular).ToList();
        var made = new List<Func<SketchFeature, SketchConstraint>>();

        switch (command)
        {
            case ConstraintCommand.Coincident when points.Count == 2 && curves.Count == 0:
                made.Add(f => new CoincidentConstraint { Id = f.NewConstraintId(), A = points[0], B = points[1] });
                break;
            case ConstraintCommand.Coincident when points.Count == 1 && curves.Count == 1:
                made.Add(f => new PointOnConstraint { Id = f.NewConstraintId(), Point = points[0], Curve = curves[0] });
                break;
            case ConstraintCommand.Horizontal or ConstraintCommand.Vertical when points.Count == 2 && curves.Count == 0:
                made.Add(f => command == ConstraintCommand.Horizontal
                    ? new HorizontalConstraint { Id = f.NewConstraintId(), A = points[0], B = points[1] }
                    : new VerticalConstraint { Id = f.NewConstraintId(), A = points[0], B = points[1] });
                break;
            case ConstraintCommand.Horizontal or ConstraintCommand.Vertical when points.Count == 0 && lines.Count > 0 && lines.Count == curves.Count:
                foreach (var line in lines.Where(l => l is not ("x-axis" or "y-axis")))
                {
                    made.Add(f => command == ConstraintCommand.Horizontal
                        ? new HorizontalConstraint { Id = f.NewConstraintId(), A = line }
                        : new VerticalConstraint { Id = f.NewConstraintId(), A = line });
                }
                break;
            case ConstraintCommand.Parallel or ConstraintCommand.Perpendicular when points.Count == 0 && lines.Count == 2 && curves.Count == 2:
                made.Add(f => command == ConstraintCommand.Parallel
                    ? new ParallelConstraint { Id = f.NewConstraintId(), A = lines[0], B = lines[1] }
                    : new PerpendicularConstraint { Id = f.NewConstraintId(), A = lines[0], B = lines[1] });
                break;
            case ConstraintCommand.Tangent when points.Count == 0 && curves.Count == 2 && circular.Count >= 1:
                made.Add(f => new TangentConstraint { Id = f.NewConstraintId(), A = curves[0], B = curves[1] });
                break;
            case ConstraintCommand.Equal when points.Count == 0 && curves.Count >= 2 && (lines.Count == curves.Count || circular.Count == curves.Count):
                for (var i = 1; i < curves.Count; i++)
                {
                    var (a, b) = (curves[0], curves[i]);
                    made.Add(f => new EqualConstraint { Id = f.NewConstraintId(), A = a, B = b });
                }
                break;
            case ConstraintCommand.Concentric when points.Count == 0 && circular.Count == 2 && curves.Count == 2:
                made.Add(f => new ConcentricConstraint { Id = f.NewConstraintId(), A = circular[0], B = circular[1] });
                break;
            case ConstraintCommand.Midpoint when points.Count == 1 && lines.Count == 1 && curves.Count == 1:
                made.Add(f => new MidpointConstraint { Id = f.NewConstraintId(), Point = points[0], Line = lines[0] });
                break;
            case ConstraintCommand.Symmetric when points.Count == 2 && lines.Count == 1 && curves.Count == 1:
                made.Add(f => new SymmetricConstraint { Id = f.NewConstraintId(), A = points[0], B = points[1], About = lines[0] });
                break;
            case ConstraintCommand.Symmetric when points.Count == 0 && lines.Count == 3 && curves.Count == 3 && SymmetricLines(lines) is var (a, b, about):
                made.Add(f => new SymmetricConstraint { Id = f.NewConstraintId(), A = a, B = b, About = about });
                break;
            case ConstraintCommand.Symmetric when points.Count == 3 && curves.Count == 0:
                made.Add(f => new SymmetricConstraint { Id = f.NewConstraintId(), A = points[0], B = points[1], About = points[2] });
                break;
            case ConstraintCommand.Fix when points.Count + curves.Count > 0:
                foreach (var target in points.Concat(curves).Where(t => t is not ("origin" or "x-axis" or "y-axis")))
                {
                    made.Add(f => new FixConstraint { Id = f.NewConstraintId(), Target = target });
                }
                break;
        }
        return made;
    }

    public static string Expectation(ConstraintCommand command) => command switch
    {
        ConstraintCommand.Coincident => "two points, or a point and a curve",
        ConstraintCommand.Horizontal or ConstraintCommand.Vertical => "lines, or two points",
        ConstraintCommand.Parallel or ConstraintCommand.Perpendicular => "two lines",
        ConstraintCommand.Tangent => "a circle/arc and a line or another circle/arc",
        ConstraintCommand.Equal => "two or more lines, or two or more circles/arcs",
        ConstraintCommand.Concentric => "two circles/arcs",
        ConstraintCommand.Midpoint => "a point and a line",
        ConstraintCommand.Symmetric => "two points and a line (or a centre point), or three lines",
        _ => "points or curves",
    };

    /// <summary>
    /// Dimensions the selection with its current measurement: a line's length, a circle's
    /// diameter, an arc's radius, the distance between two points or a point and a line,
    /// the angle between two lines (the distance between parallel ones), or the gap between two concentric circles/arcs (otherwise the distance between their
    /// centres). Returns the new dimension's id (to edit its value).
    /// </summary>
    public string? AddDimension()
    {
        if (DimensionFor() is not { } make)
        {
            Message = "Dimension: select a line, circle or arc, two points, a point and a line, two lines, or two circles/arcs.";
            Changed?.Invoke();
            return null;
        }
        return CreateDimension(make);
    }

    private string? CreateDimension(Func<SketchFeature, SketchDimension> make)
    {
        string? id = null;
        var ok = Change("Dimension", (f, _, constraints) =>
        {
            var dimension = make(f);
            id = dimension.Id;
            constraints.Add(dimension);
        });
        if (ok)
        {
            _selection.Clear();
            _selection.Add(new SketchItem(SketchItemKind.Constraint, id!));
            Changed?.Invoke();
        }
        return ok ? id : null;
    }

    /// <summary>The dimension the selected items make (with their current measurement), or null.</summary>
    private Func<SketchFeature, SketchDimension>? DimensionFor()
    {
        var points = Selected(SketchItemKind.Point).Select(s => s.Ref).ToList();
        var curves = Selected(SketchItemKind.Curve).Select(s => s.Ref).ToList();
        if (_selection.Any(s => s.Kind == SketchItemKind.Constraint))
        {
            return null;
        }
        Func<SketchFeature, SketchDimension>? make = null;
        if (points.Count == 0 && curves.Count == 1 && CurveOf(curves[0]) is { } curve)
        {
            make = curve switch
            {
                LineCurve l => f => new DistanceDimension { Id = f.NewConstraintId(), A = $"{curves[0]}.start", B = $"{curves[0]}.end", Value = Number((l.End - l.Start).Length) },
                CircleCurve c => f => new DiameterDimension { Id = f.NewConstraintId(), Curve = curves[0], Value = Number(2 * c.Radius) },
                ArcCurve a => f => new RadiusDimension { Id = f.NewConstraintId(), Curve = curves[0], Value = Number(a.Radius) },
                _ => null,
            };
        }
        else if (points.Count == 2 && curves.Count == 0 && TryPoint(points[0], out var p0) && TryPoint(points[1], out var p1))
        {
            make = f => new DistanceDimension { Id = f.NewConstraintId(), A = points[0], B = points[1], Value = Number((p1 - p0).Length) };
        }
        else if (points.Count == 1 && curves.Count == 1 && IsLine(curves[0]) && TryPoint(points[0], out var p) && CurveOf(curves[0]) is LineCurve line)
        {
            make = f => new DistanceDimension { Id = f.NewConstraintId(), A = points[0], B = curves[0], Value = Number((ClosestOnLine(line.Start, line.End, p) - p).Length) };
        }
        else if (points.Count == 0 && curves.Count == 2 && Round(curves[0]) is var (center0, r0) && Round(curves[1]) is var (center1, r1))
        {
            // Concentric: the gap between them (a wall's thickness), otherwise the distance between the centres.
            make = (center1 - center0).Length < 1e-6
                ? f => new DistanceDimension { Id = f.NewConstraintId(), A = curves[0], B = curves[1], Value = Number(Math.Abs(r1 - r0)) }
                : f => new DistanceDimension { Id = f.NewConstraintId(), A = $"{curves[0]}.center", B = $"{curves[1]}.center", Value = Number((center1 - center0).Length) };
        }
        else if (points.Count == 0 && curves.Count == 2 && CurveOf(curves[0]) is LineCurve k1 && CurveOf(curves[1]) is LineCurve k2 && Parallel(k1, k2))
        {
            // Parallel lines: the distance between them, from an end point of one (not of an axis) to the other.
            var (from, to, target) = curves[0] is "x-axis" or "y-axis" ? (curves[1], curves[0], k1) : (curves[0], curves[1], k2);
            var start = (from == curves[0] ? k1 : k2).Start;
            make = f => new DistanceDimension { Id = f.NewConstraintId(), A = $"{from}.start", B = to, Value = Number((ClosestOnLine(target.Start, target.End, start) - start).Length) };
        }
        else if (points.Count == 0 && curves.Count == 2 && CurveOf(curves[0]) is LineCurve l1 && CurveOf(curves[1]) is LineCurve l2)
        {
            var angle = Math.Abs(Math.IEEERemainder(Math.Atan2(l2.End.Y - l2.Start.Y, l2.End.X - l2.Start.X) - Math.Atan2(l1.End.Y - l1.Start.Y, l1.End.X - l1.Start.X), 2 * Math.PI));
            make = f => new AngleDimension { Id = f.NewConstraintId(), A = curves[0], B = curves[1], Value = $"{Plain(angle * 180 / Math.PI)} deg" };
        }
        return make;
    }

    /// <summary>
    /// Of three lines, the two to mirror and the one to mirror them about: the axis the other two mirror each other
    /// best about now. Either can be the x or y axis, the mirrored ones can't.
    /// </summary>
    private (string A, string B, string About)? SymmetricLines(List<string> lines)
    {
        static Vec2 Mirror(Vec2 p, LineCurve axis) => Reflect(p, axis.Start, axis.End);
        static double Off(Vec2 p, LineCurve line) => (ClosestOnLine(line.Start, line.End, p) - p).Length;

        (string, string, string)? best = null;
        var least = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var (about, a, b) = (lines[i], lines[(i + 1) % 3], lines[(i + 2) % 3]);
            if (a is "x-axis" or "y-axis" || b is "x-axis" or "y-axis"
                || CurveOf(about) is not LineCurve axis || (axis.End - axis.Start).Length < 1e-12
                || CurveOf(a) is not LineCurve la || CurveOf(b) is not LineCurve lb)
            {
                continue;
            }
            var off = Off(Mirror(la.Start, axis), lb) + Off(Mirror(la.End, axis), lb);
            if (off < least)
            {
                (best, least) = ((a, b, about), off);
            }
        }
        return best;
    }

    private static bool Parallel(LineCurve a, LineCurve b)
    {
        var (u, v) = (a.End - a.Start, b.End - b.Start);
        return u.Length > 1e-12 && v.Length > 1e-12 && Math.Abs(u.X * v.Y - u.Y * v.X) / (u.Length * v.Length) < 1e-6;
    }

    /// <summary>The centre and radius of a circle or arc, or null for anything else.</summary>
    private (Vec2 Center, double Radius)? Round(string curve) => CurveOf(curve) switch
    {
        CircleCurve c => (c.Center, c.Radius),
        ArcCurve a => (a.Center, a.Radius),
        _ => null,
    };

    /// <summary>The dimension the Dimension tool would place, its label following the cursor.</summary>
    public Annotation? DimensionPreview
    {
        get
        {
            if (_tool != SketchTool.Dimension || DimensionFor() is not { } make)
            {
                return null;
            }
            var dimension = make(new SketchFeature { NextConstraintNumber = 0 });
            var at = LabelBase(dimension) is { } b ? _pointer - b : (Vec2?)null;
            return Dimension(dimension, new SketchItem(SketchItemKind.Constraint, "preview"), _pixel, TryParameters(), at);
        }
    }

    private void DimensionClick(Vec2 p)
    {
        if (ClickedItem() is { } item)
        {
            if (!_selection.Remove(item))
            {
                _selection.Add(item);
            }
            if (DimensionFor() is null && _selection.Count >= 2)
            {
                // That combination can't be dimensioned: start over from this item.
                _selection.Clear();
                _selection.Add(item);
            }
            Message = Hint;
            Changed?.Invoke();
            return;
        }
        PlaceDimension(p);
    }

    /// <summary>Dimension tool: creates the pending dimension with its label at <paramref name="p"/> (or automatic when null).</summary>
    public string? PlaceDimension(Vec2? p)
    {
        if (DimensionFor() is not { } make)
        {
            Message = Hint;
            Changed?.Invoke();
            return null;
        }
        var probe = make(new SketchFeature { NextConstraintNumber = 0 });
        var label = p is { } at && LabelBase(probe) is { } b ? new LabelPosition(at.X - b.X, at.Y - b.Y) : null;
        var id = CreateDimension(f => make(f) with { Label = label });
        if (id is not null)
        {
            _selection.Clear();
            Message = Hint;
            EditDimensionRequested?.Invoke(id);
        }
        return id;
    }

    /// <summary>Moves a dimension's label (presentation only: nothing is re-solved or rebuilt).</summary>
    public void MoveLabel(string constraintId, Vec2 offset)
    {
        _commit("Move dimension label", () =>
        {
            var f = Feature;
            var i = f.Constraints.FindIndex(c => c.Id == constraintId);
            if (i >= 0 && f.Constraints[i] is SketchDimension d)
            {
                f.Constraints[i] = d with { Label = new LabelPosition(Math.Round(offset.X, 3), Math.Round(offset.Y, 3)) };
            }
        });
        Refresh();
    }

    /// <summary>Changes a dimension's value (a number or an expression over parameters).</summary>
    public bool SetDimension(string constraintId, string expression)
    {
        var text = expression.Trim();
        if (Feature.Constraints.FirstOrDefault(c => c.Id == constraintId) is not SketchDimension dimension)
        {
            Message = $"{constraintId} isn't a dimension.";
            Changed?.Invoke();
            return false;
        }
        try
        {
            _parameters().Evaluate(new Expr(text), dimension is AngleDimension ? ValueKind.Angle : ValueKind.Length);
        }
        catch (ExpressionException e)
        {
            Message = $"'{text}': {e.Message}";
            Changed?.Invoke();
            return false;
        }
        return Change("Edit dimension", (_, _, constraints) =>
        {
            var i = constraints.FindIndex(c => c.Id == constraintId);
            constraints[i] = dimension with { Value = text };
        }, changed: new HashSet<string>(StringComparer.Ordinal) { constraintId });
    }

    /// <summary>Deletes the selected entities (with their constraints) and constraints.</summary>
    public bool DeleteSelection()
    {
        var entityIds = _selection
            .Where(s => s.Kind != SketchItemKind.Constraint)
            .Select(s => s.Kind == SketchItemKind.Point && s.Ref.Contains('.') ? null : s.Ref)
            .Where(r => r is not null && Solution.Curves.ContainsKey(r))
            .Select(r => r!)
            .ToHashSet(StringComparer.Ordinal);
        var constraintIds = _selection.Where(s => s.Kind == SketchItemKind.Constraint).Select(s => s.Ref).ToHashSet(StringComparer.Ordinal);
        if (entityIds.Count == 0 && constraintIds.Count == 0)
        {
            Message = "Nothing to delete (end points go with their curve).";
            Changed?.Invoke();
            return false;
        }
        var ok = Change("Delete", (_, entities, constraints) =>
        {
            entities.RemoveAll(e => entityIds.Contains(e.Id));
            constraints.RemoveAll(c => constraintIds.Contains(c.Id) || References(c).Any(r => entityIds.Contains(EntityOf(r))));
        });
        if (ok)
        {
            _selection.Clear();
            Changed?.Invoke();
        }
        return ok;
    }

    /// <summary>Toggles construction on the selected curves.</summary>
    public bool ToggleConstruction()
    {
        var ids = Selected(SketchItemKind.Curve).Select(s => s.Ref).Where(Solution.Curves.ContainsKey).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            Message = "Construction: select curves.";
            Changed?.Invoke();
            return false;
        }
        // Moves nothing, so it also works in a sketch that can't be solved at the moment.
        _commit("Construction", () =>
        {
            var f = Feature;
            f.Entities = [.. f.Entities.Select(e => ids.Contains(e.Id) ? e with { Construction = !e.Construction } : e)];
        });
        Message = null;
        Refresh();
        return true;
    }

    private static string EntityOf(string reference) => reference.IndexOf('.') is var dot and >= 0 ? reference[..dot] : reference;

    /// <summary>Every point/curve reference a constraint uses.</summary>
    public static IEnumerable<string> References(SketchConstraint constraint) => constraint switch
    {
        CoincidentConstraint c => [c.A, c.B],
        ConcentricConstraint c => [c.A, c.B],
        PointOnConstraint c => [c.Point, c.Curve],
        HorizontalConstraint c => c.B is null ? [c.A] : [c.A, c.B],
        VerticalConstraint c => c.B is null ? [c.A] : [c.A, c.B],
        ParallelConstraint c => [c.A, c.B],
        PerpendicularConstraint c => [c.A, c.B],
        TangentConstraint c => [c.A, c.B],
        EqualConstraint c => [c.A, c.B],
        MidpointConstraint c => [c.Point, c.Line],
        SymmetricConstraint c => [c.A, c.B, c.About],
        FixConstraint c => [c.Target],
        DistanceDimension c => [c.A, c.B],
        HorizontalDistanceDimension c => [c.A, c.B],
        VerticalDistanceDimension c => [c.A, c.B],
        RadiusDimension c => [c.Curve],
        DiameterDimension c => [c.Curve],
        AngleDimension c => [c.A, c.B],
        _ => [],
    };

    // ---------------------------------------------------------------- committing

    // New dimensions take the current size, rounded the way it would be typed.
    private static Expr Number(double value) => new($"{Plain(value)} mm");

    private static string Plain(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Builds a change on copies of the entity and constraint lists, solves the result and
    /// commits it as one transaction unless it over-constrains the sketch.
    /// </summary>
    /// <param name="parameter">A document parameter the change introduces (name, expression).</param>
    /// <param name="changed">Dimensions whose value the change edits: the solve moves as little as it can (see <see cref="SolveSettled"/>).</param>
    private bool Change(
        string name,
        Action<SketchFeature, List<SketchEntity>, List<SketchConstraint>> build,
        (string Name, string Expression)? parameter = null,
        IReadOnlySet<string>? changed = null)
    {
        var feature = Feature;
        var entities = feature.Entities.ToList();
        var constraints = feature.Constraints.ToList();
        build(feature, entities, constraints);
        SketchSolution solution;
        ParameterValues values;
        try
        {
            values = parameter is { } added
                ? ParameterEvaluator.Evaluate([.. _document.Parameters, new Parameter { Name = added.Name, Expression = added.Expression }])
                : _parameters();
            // Start the entities the change left alone from the geometry as shown: stored
            // positions can lag behind it (a parameter edited outside the sketch, or a file
            // saved by an older version).
            var untouched = feature.Entities.ToHashSet();
            var start = entities
                .Select(e => untouched.Contains(e) && !IsParametric(e) && Solution.Curves.TryGetValue(e.Id, out var c) ? SketchEntity.FromCurve(e, c) : e)
                .ToList();
            solution = SolveSettled(start, constraints, values, changed);
        }
        catch (Exception e) when (e is ModelException or ExpressionException)
        {
            Message = e.Message;
            Changed?.Invoke();
            return false;
        }
        if (solution.Conflicting.Count > 0)
        {
            Message = $"{name}: that would over-constrain the sketch (conflicts: {SketchConstraint.Describe(constraints, solution.Conflicting)}).";
            Changed?.Invoke();
            return false;
        }
        if (solution.Status != Sketch.SolveStatus.Success)
        {
            Message = $"{name}: the sketch can't be solved that way.";
            Changed?.Invoke();
            return false;
        }
        // The solver happily satisfies e.g. horizontal + vertical by shrinking a line to
        // nothing; treat collapsing existing geometry as over-constraining.
        if (Collapsed(Solution, solution) is { } collapsed)
        {
            Message = $"{name}: that would collapse {collapsed} to nothing.";
            Changed?.Invoke();
            return false;
        }
        var before = Solution;
        _commit(name, () =>
        {
            if (parameter is { } added)
            {
                _document.SetParameter(added.Name, added.Expression);
            }
            var f = Feature;
            f.Entities = entities;
            f.Constraints = constraints;
            StoreMoved(f, before, solution, values);
        });
        // Redundant constraints are shown by the sketch's status and colour, not as a one-off note.
        Message = null;
        Refresh();
        return true;
    }

    private static string? Collapsed(SketchSolution before, SketchSolution after)
    {
        static double Size(SketchCurve c) => c switch
        {
            LineCurve l => (l.End - l.Start).Length,
            CircleCurve k => k.Radius,
            // An arc whose ends meet (no sweep, or a full turn) has no edge.
            ArcCurve a => a.Radius * Math.Min(1, Math.Abs(Math.IEEERemainder(a.EndAngle - a.StartAngle, 2 * Math.PI))),
            _ => double.PositiveInfinity,
        };
        foreach (var (id, curve) in after.Curves)
        {
            var was = before.Curves.TryGetValue(id, out var old) ? Size(old) : double.PositiveInfinity;
            if (Size(curve) < 1e-6 && was > 1e-6)
            {
                return id;
            }
        }
        return null;
    }

    private void CommitSolution(string name, SketchSolution solution)
    {
        var values = _parameters();
        var before = Feature.Solve(values);
        _commit(name, () => StoreMoved(Feature, before, solution, values));
        Refresh();
    }

    /// <summary>
    /// Stores solved positions for entities the solver moved, and for plain-number entities
    /// whose stored position lags behind the solution, so the sketch stays where the user
    /// sees it. Untouched parametric entities keep their expressions.
    /// </summary>
    private static void StoreMoved(SketchFeature feature, SketchSolution before, SketchSolution after, ParameterValues values)
    {
        var moved = feature.Entities
            .Where(e => after.Curves.TryGetValue(e.Id, out var solved)
                && (!before.Curves.TryGetValue(e.Id, out var old) || !Same(old, solved) || (!IsParametric(e) && !Same(e.Evaluate(values), solved))))
            .Select(e => e.Id)
            .ToHashSet(StringComparer.Ordinal);
        feature.ApplySolution(after, moved);
    }

    private static bool IsParametric(SketchEntity entity) => entity switch
    {
        SketchPoint p => p.Position.Dependencies.Any(),
        SketchLine l => l.Start.Dependencies.Concat(l.End.Dependencies).Any(),
        SketchCircle c => c.Center.Dependencies.Concat(c.Radius.Dependencies).Any(),
        SketchArc a => a.Center.Dependencies.Concat(a.Radius.Dependencies).Concat(a.StartAngle.Dependencies).Concat(a.EndAngle.Dependencies).Any(),
        _ => true,
    };

    /// <summary>
    /// Solves after dimension values changed (<paramref name="changed"/>, by constraint id),
    /// moving as little as the constraints allow. First only the newest entity each changed
    /// dimension measures may move, then also what is joined to it: an offset copy follows
    /// its distance and the original stays put. Failing that, every point is pulled towards where it is, and last comes a
    /// plain solve. Without <paramref name="changed"/> it is a plain solve.
    /// </summary>
    private static SketchSolution SolveSettled(
        IReadOnlyList<SketchEntity> entities,
        IReadOnlyList<SketchConstraint> constraints,
        ParameterValues values,
        IReadOnlySet<string>? changed)
    {
        if (changed is null || changed.Count == 0)
        {
            return SketchSolver.Solve(entities, constraints, values);
        }
        var order = entities.Select((e, i) => (e.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var free = constraints
            .Where(c => changed.Contains(c.Id))
            .Select(c => References(c).Select(EntityOf).Where(order.ContainsKey).MaxBy(id => order[id]))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var attempts = new List<SolveSettle>();
        if (free.Count > 0)
        {
            attempts.Add(new SolveSettle(Hold: order.Keys.Where(id => !free.Contains(id)).ToHashSet(StringComparer.Ordinal)));
            // Arcs joined smoothly to the measured entity take their size from it, so the whole outline has to follow.
            var outline = free.ToHashSet(StringComparer.Ordinal);
            var links = constraints.Where(c => c is TangentConstraint || (c is CoincidentConstraint k && !k.A.EndsWith(".center", StringComparison.Ordinal) && !k.B.EndsWith(".center", StringComparison.Ordinal)))
                .Select(c => References(c).Select(EntityOf).Where(order.ContainsKey).ToList())
                .ToList();
            while (links.FirstOrDefault(l => l.Any(outline.Contains) && !l.All(outline.Contains)) is { } link)
            {
                outline.UnionWith(link);
            }
            // Only if it is measured from something else; otherwise there is nothing to hold.
            if (constraints.Where(c => changed.Contains(c.Id)).All(c => !References(c).Select(EntityOf).All(outline.Contains)))
            {
                attempts.Add(new SolveSettle(Hold: order.Keys.Where(id => !outline.Contains(id)).ToHashSet(StringComparer.Ordinal), Stay: true));
            }
        }
        attempts.Add(new SolveSettle(Stay: true));
        foreach (var settle in attempts)
        {
            // Constraints among held entities are met already, and only look like conflicts when nothing in them can move.
            var acting = settle.Hold is { } hold
                ? constraints.Where(c => c is CoincidentConstraint or ConcentricConstraint || References(c).Any(r => order.ContainsKey(EntityOf(r)) && !hold.Contains(EntityOf(r)))).ToList()
                : constraints;
            var settled = SketchSolver.Solve(entities, acting, values, settle: settle);
            if (settled.Status != Sketch.SolveStatus.Success)
            {
                continue;
            }
            // Solve again from there for the real diagnostics (freedom, conflicts); it starts solved, so nothing moves.
            var at = entities.Select(e => settled.Curves.TryGetValue(e.Id, out var c) ? SketchEntity.FromCurve(e, c) : e).ToList();
            var solution = SketchSolver.Solve(at, constraints, values);
            // The solver skips a constraint between held points even if it isn't met; then the second solve moves them.
            if (solution.Succeeded && settle.Hold?.Any(id => Moved(settled.Curves[id], solution.Curves[id])) != true)
            {
                return solution;
            }
        }
        return SketchSolver.Solve(entities, constraints, values);

        static bool Moved(SketchCurve a, SketchCurve b)
        {
            static double Radius(SketchCurve c) => c is CircleCurve k ? k.Radius : 0;
            return Points(a).Zip(Points(b)).Any(z => (z.First.Position - z.Second.Position).Length > 1e-6) || Math.Abs(Radius(a) - Radius(b)) > 1e-6;
        }
    }

    private static bool Same(SketchCurve a, SketchCurve b)
    {
        var pa = Points(a).ToList();
        var pb = Points(b).ToList();
        var radius = (a, b) switch
        {
            (CircleCurve x, CircleCurve y) => Math.Abs(x.Radius - y.Radius),
            (ArcCurve x, ArcCurve y) => Math.Abs(x.Radius - y.Radius),
            _ => 0,
        };
        return pa.Count == pb.Count && pa.Zip(pb).All(z => (z.First.Position - z.Second.Position).Length < 1e-9) && radius < 1e-9;
    }

    // ---------------------------------------------------------------- annotations

    /// <summary>Constraint glyphs and dimensions to draw, laid out for the given pixel size.</summary>
    public IReadOnlyList<Annotation> Annotations(double pixel)
    {
        var result = new List<Annotation>();
        var glyphCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var values = TryParameters();
        foreach (var constraint in Feature.Constraints)
        {
            var item = new SketchItem(SketchItemKind.Constraint, constraint.Id);
            if (constraint is SketchDimension dimension)
            {
                if (Dimension(dimension, item, pixel, values) is { } a)
                {
                    result.Add(a);
                }
                continue;
            }
            var (glyph, hosts) = Glyph(constraint);
            if (constraint is CoincidentConstraint coincident && (Solution.Redundant.Contains(constraint.Id) || Solution.Conflicting.Contains(constraint.Id)))
            {
                // Coincidences have no glyph (the points meet); a flagged one needs one to be found and deleted.
                (glyph, hosts) = ("C", [coincident.A]);
            }
            foreach (var host in hosts)
            {
                if (GlyphSpot(host, pixel, glyphCount) is { } spot)
                {
                    result.Add(new Annotation(item, spot, glyph, false));
                }
            }
        }
        return result;
    }

    private ParameterValues? TryParameters()
    {
        try
        {
            return _parameters();
        }
        catch (Exception e) when (e is ModelException or ExpressionException)
        {
            return null;
        }
    }

    private static (string Glyph, string[] Hosts) Glyph(SketchConstraint constraint) => constraint switch
    {
        HorizontalConstraint { B: null } c => ("H", [c.A]),
        HorizontalConstraint c => ("H", [c.A, c.B!]),
        VerticalConstraint { B: null } c => ("V", [c.A]),
        VerticalConstraint c => ("V", [c.A, c.B!]),
        ParallelConstraint c => ("∥", [c.A, c.B]),
        PerpendicularConstraint c => ("⊥", [c.A, c.B]),
        TangentConstraint c => ("T", [c.A, c.B]),
        EqualConstraint c => ("=", [c.A, c.B]),
        ConcentricConstraint c => ("◎", [c.A]),
        MidpointConstraint c => ("M", [c.Point]),
        PointOnConstraint c => ("∘", [c.Point]),
        SymmetricConstraint c => ("S", [c.A, c.B]),
        FixConstraint c => ("Fix", [c.Target]),
        _ => ("", []),
    };

    /// <summary>Centre of the sketch's points; labels go on the side facing away from it.</summary>
    private Vec2 Centroid()
    {
        var points = AllPoints().Skip(1).Select(p => p.Position).ToList();
        return points.Count == 0 ? Vec2.Zero : points.Aggregate((a, b) => a + b) * (1.0 / points.Count);
    }

    private Vec2 Away(Vec2 at, Vec2 normal) => Dot(at - Centroid(), normal) < 0 ? normal * -1 : normal;

    private Vec2? GlyphSpot(string host, double pixel, Dictionary<string, int> count)
    {
        if (host is "origin" or "x-axis" or "y-axis")
        {
            return null;
        }
        var n = count.GetValueOrDefault(host);
        count[host] = n + 1;
        if (host.Contains('.') || Solution.Curves.GetValueOrDefault(host) is PointCurve)
        {
            return TryPoint(host, out var p) ? p + new Vec2(12 + 14 * n, 12) * pixel : null;
        }
        if (!Solution.Curves.TryGetValue(host, out var curve))
        {
            return null;
        }
        var (position, outward, along) = LabelSpot(curve);
        if (curve is LineCurve)
        {
            outward = Away(position, outward);
        }
        return position + outward * (14 * pixel) + along * (14 * pixel * n);
    }

    /// <summary>The label's offset from its base point as drawn now (stored, being dragged, or automatic).</summary>
    private Vec2? LabelOffset(SketchDimension dimension)
    {
        if (_labelOverride.TryGetValue(dimension.Id, out var dragged))
        {
            return dragged;
        }
        return LabelBase(dimension) is { } b && Annotations(_pixel).FirstOrDefault(a => a.Item.Ref == dimension.Id) is { } a ? a.Anchor - b : null;
    }

    /// <summary>The point a dimension's label offset is measured from: the measured span's middle, a centre, or the lines' vertex.</summary>
    private Vec2? LabelBase(SketchDimension dimension)
    {
        switch (dimension)
        {
            case DistanceDimension d when TryPoint(d.A, out var a) && TryPoint(d.B, out var b):
                return (a + b) * 0.5;
            case DistanceDimension d when TryPoint(d.A, out var a) && CurveOf(d.B) is LineCurve line:
                return (a + ClosestOnLine(line.Start, line.End, a)) * 0.5;
            case DistanceDimension d when Round(d.A) is var (center, _) && Round(d.B) is not null:
                return center;
            case HorizontalDistanceDimension or VerticalDistanceDimension when Pair(dimension) is var (a, b):
                return (a + b) * 0.5;
            case RadiusDimension r when CurveOf(r.Curve) is { } c && Center(c) is { } center:
                return center;
            case DiameterDimension r when CurveOf(r.Curve) is { } c && Center(c) is { } center:
                return center;
            case AngleDimension a when CurveOf(a.A) is LineCurve l1 && CurveOf(a.B) is LineCurve l2:
                return Intersection(l1, l2) ?? ((l1.Start + l1.End) * 0.5 + (l2.Start + l2.End) * 0.5) * 0.5;
            default:
                return null;
        }
    }

    /// <summary>
    /// Where a distance between concentric circles/arcs is shown: the shared centre, the radii, and the direction from
    /// the centre it is measured along (towards the label, which can go anywhere around them).
    /// </summary>
    private (Vec2 Center, double R1, double R2, Vec2 Direction)? Gap(DistanceDimension dimension, Vec2? label)
    {
        if (Round(dimension.A) is not var (center, r1) || Round(dimension.B) is not var (_, r2))
        {
            return null;
        }
        var direction = label is { } l && l.Length > 1e-9 ? Normalized(l) : LabelSpot(CurveOf(dimension.A)!).Outward;
        return (center, r1, r2, direction);
    }

    private (Vec2, Vec2)? Pair(SketchDimension dimension) => dimension switch
    {
        HorizontalDistanceDimension d when TryPoint(d.A, out var a) && TryPoint(d.B, out var b) => (a, b),
        VerticalDistanceDimension d when TryPoint(d.A, out var a) && TryPoint(d.B, out var b) => (a, b),
        _ => null,
    };

    private static Vec2? Intersection(LineCurve l1, LineCurve l2)
    {
        var (d1, d2) = (l1.End - l1.Start, l2.End - l2.Start);
        var cross = d1.X * d2.Y - d1.Y * d2.X;
        if (Math.Abs(cross) < 1e-12 * Math.Max(1, d1.Length * d2.Length))
        {
            return null;
        }
        var t = ((l2.Start.X - l1.Start.X) * d2.Y - (l2.Start.Y - l1.Start.Y) * d2.X) / cross;
        return l1.Start + d1 * t;
    }

    private Annotation? Dimension(SketchDimension dimension, SketchItem item, double pixel, ParameterValues? values, Vec2? labelAt = null)
    {
        var offset = 20 * pixel;
        var label = labelAt
            ?? (_labelOverride.TryGetValue(dimension.Id, out var dragged) ? dragged : (Vec2?)null)
            ?? (dimension.Label is { } stored ? new Vec2(stored.X, stored.Y) : null);

        string Label(ValueKind kind, string prefix = "")
        {
            var text = dimension.Value.Text.Trim();
            var unit = kind == ValueKind.Angle ? "°" : " mm";
            string number;
            try
            {
                var v = values?.Evaluate(dimension.Value, kind);
                number = v is { } x ? (kind == ValueKind.Angle ? x * 180 / Math.PI : x).ToString("0.##", CultureInfo.InvariantCulture) : "?";
            }
            catch (ExpressionException)
            {
                number = "?";
            }
            var bare = text.Replace("mm", "").Replace("deg", "").Replace("°", "").Trim();
            var plain = double.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            return plain ? $"{prefix}{number}{unit}" : $"{prefix}{text} = {number}{unit}";
        }

        // A linear dimension between a and b, measured along `along`: the dimension line runs
        // level with the label, with extension lines from the measured points.
        Annotation Linear(Vec2 a, Vec2 b, Vec2 along, Vec2 automatic)
        {
            var n = Perpendicular(along);
            var middle = (a + b) * 0.5;
            var anchor = middle + (label ?? automatic);
            var (from, to) = (a + n * Dot(anchor - a, n), b + n * Dot(anchor - b, n));
            var extensions = new List<(Vec2, Vec2)>();
            foreach (var (point, foot) in new[] { (a, from), (b, to) })
            {
                var gap = foot - point;
                if (gap.Length > 2 * pixel)
                {
                    extensions.Add((point + Normalized(gap) * (2 * pixel), foot + Normalized(gap) * (4 * pixel)));
                }
            }
            // A label moved past the ends gets the dimension line extended to it.
            var t = Dot(anchor - (from + to) * 0.5, Normalized(to - from) is var u && (to - from).Length > 1e-12 ? u : along);
            var half = (to - from).Length / 2;
            if (Math.Abs(t) > half)
            {
                var end = t > 0 ? ((to - from).Length > 1e-12 ? to : from) : from;
                extensions.Add((end, (from + to) * 0.5 + (Normalized(to - from) is var w && (to - from).Length > 1e-12 ? w : along) * t));
            }
            return new Annotation(item, anchor, Label(ValueKind.Length), true, from, to) { Extensions = extensions };
        }

        switch (dimension)
        {
            case DistanceDimension d when TryPoint(d.A, out var a) && TryPoint(d.B, out var b):
                {
                    var along = (b - a).Length > 1e-12 ? Normalized(b - a) : new Vec2(1, 0);
                    var n = Away((a + b) * 0.5, Perpendicular(along));
                    return Linear(a, b, along, n * offset);
                }
            case DistanceDimension d when TryPoint(d.A, out var a) && CurveOf(d.B) is LineCurve line:
                {
                    var foot = ClosestOnLine(line.Start, line.End, a);
                    var along = (foot - a).Length > 1e-12 ? Normalized(foot - a) : Perpendicular(Normalized(line.End - line.Start));
                    return Linear(a, foot, along, Perpendicular(along) * offset);
                }
            case DistanceDimension d when Gap(d, label) is var (center, r1, r2, direction):
                {
                    // Measured radially, towards the label: the label is placed relative to the centre, so dragging it
                    // moves the measurement around the circles as well as in and out.
                    var (a, b) = (center + direction * r1, center + direction * r2);
                    var anchor = center + (label ?? direction * (Math.Max(r1, r2) + offset));
                    var along = Dot(anchor - center, direction);
                    var extensions = new List<(Vec2, Vec2)>();
                    var (inner, outer) = r1 < r2 ? (r1, r2) : (r2, r1);
                    if (along > outer)
                    {
                        extensions.Add((center + direction * outer, anchor));
                    }
                    else if (along < inner)
                    {
                        extensions.Add((anchor, center + direction * inner));
                    }
                    return new Annotation(item, anchor, Label(ValueKind.Length), true, a, b) { Extensions = extensions };
                }
            case HorizontalDistanceDimension when Pair(dimension) is var (a, b):
                return Linear(a, b, new Vec2(1, 0), new Vec2(0, Math.Max(a.Y, b.Y) - (a.Y + b.Y) / 2 + offset));
            case VerticalDistanceDimension when Pair(dimension) is var (a, b):
                return Linear(a, b, new Vec2(0, 1), new Vec2(Math.Max(a.X, b.X) - (a.X + b.X) / 2 + offset, 0));
            case RadiusDimension or DiameterDimension:
                {
                    var curveRef = dimension is RadiusDimension r ? r.Curve : ((DiameterDimension)dimension).Curve;
                    if (CurveOf(curveRef) is not { } c || Center(c) is not { } center)
                    {
                        return null;
                    }
                    var radius = c is CircleCurve k ? k.Radius : ((ArcCurve)c).Radius;
                    Vec2 direction;
                    if (label is { } l && l.Length > 1e-9)
                    {
                        direction = Normalized(l);
                    }
                    else
                    {
                        // Concentric circles get their labels fanned out instead of on one line.
                        var (_, outward, _) = LabelSpot(c);
                        var earlier = Feature.Constraints.TakeWhile(x => x.Id != dimension.Id)
                            .Count(x => x is RadiusDimension or DiameterDimension && CurveOf(x is RadiusDimension rr ? rr.Curve : ((DiameterDimension)x).Curve) is { } other
                                        && Center(other) is { } oc && (oc - center).Length < 1e-6);
                        direction = c is CircleCurve ? Polar(Math.PI / 4 + earlier * Math.PI / 6) : outward;
                    }
                    var anchor = center + (label ?? direction * (radius + offset));
                    var rim = center + direction * radius;
                    var from = dimension is RadiusDimension ? center : center - direction * radius;
                    var extensions = (anchor - center).Length > radius ? new List<(Vec2, Vec2)> { (rim, anchor) } : [];
                    return new Annotation(item, anchor, Label(ValueKind.Length, dimension is RadiusDimension ? "R" : "⌀"), true, from, rim) { Extensions = extensions };
                }
            case AngleDimension a when CurveOf(a.A) is LineCurve l1 && CurveOf(a.B) is LineCurve l2:
                {
                    var vertex = Intersection(l1, l2);
                    if (vertex is not { } v)
                    {
                        var mid = ((l1.Start + l1.End) * 0.5 + (l2.Start + l2.End) * 0.5) * 0.5;
                        return new Annotation(item, mid + (label ?? Vec2.Zero), Label(ValueKind.Angle), true);
                    }
                    // Directions from the vertex towards each line's far end.
                    Vec2 Far(LineCurve l) => (l.Start - v).Length > (l.End - v).Length ? Normalized(l.Start - v) : Normalized(l.End - v);
                    var (d1, d2) = (Far(l1), Far(l2));
                    var reach = Math.Min(Math.Max((l1.End - l1.Start).Length, 1e-9), Math.Max((l2.End - l2.Start).Length, 1e-9)) * 0.6;
                    var automatic = Normalized(d1 + d2 is var sum && sum.Length > 1e-9 ? sum : Perpendicular(d1)) * Math.Max(reach, 40 * pixel);
                    var at = v + (label ?? automatic);
                    var r = Math.Max((at - v).Length, 1e-9);
                    var phi = AngleOf(v, at);
                    (double Start, double Sweep)? arc = null;
                    foreach (var s1 in new[] { d1, d1 * -1 })
                    {
                        foreach (var s2 in new[] { d2, d2 * -1 })
                        {
                            var (a1, a2) = (Math.Atan2(s1.Y, s1.X), Math.Atan2(s2.Y, s2.X));
                            var sweep = Normalize(a2 - a1);
                            if (sweep > Math.PI)
                            {
                                (a1, sweep) = (a2, 2 * Math.PI - sweep);
                            }
                            if (arc is null && Normalize(phi - a1) <= sweep + 1e-9)
                            {
                                arc = (a1, sweep);
                            }
                        }
                    }
                    return new Annotation(item, at, Label(ValueKind.Angle), true)
                    {
                        Arc = arc is { } k2 ? (v, r, k2.Start, k2.Sweep) : null,
                    };
                }
            default:
                return null;
        }
    }

    private static Vec2? Center(SketchCurve curve) => curve switch
    {
        CircleCurve c => c.Center,
        ArcCurve a => a.Center,
        _ => null,
    };
}
