using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Sketch;

namespace CheeseCAD.Model.Sketching;

/// <summary>Outcome of solving a sketch.</summary>
/// <param name="Curves">Solved geometry by entity id.</param>
/// <param name="Status">Solver status; anything but <see cref="SolveStatus.Success"/> means the constraints aren't met.</param>
/// <param name="DegreesOfFreedom">Remaining freedom; 0 means fully constrained. Null when the sketch has no constraints.</param>
/// <param name="Conflicting">Ids of constraints that contradict each other.</param>
/// <param name="Redundant">Ids of constraints implied by others.</param>
public sealed record SketchSolution(
    IReadOnlyDictionary<string, SketchCurve> Curves,
    SolveStatus Status,
    int? DegreesOfFreedom,
    IReadOnlyList<string> Conflicting,
    IReadOnlyList<string> Redundant)
{
    /// <summary>Point references (<c>e3.start</c>, <c>e7</c>) the constraints don't pin down.</summary>
    public IReadOnlySet<string> FreePoints { get; init; } = new HashSet<string>();

    /// <summary>Entities with any remaining freedom (a point, radius or angle).</summary>
    public IReadOnlySet<string> FreeEntities { get; init; } = new HashSet<string>();

    /// <summary>True when the entity (or point reference) can't move any more.</summary>
    public bool IsFixed(string reference) =>
        DegreesOfFreedom is not null && !FreePoints.Contains(reference) && !FreeEntities.Contains(reference);

    public bool Succeeded => Status == SolveStatus.Success && Conflicting.Count == 0;

    public bool FullyConstrained => DegreesOfFreedom == 0;
}

/// <summary>
/// Asks the solver to keep geometry where it starts. Diagnostics (freedom, conflicts) of
/// such a solve are not meaningful: solve again from its result to get them.
/// </summary>
/// <param name="Hold">Entities whose points are fixed where they start.</param>
/// <param name="Stay">Pull every other point towards where it starts, so the solution is the nearest one.</param>
public sealed record SolveSettle(IReadOnlySet<string>? Hold = null, bool Stay = false);

/// <summary>
/// Turns sketch entities and constraints into a PlaneGCS system, solves it and reads the
/// geometry back. Points joined by coincident (or concentric) constraints become a
/// single solver point, which keeps the system small and well conditioned.
/// </summary>
public static class SketchSolver
{
    private const string Origin = "origin";
    private const string XAxis = "x-axis";
    private const string YAxis = "y-axis";

    /// <summary>
    /// Solves a sketch. <paramref name="moved"/> gives target positions for some points
    /// (by point reference): that's a drag, the solver moves the sketch on from where it
    /// is until those points are as close to their targets as the constraints allow. With
    /// <paramref name="pin"/> the moved points are held exactly where they were put
    /// (fails if constraints don't allow it). <paramref name="settle"/> asks the solver to
    /// move as little as it can instead (see <see cref="SolveSettle"/>).
    /// </summary>
    public static SketchSolution Solve(
        IReadOnlyList<SketchEntity> entities,
        IReadOnlyList<SketchConstraint> constraints,
        ParameterValues parameters,
        IReadOnlyDictionary<string, Vec2>? moved = null,
        bool pin = false,
        SolveSettle? settle = null)
    {
        var start = new Dictionary<string, SketchCurve>(StringComparer.Ordinal);
        var byId = new Dictionary<string, SketchEntity>(StringComparer.Ordinal);
        foreach (var entity in entities)
        {
            if (!byId.TryAdd(entity.Id, entity))
            {
                throw new ModelException($"Sketch entity id '{entity.Id}' is used twice.");
            }
            try
            {
                start[entity.Id] = entity.Evaluate(parameters);
            }
            catch (ExpressionException e)
            {
                throw new ModelException($"Sketch entity {entity.Id}: {e.Message}");
            }
        }
        if (constraints.Count == 0 && (moved is null || moved.Count == 0))
        {
            return new SketchSolution(start, SolveStatus.Success, null, [], []);
        }
        using var builder = new Builder(start, parameters, settle);
        return builder.Run(constraints, moved, pin);
    }

    private sealed class Builder : IDisposable
    {
        private readonly ConstraintSystem _system = new();
        private readonly Dictionary<string, SketchCurve> _start;
        private readonly ParameterValues _parameters;
        private readonly Dictionary<string, string> _parent = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Vec2> _position = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SolverPoint> _points = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SolverCurve> _curves = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SolverLine> _lines = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SolverCircle> _circles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SolverArc> _arcs = new(StringComparer.Ordinal);
        private readonly SolveSettle? _settle;
        /// <summary>Symmetric constraints of which a mirrored arc implies one half; the value says which half is still needed.</summary>
        private readonly Dictionary<string, bool> _partlyImplied = new(StringComparer.Ordinal);
        private string _current = "";

        public Builder(Dictionary<string, SketchCurve> start, ParameterValues parameters, SolveSettle? settle)
        {
            _start = start;
            _parameters = parameters;
            _settle = settle;
        }

        public void Dispose() => _system.Dispose();

        public SketchSolution Run(IReadOnlyList<SketchConstraint> constraints, IReadOnlyDictionary<string, Vec2>? moved, bool pin)
        {
            CollectPoints();
            foreach (var (point, target) in moved ?? new Dictionary<string, Vec2>())
            {
                _current = "drag";
                var key = Point(point);
                if (pin)
                {
                    _position[key] = target;
                }
            }
            foreach (var c in constraints)
            {
                _current = c.Id;
                switch (c)
                {
                    case CoincidentConstraint k:
                        Union(Point(k.A), Point(k.B));
                        break;
                    case ConcentricConstraint k:
                        Union(Point(Center(k.A)), Point(Center(k.B)));
                        break;
                }
            }
            FindMirroredArcs(constraints);
            FindLevelSymmetricLines(constraints);
            CreateGeometry(moved, pin);
            if (!pin)
            {
                // Unpinned drag: start from the geometry as it is and pull the points towards
                // their targets. Starting them at the targets instead lets the solver settle
                // on whichever solution is nearest that guess: a polygon could fold into a
                // triangle when the cursor went where the corner can't follow.
                foreach (var (point, target) in moved ?? new Dictionary<string, Vec2>())
                {
                    _system.Pull(P(point), _system.AddPoint(target.X, target.Y, isFixed: true));
                }
            }

            var tags = new Dictionary<int, string>();
            for (var i = 0; i < constraints.Count; i++)
            {
                var c = constraints[i];
                _current = c.Id;
                tags[i + 1] = c.Id;
                try
                {
                    Add(c, i + 1);
                }
                catch (SolverException e)
                {
                    throw new ModelException($"Constraint {c.Id}: {e.Message}");
                }
            }

            var result = _system.Solve();
            var conflicting = result.Conflicting.Select(t => tags.GetValueOrDefault(t, "?")).Distinct().ToList();
            var redundant = result.Redundant.Select(t => tags.GetValueOrDefault(t, "?")).Distinct().ToList();
            var (freePoints, freeEntities) = Freedom(result.FreeParams);
            var curves = ReadBack();
            // The solver can diverge to NaN and still report success. Those numbers must never reach the document.
            var status = curves.Values.All(IsFinite) ? result.Status : SolveStatus.Failed;
            if (status != result.Status)
            {
                curves = _start;
            }
            return new SketchSolution(curves, status, result.DegreesOfFreedom, conflicting, redundant)
            {
                FreePoints = freePoints,
                FreeEntities = freeEntities,
            };
        }

        private static bool IsFinite(SketchCurve curve) => curve switch
        {
            LineCurve l => double.IsFinite(l.Start.X + l.Start.Y + l.End.X + l.End.Y),
            CircleCurve c => double.IsFinite(c.Center.X + c.Center.Y + c.Radius),
            ArcCurve a => double.IsFinite(a.Center.X + a.Center.Y + a.Radius + a.StartAngle + a.EndAngle),
            PointCurve p => double.IsFinite(p.Position.X + p.Position.Y),
            _ => true,
        };

        // ------------------------------------------------------------ points and references

        private void CollectPoints()
        {
            _position[Origin] = Vec2.Zero;
            _parent[Origin] = Origin;
            foreach (var (id, curve) in _start)
            {
                foreach (var (role, p) in PointsOf(curve))
                {
                    var key = role.Length == 0 ? id : $"{id}.{role}";
                    _position[key] = p;
                    _parent[key] = key;
                }
            }
        }

        private static IEnumerable<(string Role, Vec2 Position)> PointsOf(SketchCurve curve) => curve switch
        {
            LineCurve l => [("start", l.Start), ("end", l.End)],
            CircleCurve c => [("center", c.Center)],
            ArcCurve a => [("center", a.Center), ("start", a.Start), ("end", a.End)],
            PointCurve p => [("", p.Position)],
            _ => [],
        };

        private string Point(string reference)
        {
            if (_parent.ContainsKey(reference))
            {
                return reference;
            }
            throw Error(_start.TryGetValue(reference, out var curve)
                ? $"'{reference}' is a curve; use one of its points ({string.Join(", ", PointsOf(curve).Select(p => $"{reference}.{p.Role}"))})."
                : $"Unknown point '{reference}'.");
        }

        private string Center(string curve) => _start.TryGetValue(curve, out var c) && c is CircleCurve or ArcCurve
            ? $"{curve}.center"
            : throw Error($"'{curve}' isn't a circle or arc.");

        private bool IsPoint(string reference) => _parent.ContainsKey(reference);

        private string Find(string key)
        {
            while (_parent[key] != key)
            {
                _parent[key] = _parent[_parent[key]];
                key = _parent[key];
            }
            return key;
        }

        private void Union(string a, string b)
        {
            var (ra, rb) = (Find(a), Find(b));
            if (ra == rb)
            {
                return;
            }
            // Keep the origin as representative so the merged point stays fixed at (0, 0).
            if (rb == Origin)
            {
                (ra, rb) = (rb, ra);
            }
            _parent[rb] = ra;
        }

        private SolverPoint P(string reference) => _points[Find(Point(reference))];

        private SolverCurve Curve(string reference) =>
            _curves.TryGetValue(reference, out var c) ? c : throw Error(
                _start.TryGetValue(reference, out var e) && e is PointCurve ? $"'{reference}' is a point, not a curve." : $"Unknown curve '{reference}'.");

        private SolverLine Line(string reference) =>
            _lines.TryGetValue(reference, out var l) ? l : throw Error($"'{reference}' isn't a line.");

        private ModelException Error(string message) => new($"Constraint {_current}: {message}");

        // ------------------------------------------------------------ geometry

        private void CreateGeometry(IReadOnlyDictionary<string, Vec2>? moved, bool pin)
        {
            foreach (var key in _parent.Keys.ToList())
            {
                var root = Find(key);
                if (!_points.ContainsKey(root))
                {
                    // A dragged point pulls its whole coincident group along.
                    var members = _parent.Keys.Where(k => Find(k) == root).ToList();
                    var draggedMember = members.FirstOrDefault(m => moved?.ContainsKey(m) == true);
                    var position = _position[draggedMember ?? root];
                    var held = _settle?.Hold is { } hold && members.Any(m => hold.Contains(m.Split('.')[0]));
                    var point = _points[root] = _system.AddPoint(position.X, position.Y, isFixed: root == Origin || held || (pin && draggedMember is not null));
                    if (_settle is { Stay: true } && !held && root != Origin)
                    {
                        _system.Pull(point, _system.AddPoint(position.X, position.Y, isFixed: true));
                    }
                }
            }
            var o = _points[Find(Origin)];
            var xEnd = _system.AddPoint(1, 0, isFixed: true);
            var yEnd = _system.AddPoint(0, 1, isFixed: true);
            AddLine(XAxis, _system.AddLine(o, xEnd));
            AddLine(YAxis, _system.AddLine(o, yEnd));

            foreach (var (id, curve) in _start)
            {
                switch (curve)
                {
                    case LineCurve:
                        AddLine(id, _system.AddLine(P($"{id}.start"), P($"{id}.end")));
                        break;
                    case CircleCurve c:
                        var circle = _system.AddCircle(P($"{id}.center"), c.Radius);
                        if (Held(id))
                        {
                            _system.SetFixed(circle.Radius, true);
                        }
                        _circles[id] = circle;
                        _curves[id] = circle;
                        break;
                    case ArcCurve a when Held(id):
                        // With its points held, an arc's own rules would be one too many: nothing is left to meet them.
                        var still = _system.AddCircle(P($"{id}.center"), a.Radius);
                        _system.SetFixed(still.Radius, true);
                        _circles[id] = still;
                        _curves[id] = still;
                        break;
                    case ArcCurve:
                        var arc = _system.AddArc(P($"{id}.center"), P($"{id}.start"), P($"{id}.end"));
                        _arcs[id] = arc;
                        _curves[id] = arc;
                        break;
                }
            }
        }

        private bool Held(string id) => _settle?.Hold?.Contains(id) == true;

        private void AddLine(string id, SolverLine line)
        {
            _lines[id] = line;
            _curves[id] = line;
        }

        // ------------------------------------------------------------ constraints

        private void Add(SketchConstraint constraint, int tag)
        {
            var s = _system;
            switch (constraint)
            {
                case CoincidentConstraint or ConcentricConstraint:
                    // Merged into shared solver points.
                    break;
                case PointOnConstraint c:
                    s.PointOnCurve(P(c.Point), Curve(c.Curve), tag);
                    break;
                case HorizontalConstraint { B: null } c:
                    s.Horizontal(Line(c.A), tag);
                    break;
                case HorizontalConstraint c:
                    s.Horizontal(P(c.A), P(c.B!), tag);
                    break;
                case VerticalConstraint { B: null } c:
                    s.Vertical(Line(c.A), tag);
                    break;
                case VerticalConstraint c:
                    s.Vertical(P(c.A), P(c.B!), tag);
                    break;
                case ParallelConstraint c:
                    s.Parallel(Line(c.A), Line(c.B), tag);
                    break;
                case PerpendicularConstraint c:
                    s.Perpendicular(Line(c.A), Line(c.B), tag);
                    break;
                case TangentConstraint c:
                    AddTangent(c, tag);
                    break;
                case EqualConstraint c:
                    var (a, b) = (Curve(c.A), Curve(c.B));
                    if ((a.Kind == CurveKind.Line) != (b.Kind == CurveKind.Line))
                    {
                        throw Error("equal needs two lines or two circles/arcs.");
                    }
                    s.Equal(a, b, tag);
                    break;
                case MidpointConstraint c:
                    s.Midpoint(P(c.Point), Line(c.Line), tag);
                    break;
                case SymmetricConstraint c when !IsPoint(c.A) && !IsPoint(c.B):
                    AddLineSymmetric(c, tag);
                    break;
                case SymmetricConstraint c when IsPoint(c.About):
                    s.Symmetric(P(c.A), P(c.B), P(c.About), tag);
                    break;
                case SymmetricConstraint c when _partlyImplied.TryGetValue(c.Id, out var across):
                    AddHalfSymmetric(P(c.A), P(c.B), Line(c.About), across, tag);
                    break;
                case SymmetricConstraint c:
                    s.Symmetric(P(c.A), P(c.B), Line(c.About), tag);
                    break;
                case FixConstraint c:
                    Fix(c.Target);
                    break;
                case DistanceDimension c when IsPoint(c.B):
                    s.Distance(P(c.A), P(c.B), Value(c, ValueKind.Length, positive: true), tag);
                    break;
                case DistanceDimension c when RadiusOf(c.A) is { } ra && RadiusOf(c.B) is { } rb:
                    AddDifference(ra, rb, c, tag);
                    break;
                case DistanceDimension c:
                    s.Distance(P(c.A), Line(c.B), Value(c, ValueKind.Length, positive: false), tag);
                    break;
                case HorizontalDistanceDimension c:
                    AddDifference(P(c.A).X, P(c.B).X, c, tag);
                    break;
                case VerticalDistanceDimension c:
                    AddDifference(P(c.A).Y, P(c.B).Y, c, tag);
                    break;
                case RadiusDimension c:
                    s.Radius(Circular(c.Curve), Value(c, ValueKind.Length, positive: true), tag);
                    break;
                case DiameterDimension c:
                    s.Diameter(Circular(c.Curve), Value(c, ValueKind.Length, positive: true), tag);
                    break;
                case AngleDimension c:
                    AddAngle(c, tag);
                    break;
                default:
                    throw Error($"unsupported constraint type {constraint.GetType().Name}.");
            }
        }

        private Param? RadiusOf(string reference) =>
            _circles.TryGetValue(reference, out var circle) ? circle.Radius
            : _arcs.TryGetValue(reference, out var arc) ? arc.Radius
            : null;

        private SolverCurve Circular(string reference)
        {
            var curve = Curve(reference);
            return curve.Kind == CurveKind.Line ? throw Error($"'{reference}' isn't a circle or arc.") : curve;
        }

        private Param Value(SketchDimension dimension, ValueKind kind, bool positive)
        {
            double value;
            try
            {
                value = _parameters.Evaluate(dimension.Value, kind);
            }
            catch (ExpressionException e)
            {
                throw Error($"'{dimension.Value.Text}': {e.Message}");
            }
            if (positive ? value <= 0 : value < 0)
            {
                throw Error($"value {dimension.Value.Text} must be {(positive ? "greater than" : "at least")} zero.");
            }
            return _system.AddParam(value, isFixed: true);
        }

        private void AddDifference(Param first, Param second, SketchDimension dimension, int tag)
        {
            var value = Value(dimension, ValueKind.Length, positive: false);
            // Unsigned like a drawn dimension: keep whichever side the points are on now.
            if (_system[second] < _system[first])
            {
                (first, second) = (second, first);
            }
            _system.Difference(first, second, value, tag);
        }

        private void AddAngle(AngleDimension dimension, int tag)
        {
            var (a, b) = (Line(dimension.A), Line(dimension.B));
            var value = Value(dimension, ValueKind.Angle, positive: false);
            var current = Direction(b) - Direction(a);
            current = Math.IEEERemainder(current, 2 * Math.PI);
            if (current < 0)
            {
                _system[value] = -_system[value];
            }
            _system.Angle(a, b, value, tag);
        }

        private double Direction(SolverLine line)
        {
            var (x1, y1) = _system.Position(line.P1);
            var (x2, y2) = _system.Position(line.P2);
            return Math.Atan2(y2 - y1, x2 - x1);
        }

        /// <summary>
        /// Finds arcs whose centre and both ends are mirrored (onto another arc, or onto the arc itself). That is one
        /// condition too many: with the centre and one end mirrored the radii are equal, so the other end can only be off
        /// along the arc. One of its two conditions settles that: the one that changes most in that direction.
        /// </summary>
        private void FindMirroredArcs(IReadOnlyList<SketchConstraint> constraints)
        {
            var symmetric = constraints.OfType<SymmetricConstraint>()
                .Where(c => _parent.ContainsKey(c.A) && _parent.ContainsKey(c.B) && !_parent.ContainsKey(c.About)).ToList();
            var arcs = _start.Where(c => c.Value is ArcCurve).Select(c => c.Key).ToList();
            foreach (var group in symmetric.GroupBy(c => c.About))
            {
                var about = group.Key;
                if (AxisDirection(about) is not { } axis)
                {
                    continue;
                }
                var onAxis = constraints.OfType<PointOnConstraint>().Where(c => c.Curve == about && _parent.ContainsKey(c.Point)).Select(c => Find(c.Point)).ToHashSet(StringComparer.Ordinal);
                if (about is XAxis or YAxis)
                {
                    onAxis.Add(Find(Origin));
                }
                foreach (var end in new[] { $"{about}.start", $"{about}.end" }.Where(_parent.ContainsKey))
                {
                    onAxis.Add(Find(end));
                }
                var images = new Dictionary<(string, string), SymmetricConstraint>();
                foreach (var c in group)
                {
                    images[(Find(c.A), Find(c.B))] = images[(Find(c.B), Find(c.A))] = c;
                }
                // The constraint that mirrors one point onto the other; also true without one for a point on the axis.
                bool Mirrored(string a, string b, out SymmetricConstraint? by)
                {
                    by = null;
                    return Find(a) == Find(b) ? onAxis.Contains(Find(a)) : images.TryGetValue((Find(a), Find(b)), out by);
                }
                for (var i = 0; i < arcs.Count; i++)
                {
                    for (var j = i; j < arcs.Count; j++)
                    {
                        var (a, b) = (arcs[i], arcs[j]);
                        // Mirroring turns an arc around: the start's image is the other's end.
                        if (!Mirrored($"{a}.center", $"{b}.center", out var centers)
                            || !Mirrored($"{a}.start", $"{b}.end", out var starts)
                            || !Mirrored($"{a}.end", $"{b}.start", out var ends))
                        {
                            continue;
                        }
                        var center = _position[$"{a}.center"];
                        if (ends is not null && !_partlyImplied.ContainsKey(ends.Id))
                        {
                            _partlyImplied[ends.Id] = NeedsAcross(_position[$"{a}.end"] - center);
                        }
                        else if (starts is not null && !_partlyImplied.ContainsKey(starts.Id))
                        {
                            _partlyImplied[starts.Id] = NeedsAcross(_position[$"{a}.start"] - center);
                        }
                        else if (centers is not null && ends is null && starts is null)
                        {
                            // Both ends on the axis: the centre is on their bisector, so only its side distance is open.
                            _partlyImplied[centers.Id] = true;
                        }
                    }
                }

                // Moving along the arc is at right angles to the radius, so a radius along the axis means moving across it.
                bool NeedsAcross(Vec2 radius) => Math.Abs(radius.X * axis.X + radius.Y * axis.Y) > Math.Abs(radius.X * axis.Y - radius.Y * axis.X);
            }
        }

        private Vec2? AxisDirection(string line)
        {
            var d = line switch
            {
                XAxis => new Vec2(1, 0),
                YAxis => new Vec2(0, 1),
                _ => _start.GetValueOrDefault(line) is LineCurve l ? l.End - l.Start : Vec2.Zero,
            };
            return d.Length < 1e-12 ? null : d * (1 / d.Length);
        }

        /// <summary>
        /// Symmetric lines that are each horizontal (or each vertical) about a horizontal or vertical axis: their directions
        /// are mirrored already, so only the offset half is needed (all of it would be redundant).
        /// </summary>
        private void FindLevelSymmetricLines(IReadOnlyList<SketchConstraint> constraints)
        {
            string? Direction(string line) => line switch
            {
                XAxis => "h",
                YAxis => "v",
                _ when constraints.OfType<HorizontalConstraint>().Any(h => h.A == line && h.B is null) => "h",
                _ when constraints.OfType<VerticalConstraint>().Any(v => v.A == line && v.B is null) => "v",
                _ => null,
            };
            foreach (var c in constraints.OfType<SymmetricConstraint>().Where(c => !IsPoint(c.A) && !IsPoint(c.B)))
            {
                if (Direction(c.A) is { } a && a == Direction(c.B) && Direction(c.About) is not null)
                {
                    _partlyImplied[c.Id] = true;
                }
            }
        }

        /// <summary>
        /// Two lines mirror each other about a third, as infinite lines: the images of one's end points lie on the other.
        /// Their end points stay free to slide along them.
        /// </summary>
        private void AddLineSymmetric(SymmetricConstraint c, int tag)
        {
            if (IsPoint(c.About))
            {
                throw Error("two lines can only be symmetric about a line.");
            }
            var (a, b, about) = (Line(c.A), Line(c.B), Line(c.About));
            var (ox, oy) = _system.Position(about.P1);
            var (ex, ey) = _system.Position(about.P2);
            var (dx, dy) = (ex - ox, ey - oy);
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-12)
            {
                throw Error("the line to mirror about has no length.");
            }
            (dx, dy) = (dx / length, dy / length);
            foreach (var end in _partlyImplied.ContainsKey(c.Id) ? new[] { a.P1 } : [a.P1, a.P2])
            {
                var (x, y) = _system.Position(end);
                var along = (x - ox) * dx + (y - oy) * dy;
                var image = _system.AddPoint(2 * (ox + dx * along) - x, 2 * (oy + dy * along) - y);
                _system.Symmetric(end, image, about, tag);
                _system.PointOnCurve(image, b, tag);
            }
        }

        /// <summary>One half of a symmetry: equally far from the line (<paramref name="across"/>), or level with each other along it.</summary>
        private void AddHalfSymmetric(SolverPoint a, SolverPoint b, SolverLine about, bool across, int tag)
        {
            var between = _system.AddLine(a, b);
            if (!across)
            {
                _system.Perpendicular(between, about, tag);
                return;
            }
            var (ax, ay) = _system.Position(a);
            var (bx, by) = _system.Position(b);
            var middle = _system.AddPoint((ax + bx) / 2, (ay + by) / 2);
            _system.Midpoint(middle, between, tag);
            _system.PointOnCurve(middle, about, tag);
        }

        private void AddTangent(TangentConstraint c, int tag)
        {
            var (a, b) = (Curve(c.A), Curve(c.B));
            if (a.Kind == CurveKind.Line && b.Kind == CurveKind.Line)
            {
                throw Error("two lines can't be tangent (use parallel or coincident).");
            }
            // Curves that share an end point are tangent *at* that point.
            var shared = EndPoints(c.A).Select(Find).Intersect(EndPoints(c.B).Select(Find)).FirstOrDefault();
            if (shared is not null)
            {
                _system.Tangent(a, b, _points[shared], tag);
            }
            else
            {
                _system.Tangent(a, b, tag);
            }
        }

        private IEnumerable<string> EndPoints(string id) => _start.GetValueOrDefault(id) switch
        {
            LineCurve or ArcCurve => [$"{id}.start", $"{id}.end"],
            _ => [],
        };

        private void Fix(string target)
        {
            if (IsPoint(target))
            {
                var p = P(target);
                _system.SetFixed(p.X, true);
                _system.SetFixed(p.Y, true);
                return;
            }
            if (!_start.TryGetValue(target, out var curve))
            {
                throw Error($"Unknown point or entity '{target}'.");
            }
            foreach (var (role, _) in PointsOf(curve))
            {
                Fix(role.Length == 0 ? target : $"{target}.{role}");
            }
            if (_circles.TryGetValue(target, out var circle))
            {
                _system.SetFixed(circle.Radius, true);
            }
            if (_arcs.TryGetValue(target, out var arc))
            {
                _system.SetFixed(arc.Radius, true);
                _system.SetFixed(arc.StartAngle, true);
                _system.SetFixed(arc.EndAngle, true);
            }
        }

        // ------------------------------------------------------------ results

        private (HashSet<string> Points, HashSet<string> Entities) Freedom(IReadOnlySet<Param> free)
        {
            var points = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in _parent.Keys)
            {
                var p = _points[Find(key)];
                if (free.Contains(p.X) || free.Contains(p.Y))
                {
                    points.Add(key);
                }
            }
            var entities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (id, curve) in _start)
            {
                var moving = PointsOf(curve).Any(p => points.Contains(p.Role.Length == 0 ? id : $"{id}.{p.Role}"))
                    || (_circles.TryGetValue(id, out var c) && free.Contains(c.Radius))
                    || (_arcs.TryGetValue(id, out var a) && (free.Contains(a.Radius) || free.Contains(a.StartAngle) || free.Contains(a.EndAngle)));
                if (moving)
                {
                    entities.Add(id);
                }
            }
            return (points, entities);
        }

        private Dictionary<string, SketchCurve> ReadBack()
        {
            var result = new Dictionary<string, SketchCurve>(StringComparer.Ordinal);
            foreach (var (id, curve) in _start)
            {
                result[id] = Held(id) ? curve : curve switch
                {
                    LineCurve => new LineCurve(Pos($"{id}.start"), Pos($"{id}.end")),
                    CircleCurve => new CircleCurve(Pos($"{id}.center"), _system[_circles[id].Radius]),
                    ArcCurve => ReadArc(_arcs[id]),
                    PointCurve => new PointCurve(Pos(id)),
                    _ => curve,
                };
            }
            return result;
        }

        private ArcCurve ReadArc(SolverArc arc)
        {
            var (cx, cy) = _system.Position(arc.Center);
            var a0 = _system[arc.StartAngle];
            var a1 = _system[arc.EndAngle];
            if (a1 < a0)
            {
                a1 += 2 * Math.PI * Math.Ceiling((a0 - a1) / (2 * Math.PI));
            }
            return new ArcCurve(new Vec2(cx, cy), Math.Abs(_system[arc.Radius]), a0, a1);
        }

        private Vec2 Pos(string reference)
        {
            var (x, y) = _system.Position(P(reference));
            return new Vec2(x, y);
        }
    }
}
