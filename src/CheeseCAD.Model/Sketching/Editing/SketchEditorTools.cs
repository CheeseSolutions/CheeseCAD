using System.Globalization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using static CheeseCAD.Model.Sketching.Editing.SketchGeometry;

namespace CheeseCAD.Model.Sketching.Editing;

/// <summary>Modify tools: arcs by three points or tangent, fillet, trim, extend, offset, mirror, project, lasso.</summary>
public sealed partial class SketchEditor
{
    private const double Eps = 1e-6;

    private List<Vec2>? _lassoPath;

    /// <summary>Drags on empty space draw a lasso instead of a box.</summary>
    public bool Lasso { get; set; }

    /// <summary>The lasso being drawn, if any.</summary>
    public IReadOnlyList<Vec2>? LassoPath => _lassoPath;

    /// <summary>A tool made a dimension whose value the user will want to type (e.g. a fillet radius).</summary>
    public event Action<string>? EditDimensionRequested;

    /// <summary>
    /// Forgets the press in progress (no click, drag or box on release), e.g. when a
    /// long press opens the list of items under the cursor instead.
    /// </summary>
    public void AbortPress()
    {
        var dragged = _dragSolution is not null;
        _drag = null;
        _dragSolution = null;
        _boxStart = null;
        _lassoPath = null;
        _clickItem = null;
        if (dragged)
        {
            Refresh();
        }
        Changed?.Invoke();
    }

    /// <summary>Makes one of <see cref="Candidates"/> the hovered item (e.g. from the disambiguation list).</summary>
    public void SetCandidate(int index)
    {
        if (index >= 0 && index < _candidates.Count)
        {
            CandidateIndex = index;
            Changed?.Invoke();
        }
    }

    private void LassoSelect(List<Vec2> path, bool additive)
    {
        if (!additive)
        {
            _selection.Clear();
        }
        bool Inside(Vec2 p)
        {
            var inside = false;
            for (int i = 0, j = path.Count - 1; i < path.Count; j = i++)
            {
                var (a, b) = (path[i], path[j]);
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                {
                    inside = !inside;
                }
            }
            return inside;
        }
        foreach (var (id, curve) in Solution.Curves)
        {
            if (Samples(curve).All(Inside))
            {
                _selection.Add(new SketchItem(curve is PointCurve ? SketchItemKind.Point : SketchItemKind.Curve, id));
            }
        }
    }

    // ---------------------------------------------------------------- shared helpers

    private static SketchArc ArcEntity(string id, ArcCurve arc, bool construction = false)
    {
        var start = arc.StartAngle;
        var end = start + (Normalize(arc.EndAngle - start) is var sweep && sweep < 1e-12 ? 2 * Math.PI : sweep);
        return new SketchArc
        {
            Id = id,
            Center = (arc.Center.X, arc.Center.Y),
            Radius = arc.Radius,
            StartAngle = start * 180 / Math.PI,
            EndAngle = end * 180 / Math.PI,
            Construction = construction,
        };
    }

    private static SketchEntity EntityFor(string id, SketchCurve curve, bool construction) => curve switch
    {
        LineCurve l => new SketchLine { Id = id, Start = (l.Start.X, l.Start.Y), End = (l.End.X, l.End.Y), Construction = construction },
        CircleCurve c => new SketchCircle { Id = id, Center = (c.Center.X, c.Center.Y), Radius = c.Radius, Construction = construction },
        ArcCurve a => ArcEntity(id, a, construction),
        PointCurve p => new SketchPoint { Id = id, Position = (p.Position.X, p.Position.Y), Construction = construction },
        _ => throw new ArgumentException("Unknown curve.", nameof(curve)),
    };

    /// <summary>Replaces an entity's geometry with <paramref name="curve"/>, keeping id and construction.</summary>
    private static void Replace(List<SketchEntity> entities, string id, SketchCurve curve)
    {
        var i = entities.FindIndex(e => e.Id == id);
        entities[i] = EntityFor(id, curve, entities[i].Construction);
    }

    private bool IsConstruction(string id) => Feature.Entities.FirstOrDefault(e => e.Id == id)?.Construction == true;

    private static void RemoveEntity(List<SketchEntity> entities, List<SketchConstraint> constraints, string id)
    {
        entities.RemoveAll(e => e.Id == id);
        constraints.RemoveAll(c => References(c).Any(r => EntityOf(r) == id));
    }

    /// <summary>The same constraint with point/curve references mapped.</summary>
    private static SketchConstraint Rewrite(SketchConstraint constraint, Func<string, string> map) => constraint switch
    {
        CoincidentConstraint c => c with { A = map(c.A), B = map(c.B) },
        ConcentricConstraint c => c with { A = map(c.A), B = map(c.B) },
        PointOnConstraint c => c with { Point = map(c.Point), Curve = map(c.Curve) },
        HorizontalConstraint c => c with { A = map(c.A), B = c.B is null ? null : map(c.B) },
        VerticalConstraint c => c with { A = map(c.A), B = c.B is null ? null : map(c.B) },
        ParallelConstraint c => c with { A = map(c.A), B = map(c.B) },
        PerpendicularConstraint c => c with { A = map(c.A), B = map(c.B) },
        TangentConstraint c => c with { A = map(c.A), B = map(c.B) },
        EqualConstraint c => c with { A = map(c.A), B = map(c.B) },
        MidpointConstraint c => c with { Point = map(c.Point), Line = map(c.Line) },
        SymmetricConstraint c => c with { A = map(c.A), B = map(c.B), About = map(c.About) },
        FixConstraint c => c with { Target = map(c.Target) },
        DistanceDimension c => c with { A = map(c.A), B = map(c.B) },
        HorizontalDistanceDimension c => c with { A = map(c.A), B = map(c.B) },
        VerticalDistanceDimension c => c with { A = map(c.A), B = map(c.B) },
        RadiusDimension c => c with { Curve = map(c.Curve) },
        DiameterDimension c => c with { Curve = map(c.Curve) },
        AngleDimension c => c with { A = map(c.A), B = map(c.B) },
        _ => constraint,
    };

    /// <summary>
    /// Drops what depends on a line's length (equal lines, midpoints) before a tool changes it; keeping it would resize
    /// the other lines too. Lines that were equal through this one stay equal to each other.
    /// </summary>
    private static void DropLength(SketchFeature f, List<SketchConstraint> constraints, string line)
    {
        constraints.RemoveAll(c => c is MidpointConstraint m && m.Line == line);
        var equal = constraints.OfType<EqualConstraint>().Where(c => c.A == line || c.B == line).ToList();
        var others = equal.Select(c => c.A == line ? c.B : c.A).Where(id => id != line).Distinct(StringComparer.Ordinal).ToList();
        constraints.RemoveAll(c => c is EqualConstraint e && equal.Contains(e));
        constraints.AddRange(others.Skip(1).Select(id => new EqualConstraint { Id = f.NewConstraintId(), A = others[0], B = id }));
    }

    private static void DropOn(List<SketchConstraint> constraints, params string[] references) =>
        constraints.RemoveAll(c => References(c).Any(references.Contains));

    /// <summary>The nearest real (non-point) curve within pick range.</summary>
    private (string Id, SketchCurve Curve)? CurveNear(Vec2 p, Func<SketchCurve, bool>? filter = null)
    {
        var tolerance = PickPixels * _pixel;
        return Solution.Curves
            .Where(c => c.Value is not PointCurve && (filter?.Invoke(c.Value) ?? true))
            .Select(c => (c.Key, c.Value, Distance: (Closest(c.Value, p) - p).Length))
            .Where(c => c.Distance <= tolerance)
            .OrderBy(c => c.Distance)
            .Select(c => ((string, SketchCurve)?)(c.Key, c.Value))
            .FirstOrDefault();
    }

    /// <summary>Line and arc end points at a location (as references, with their entity).</summary>
    private List<(string Ref, string Id, string Role, Vec2 Position)> EndsAt(Vec2 p, double tolerance) =>
        [.. Solution.Curves
            .Where(c => c.Value is LineCurve or ArcCurve)
            .SelectMany(c => Points(c.Value).Where(x => x.Role is "start" or "end").Select(x => (Ref: $"{c.Key}.{x.Role}", Id: c.Key, x.Role, x.Position)))
            .Where(x => (x.Position - p).Length <= tolerance)
            .OrderBy(x => (x.Position - p).Length)];

    // ---------------------------------------------------------------- 3-point and tangent arcs

    /// <summary>The arc from s to e through m; Reversed when it runs counter-clockwise from e to s.</summary>
    private static (ArcCurve Arc, bool Reversed)? ThreePointArc(Vec2 s, Vec2 e, Vec2 m)
    {
        if (Circumcenter(s, e, m) is not { } c)
        {
            return null;
        }
        var r = (s - c).Length;
        var (a0, a1) = (AngleOf(c, s), AngleOf(c, e));
        return InSweep(AngleOf(c, m), a0, a1)
            ? (new ArcCurve(c, r, a0, a0 + Normalize(a1 - a0)), false)
            : (new ArcCurve(c, r, a1, a1 + Normalize(a0 - a1)), true);
    }

    private void CreateThreePointArc()
    {
        var (start, end) = (_snaps[0], _snaps[1]);
        if (ThreePointArc(_clicks[0], _clicks[1], _clicks[2]) is not { } plan)
        {
            Message = "3-point arc: the points are in a line.";
            ResetTool();
            return;
        }
        Change("Arc", (f, entities, constraints) =>
        {
            var id = f.NewEntityId();
            entities.Add(ArcEntity(id, plan.Arc));
            var (startRef, endRef) = plan.Reversed ? ($"{id}.end", $"{id}.start") : ($"{id}.start", $"{id}.end");
            constraints.AddRange(Inferred(f, start, startRef));
            constraints.AddRange(Inferred(f, end, endRef));
        });
        ResetTool();
    }

    /// <summary>A line or arc end at <paramref name="p"/>, with the direction leaving the curve there.</summary>
    private (Vec2 Position, Vec2 Direction, string PointRef, string CurveId)? TangentStart(Vec2 p)
    {
        foreach (var end in EndsAt(p, PickPixels * _pixel))
        {
            var direction = Solution.Curves[end.Id] switch
            {
                LineCurve l => Normalized(end.Role == "end" ? l.End - l.Start : l.Start - l.End),
                ArcCurve a => end.Role == "end"
                    ? Perpendicular(Polar(a.EndAngle))
                    : Perpendicular(Polar(a.StartAngle)) * -1,
                _ => (Vec2?)null,
            };
            if (direction is { } d)
            {
                return (end.Position, d, end.Ref, end.Id);
            }
        }
        return null;
    }

    /// <summary>The arc leaving <paramref name="s"/> along <paramref name="direction"/> and ending at <paramref name="e"/>.</summary>
    private static (ArcCurve Arc, bool Reversed)? TangentArcTo(Vec2 s, Vec2 direction, Vec2 e)
    {
        var v = e - s;
        var n = Perpendicular(direction);
        var h = Dot(v, n);
        if (Math.Abs(h) < 1e-9 * Math.Max(v.Length, 1e-9))
        {
            return null;
        }
        var r = Dot(v, v) / (2 * h);
        var c = s + n * r;
        var (a0, a1) = (AngleOf(c, s), AngleOf(c, e));
        // Turning left runs counter-clockwise from s; turning right, counter-clockwise from e.
        return r > 0
            ? (new ArcCurve(c, r, a0, a0 + Normalize(a1 - a0)), false)
            : (new ArcCurve(c, -r, a1, a1 + Normalize(a0 - a1)), true);
    }

    private void CreateTangentArc()
    {
        var endSnap = _snaps[1];
        if (TangentStart(_clicks[0]) is not { } start || TangentArcTo(start.Position, start.Direction, endSnap.Position) is not { } plan)
        {
            Message = "Tangent arc: that end point would make a straight line.";
            ResetTool();
            return;
        }
        Change("Tangent arc", (f, entities, constraints) =>
        {
            var id = f.NewEntityId();
            entities.Add(ArcEntity(id, plan.Arc));
            var (startRef, endRef) = plan.Reversed ? ($"{id}.end", $"{id}.start") : ($"{id}.start", $"{id}.end");
            constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = startRef, B = start.PointRef });
            constraints.Add(new TangentConstraint { Id = f.NewConstraintId(), A = start.CurveId, B = id });
            constraints.AddRange(Inferred(f, endSnap, endRef));
        });
        ResetTool();
    }

    // ---------------------------------------------------------------- fillet

    private sealed record FilletPlanResult(string Ref1, string Ref2, string Line1, string Line2, Vec2 T1, Vec2 T2, ArcCurve Arc, bool ArcStartsAtT1, double Radius);

    /// <summary>Rounds the corner of two lines meeting at <paramref name="p"/> (default radius: a fifth of the shorter line).</summary>
    private FilletPlanResult? FilletPlan(Vec2 p, double? radius)
    {
        var ends = EndsAt(p, PickPixels * _pixel).Where(e => Solution.Curves[e.Id] is LineCurve).ToList();
        if (ends.Count == 0)
        {
            return null;
        }
        var corner = ends[0].Position;
        var atCorner = ends.Where(e => (e.Position - corner).Length < Eps).ToList();
        if (atCorner.Count != 2 || atCorner[0].Id == atCorner[1].Id)
        {
            return null;
        }
        var (e1, e2) = (atCorner[0], atCorner[1]);
        Vec2 Other(string id, string role) => Solution.Curves[id] is LineCurve l ? (role == "end" ? l.Start : l.End) : corner;
        var (o1, o2) = (Other(e1.Id, e1.Role), Other(e2.Id, e2.Role));
        var (len1, len2) = ((o1 - corner).Length, (o2 - corner).Length);
        var (d1, d2) = (Normalized(o1 - corner), Normalized(o2 - corner));
        var angle = Math.Acos(Math.Clamp(Dot(d1, d2), -1, 1));
        if (angle < 1e-3 || angle > Math.PI - 1e-3)
        {
            return null;
        }
        var half = angle / 2;
        var r = radius ?? Math.Round(0.2 * Math.Min(len1, len2) * Math.Tan(half), 2);
        if (r <= 0)
        {
            return null;
        }
        var setback = r / Math.Tan(half);
        if (setback >= Math.Min(len1, len2) - Eps)
        {
            if (radius is not null)
            {
                return null;
            }
            setback = 0.9 * Math.Min(len1, len2);
            r = setback * Math.Tan(half);
        }
        var (t1, t2) = (corner + d1 * setback, corner + d2 * setback);
        var center = corner + Normalized(d1 + d2) * (r / Math.Sin(half));
        var (a1, a2) = (AngleOf(center, t1), AngleOf(center, t2));
        var startsAtT1 = Normalize(a2 - a1) <= Math.PI;
        var arc = startsAtT1 ? new ArcCurve(center, r, a1, a1 + Normalize(a2 - a1)) : new ArcCurve(center, r, a2, a2 + Normalize(a1 - a2));
        return new FilletPlanResult(e1.Ref, e2.Ref, e1.Id, e2.Id, t1, t2, arc, startsAtT1, r);
    }

    /// <summary>Fillets the corner at <paramref name="p"/>; the radius becomes a dimension (see <see cref="EditDimensionRequested"/>).</summary>
    public bool Fillet(Vec2 p, double? radius = null)
    {
        if (FilletPlan(p, radius) is not { } plan)
        {
            Message = "Fillet: click a corner where exactly two lines meet (and that's not straight).";
            Changed?.Invoke();
            return false;
        }
        string? dimension = null;
        var ok = Change("Fillet", (f, entities, constraints) =>
        {
            var line1 = (LineCurve)Solution.Curves[plan.Line1];
            var line2 = (LineCurve)Solution.Curves[plan.Line2];
            Replace(entities, plan.Line1, plan.Ref1.EndsWith(".end", StringComparison.Ordinal) ? line1 with { End = plan.T1 } : line1 with { Start = plan.T1 });
            Replace(entities, plan.Line2, plan.Ref2.EndsWith(".end", StringComparison.Ordinal) ? line2 with { End = plan.T2 } : line2 with { Start = plan.T2 });
            // Whatever held the sharp corner no longer applies.
            DropOn(constraints, plan.Ref1, plan.Ref2);
            DropLength(f, constraints, plan.Line1);
            DropLength(f, constraints, plan.Line2);
            var id = f.NewEntityId();
            entities.Add(ArcEntity(id, plan.Arc));
            var (atStart, atEnd) = plan.ArcStartsAtT1 ? (plan.Ref1, plan.Ref2) : (plan.Ref2, plan.Ref1);
            constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{id}.start", B = atStart });
            constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{id}.end", B = atEnd });
            constraints.Add(new TangentConstraint { Id = f.NewConstraintId(), A = plan.Line1, B = id });
            constraints.Add(new TangentConstraint { Id = f.NewConstraintId(), A = plan.Line2, B = id });
            var r = new RadiusDimension { Id = f.NewConstraintId(), Curve = id, Value = Number(plan.Radius) };
            dimension = r.Id;
            constraints.Add(r);
        });
        if (ok)
        {
            EditDimensionRequested?.Invoke(dimension!);
        }
        return ok;
    }

    // ---------------------------------------------------------------- trim

    private sealed record TrimPlanResult(string Id, SketchCurve Removed, Action<SketchFeature, List<SketchEntity>, List<SketchConstraint>> Apply);

    /// <summary>
    /// Where other curves cross, touch or end on the given one: the point, the other curve and, when it ends there,
    /// the reference of that end.
    /// </summary>
    private List<(Vec2 Point, string Other, string? End)> Cuts(string id, SketchCurve curve)
    {
        static IEnumerable<(string Role, Vec2 Position)> Ends(SketchCurve c) => Points(c).Where(x => x.Role is "start" or "end");
        var cuts = new List<(Vec2 Point, string Other, string? End)>();
        foreach (var (other, c) in Solution.Curves.Where(c => c.Key != id && c.Value is not PointCurve))
        {
            var ends = Ends(c).Where(e => (Closest(curve, e.Position) - e.Position).Length <= TouchTolerance).ToList();
            cuts.AddRange(ends.Select(e => (e.Position, other, (string?)$"{other}.{e.Role}")));
            // An end on the curve (the other's or its own) is the exact spot of a crossing or touch found next to it.
            var near = Touch(curve, c)?.Spread ?? TouchTolerance;
            var known = ends.Concat(Ends(curve)).ToList();
            cuts.AddRange(Intersections(curve, c).Where(q => known.All(e => (e.Position - q).Length > near)).Select(q => (q, other, (string?)null)));
        }
        return cuts;
    }

    private TrimPlanResult? TrimPlan(Vec2 p)
    {
        if (CurveNear(p) is not { } target)
        {
            return null;
        }
        var (id, curve) = target;
        var cuts = Cuts(id, curve);
        void Delete(SketchFeature _, List<SketchEntity> entities, List<SketchConstraint> constraints) => RemoveEntity(entities, constraints, id);
        PointOnConstraint On(SketchFeature f, string point, string other) => new() { Id = f.NewConstraintId(), Point = point, Curve = other };
        // Holds a new end at the cut: joined to the other curve's end if it has one there, otherwise on the curve.
        void Join(SketchFeature f, List<SketchConstraint> constraints, string point, string other, string? end)
        {
            if (end is null)
            {
                constraints.Add(On(f, point, other));
                return;
            }
            constraints.RemoveAll(c => c is PointOnConstraint on && on.Point == end && on.Curve == id);
            constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = point, B = end });
        }

        switch (curve)
        {
            case LineCurve l:
                {
                    var ts = cuts.Select(c => (T: LineParam(l, c.Point), c.Other, c.End)).Where(c => c.T > Eps && c.T < 1 - Eps).OrderBy(c => c.T).ToList();
                    var tc = Math.Clamp(LineParam(l, p), 0, 1);
                    var prev = ts.LastOrDefault(c => c.T < tc);
                    var next = ts.FirstOrDefault(c => c.T > tc);
                    Vec2 At(double t) => l.Start + (l.End - l.Start) * t;
                    return (prev.Other, next.Other) switch
                    {
                        (null, null) => new TrimPlanResult(id, l, Delete),
                        (not null, null) => new TrimPlanResult(id, new LineCurve(At(prev.T), l.End), (f, entities, constraints) =>
                        {
                            Replace(entities, id, l with { End = At(prev.T) });
                            DropOn(constraints, $"{id}.end");
                            DropLength(f, constraints, id);
                            Join(f, constraints, $"{id}.end", prev.Other, prev.End);
                        }),
                        (null, not null) => new TrimPlanResult(id, new LineCurve(l.Start, At(next.T)), (f, entities, constraints) =>
                        {
                            Replace(entities, id, l with { Start = At(next.T) });
                            DropOn(constraints, $"{id}.start");
                            DropLength(f, constraints, id);
                            Join(f, constraints, $"{id}.start", next.Other, next.End);
                        }),
                        _ => new TrimPlanResult(id, new LineCurve(At(prev.T), At(next.T)), (f, entities, constraints) =>
                        {
                            var piece = f.NewEntityId();
                            Replace(entities, id, l with { End = At(prev.T) });
                            entities.Add(EntityFor(piece, new LineCurve(At(next.T), l.End), IsConstruction(id)));
                            DropLength(f, constraints, id);
                            for (var i = 0; i < constraints.Count; i++)
                            {
                                constraints[i] = Rewrite(constraints[i], r => r == $"{id}.end" ? $"{piece}.end" : r);
                            }
                            Join(f, constraints, $"{id}.end", prev.Other, prev.End);
                            Join(f, constraints, $"{piece}.start", next.Other, next.End);
                            // The two pieces stay on one line.
                            constraints.Add(On(f, $"{piece}.start", id));
                            constraints.Add(On(f, $"{piece}.end", id));
                        }),
                    };
                }
            case CircleCurve c:
                {
                    var angles = cuts.Select(x => (A: AngleOf(c.Center, x.Point), x.Other, x.End)).ToList();
                    var distinct = angles.Select(x => Math.Round(Normalize(x.A), 9)).Distinct().Count();
                    if (distinct < 2)
                    {
                        return new TrimPlanResult(id, c, Delete);
                    }
                    var ac = AngleOf(c.Center, p);
                    var next = angles.MinBy(x => Normalize(x.A - ac));
                    var prev = angles.MaxBy(x => Normalize(x.A - ac));
                    var removed = new ArcCurve(c.Center, c.Radius, prev.A, prev.A + Normalize(next.A - prev.A));
                    var kept = new ArcCurve(c.Center, c.Radius, next.A, next.A + Normalize(prev.A - next.A));
                    return new TrimPlanResult(id, removed, (f, entities, constraints) =>
                    {
                        Replace(entities, id, kept);
                        Join(f, constraints, $"{id}.start", next.Other, next.End);
                        Join(f, constraints, $"{id}.end", prev.Other, prev.End);
                    });
                }
            case ArcCurve a:
                {
                    var sweep = Normalize(a.EndAngle - a.StartAngle);
                    double U(Vec2 q) => Normalize(AngleOf(a.Center, q) - a.StartAngle);
                    var us = cuts.Select(x => (U: U(x.Point), x.Other, x.End)).Where(x => x.U > Eps && x.U < sweep - Eps).OrderBy(x => x.U).ToList();
                    var uc = U(p) is var u && u <= sweep ? u : (u - sweep < 2 * Math.PI - u ? sweep : 0);
                    var prev = us.LastOrDefault(x => x.U < uc);
                    var next = us.FirstOrDefault(x => x.U > uc);
                    ArcCurve Piece(double from, double to) => new(a.Center, a.Radius, a.StartAngle + from, a.StartAngle + to);
                    return (prev.Other, next.Other) switch
                    {
                        (null, null) => new TrimPlanResult(id, a, Delete),
                        (not null, null) => new TrimPlanResult(id, Piece(prev.U, sweep), (f, entities, constraints) =>
                        {
                            Replace(entities, id, Piece(0, prev.U));
                            DropOn(constraints, $"{id}.end");
                            Join(f, constraints, $"{id}.end", prev.Other, prev.End);
                        }),
                        (null, not null) => new TrimPlanResult(id, Piece(0, next.U), (f, entities, constraints) =>
                        {
                            Replace(entities, id, Piece(next.U, sweep));
                            DropOn(constraints, $"{id}.start");
                            Join(f, constraints, $"{id}.start", next.Other, next.End);
                        }),
                        _ => new TrimPlanResult(id, Piece(prev.U, next.U), (f, entities, constraints) =>
                        {
                            var piece = f.NewEntityId();
                            Replace(entities, id, Piece(0, prev.U));
                            entities.Add(EntityFor(piece, Piece(next.U, sweep), IsConstruction(id)));
                            for (var i = 0; i < constraints.Count; i++)
                            {
                                constraints[i] = Rewrite(constraints[i], r => r == $"{id}.end" ? $"{piece}.end" : r);
                            }
                            Join(f, constraints, $"{id}.end", prev.Other, prev.End);
                            Join(f, constraints, $"{piece}.start", next.Other, next.End);
                            constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{piece}.center", B = $"{id}.center" });
                            constraints.Add(new EqualConstraint { Id = f.NewConstraintId(), A = id, B = piece });
                        }),
                    };
                }
            default:
                return null;
        }
    }

    /// <summary>Removes the piece of the curve under <paramref name="p"/> between its neighbouring intersections.</summary>
    public bool Trim(Vec2 p)
    {
        if (TrimPlan(p) is not { } plan)
        {
            Message = "Trim: click on a curve.";
            Changed?.Invoke();
            return false;
        }
        var ok = Change("Trim", plan.Apply);
        if (ok)
        {
            _selection.RemoveWhere(s => s.Ref == plan.Id || s.Ref.StartsWith(plan.Id + ".", StringComparison.Ordinal));
            Preview = [];
        }
        return ok;
    }

    // ---------------------------------------------------------------- extend

    private (string Id, string Role, Vec2 From, Vec2 To, string Other)? ExtendPlan(Vec2 p)
    {
        if (CurveNear(p, c => c is LineCurve) is not { Curve: LineCurve line } target)
        {
            return null;
        }
        var atEnd = LineParam(line, p) > 0.5;
        var best = Solution.Curves
            .Where(c => c.Key != target.Id && c.Value is not PointCurve)
            .SelectMany(c => CarrierIntersections(line, c.Value).Where(q => WithinExtent(c.Value, q)).Select(q => (Q: q, T: LineParam(line, q), Other: c.Key)))
            .Where(x => atEnd ? x.T > 1 + Eps : x.T < -Eps)
            .OrderBy(x => atEnd ? x.T : -x.T)
            .FirstOrDefault();
        if (best.Other is null)
        {
            return null;
        }
        return (target.Id, atEnd ? "end" : "start", atEnd ? line.End : line.Start, best.Q, best.Other);
    }

    /// <summary>Extends the line under <paramref name="p"/> (at its nearer end) to the next curve it would meet.</summary>
    public bool Extend(Vec2 p)
    {
        if (ExtendPlan(p) is not { } plan)
        {
            Message = "Extend: click a line near the end that should reach another curve.";
            Changed?.Invoke();
            return false;
        }
        var ok = Change("Extend", (f, entities, constraints) =>
        {
            var line = (LineCurve)Solution.Curves[plan.Id];
            Replace(entities, plan.Id, plan.Role == "end" ? line with { End = plan.To } : line with { Start = plan.To });
            var end = $"{plan.Id}.{plan.Role}";
            DropOn(constraints, end);
            DropLength(f, constraints, plan.Id);
            constraints.Add(new PointOnConstraint { Id = f.NewConstraintId(), Point = end, Curve = plan.Other });
        });
        if (ok)
        {
            Preview = [];
        }
        return ok;
    }

    // ---------------------------------------------------------------- offset

    /// <summary>
    /// Offsets the selected curves by <paramref name="distance"/>: outwards for closed
    /// chains and circles, away from the selection's centre for open chains; negative
    /// goes the other way. Chains stay joined at their corners. All offset distances use
    /// one new parameter (returned), so they change together.
    /// </summary>
    public string? Offset(double distance)
    {
        var ids = Selected(SketchItemKind.Curve).Select(s => s.Ref)
            .Where(id => Solution.Curves.TryGetValue(id, out var c) && c is LineCurve or CircleCurve or ArcCurve)
            .ToList();
        if (ids.Count == 0 || Math.Abs(distance) < 1e-9)
        {
            Message = "Offset: select lines, arcs or circles (a chain or loop is offset as a whole).";
            Changed?.Invoke();
            return null;
        }
        var d = Math.Abs(distance);
        var parameter = Enumerable.Range(1, 1000).Select(i => $"offset{i}").First(n => _document.Parameters.All(x => x.Name != n));
        var curves = ids.ToDictionary(id => id, id => Solution.Curves[id], StringComparer.Ordinal);
        var made = new Dictionary<string, SketchCurve>(StringComparer.Ordinal);
        var joints = new List<(string A, string B, bool Tangent)>();
        var open = false;

        foreach (var id in ids.Where(id => curves[id] is CircleCurve))
        {
            var c = (CircleCurve)curves[id];
            var r = c.Radius + Math.Sign(distance) * d;
            if (r <= 0)
            {
                Message = "Offset: that would shrink a circle to nothing.";
                Changed?.Invoke();
                return null;
            }
            made[id] = c with { Radius = r };
        }

        foreach (var (chain, closed) in Chains(ids.Where(id => curves[id] is not CircleCurve).ToList(), curves))
        {
            // Side: outwards for loops (right of a counter-clockwise run), else away from the centre.
            Vec2 Entry(int i) => End(curves[chain[i].Id], !chain[i].Reversed);
            Vec2 Exit(int i) => End(curves[chain[i].Id], chain[i].Reversed);
            double side;
            if (closed)
            {
                var area = 0.0;
                foreach (var (id, reversed) in chain)
                {
                    var along = Samples(curves[id]).ToList();
                    if (reversed)
                    {
                        along.Reverse();
                    }
                    area += along.Zip(along.Skip(1), (a, b) => a.X * b.Y - b.X * a.Y).Sum();
                }
                side = area > 0 ? -1 : 1;
            }
            else
            {
                var all = chain.SelectMany(c => Points(curves[c.Id]).Select(x => x.Position)).ToList();
                var centre = all.Aggregate((a, b) => a + b) * (1.0 / all.Count);
                var (a0, b0) = (Entry(0), Exit(0));
                side = Dot((a0 + b0) * 0.5 - centre, Perpendicular(Normalized(b0 - a0))) >= 0 ? 1 : -1;
            }
            side *= Math.Sign(distance);

            foreach (var (id, reversed) in chain)
            {
                switch (curves[id])
                {
                    case LineCurve l:
                        var direction = Normalized(reversed ? l.Start - l.End : l.End - l.Start);
                        var shift = Perpendicular(direction) * (side * d);
                        made[id] = new LineCurve(l.Start + shift, l.End + shift);
                        break;
                    case ArcCurve a:
                        // Travelling counter-clockwise the left side faces the centre.
                        var r = a.Radius + side * (reversed ? 1 : -1) * d;
                        if (r <= 0)
                        {
                            Message = "Offset: that would shrink an arc to nothing.";
                            Changed?.Invoke();
                            return null;
                        }
                        made[id] = a with { Radius = r };
                        break;
                }
            }

            // Join consecutive pieces: they end where the offset lines and circles cross, next to the original corner.
            var count = closed ? chain.Count : chain.Count - 1;
            for (var i = 0; i < count; i++)
            {
                var (x, y) = (chain[i], chain[(i + 1) % chain.Count]);
                var exitRole = x.Reversed ? "start" : "end";
                var entryRole = y.Reversed ? "end" : "start";
                var (ex, ey) = (End(made[x.Id], x.Reversed), End(made[y.Id], !y.Reversed));
                // Smooth joints stay joined by themselves (up to what the solver leaves open).
                var smooth = (curves[x.Id] is ArcCurve || curves[y.Id] is ArcCurve) && IsTangentJoint(curves[x.Id], curves[y.Id])
                    && (ex - ey).Length < 1e-3 * Math.Max(1, d);
                if (!smooth)
                {
                    var corner = Exit(i);
                    var meets = CarrierIntersections(made[x.Id], made[y.Id]);
                    if (meets.Count > 0)
                    {
                        var meet = meets.MinBy(p => (p - corner).Length);
                        made[x.Id] = WithEnd(made[x.Id], exitRole, meet);
                        made[y.Id] = WithEnd(made[y.Id], entryRole, meet);
                    }
                    else if ((ex - ey).Length >= 1e-6 * Math.Max(1, d))
                    {
                        open = true;
                        continue;
                    }
                }
                joints.Add(($"{x.Id}.{exitRole}", $"{y.Id}.{entryRole}", smooth));
            }
        }

        var (spaced, implied, loose) = OffsetConditions(ids, curves, joints);
        var ok = Change("Offset", (f, entities, constraints) =>
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var id in ids)
            {
                var copy = map[id] = f.NewEntityId();
                entities.Add(EntityFor(copy, made[id], IsConstruction(id)));
                switch (made[id])
                {
                    case LineCurve:
                        if (!implied.Contains(id))
                        {
                            constraints.Add(new ParallelConstraint { Id = f.NewConstraintId(), A = copy, B = id });
                        }
                        if (spaced.Contains(id))
                        {
                            constraints.Add(new DistanceDimension { Id = f.NewConstraintId(), A = $"{copy}.start", B = id, Value = parameter });
                        }
                        break;
                    case CircleCurve or ArcCurve:
                        constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = $"{copy}.center", B = $"{id}.center" });
                        if (spaced.Contains(id))
                        {
                            constraints.Add(new DistanceDimension { Id = f.NewConstraintId(), A = copy, B = id, Value = parameter });
                        }
                        break;
                }
            }
            string Mapped(string reference) => map[EntityOf(reference)] + reference[reference.IndexOf('.')..];
            foreach (var (i, (a, b, tangent)) in joints.Index())
            {
                constraints.Add(new CoincidentConstraint { Id = f.NewConstraintId(), A = Mapped(a), B = Mapped(b) });
                if (tangent && !loose.Contains(i))
                {
                    constraints.Add(new TangentConstraint { Id = f.NewConstraintId(), A = map[EntityOf(a)], B = map[EntityOf(b)] });
                }
            }
        }, (parameter, $"{d.ToString("0.###", CultureInfo.InvariantCulture)} mm"));
        if (ok && open)
        {
            Message = "Offset: some corners stay open, as the offset curves don't meet there.";
            Changed?.Invoke();
        }
        return ok ? parameter : null;
    }

    /// <summary>
    /// What holds the offset copies: which need a distance to their original, which lines needn't be kept parallel, and
    /// which joints needn't be kept tangent. Along a run of smooth joints one distance sets the others, and where such a
    /// run closes on itself one more condition is implied; stating them anyway would make the sketch redundant.
    /// </summary>
    private static (HashSet<string> Distance, HashSet<string> Implied, HashSet<int> Loose) OffsetConditions(
        List<string> ids, Dictionary<string, SketchCurve> curves, List<(string A, string B, bool Tangent)> joints)
    {
        var run = ids.ToDictionary(id => id, id => id, StringComparer.Ordinal);
        var implied = new HashSet<string>(StringComparer.Ordinal);
        var loose = new HashSet<int>();
        for (var i = 0; i < joints.Count; i++)
        {
            if (!joints[i].Tangent)
            {
                continue;
            }
            var (a, b) = (EntityOf(joints[i].A), EntityOf(joints[i].B));
            var (from, to) = (run[a], run[b]);
            if (from != to)
            {
                foreach (var id in ids.Where(id => run[id] == from))
                {
                    run[id] = to;
                }
            }
            else if ((curves[a] is LineCurve ? a : curves[b] is LineCurve ? b : null) is { } line)
            {
                implied.Add(line);
            }
            else
            {
                loose.Add(i);
            }
        }
        // A line's distance reads better than an arc's.
        var distance = ids.GroupBy(id => run[id]).Select(g => g.FirstOrDefault(id => curves[id] is LineCurve && !implied.Contains(id)) ?? g.First());
        return (distance.ToHashSet(StringComparer.Ordinal), implied, loose);
    }

    private static SketchCurve WithEnd(SketchCurve curve, string role, Vec2 p) => (curve, role) switch
    {
        (LineCurve l, "start") => l with { Start = p },
        (LineCurve l, _) => l with { End = p },
        (ArcCurve a, "start") => a with { StartAngle = AngleOf(a.Center, p) },
        (ArcCurve a, _) => a with { EndAngle = AngleOf(a.Center, p) },
        _ => curve,
    };

    private static Vec2 End(SketchCurve curve, bool start) => curve switch
    {
        LineCurve l => start ? l.Start : l.End,
        ArcCurve a => start ? a.Start : a.End,
        _ => Vec2.Zero,
    };

    private static bool IsTangentJoint(SketchCurve a, SketchCurve b)
    {
        static Vec2 Direction(SketchCurve c, Vec2 at) => c switch
        {
            LineCurve l => Normalized(l.End - l.Start),
            ArcCurve a => Perpendicular(Normalized(at - a.Center)),
            _ => new Vec2(1, 0),
        };
        var at = new[] { End(a, true), End(a, false) }.MinBy(p => Math.Min((p - End(b, true)).Length, (p - End(b, false)).Length));
        var cross = Direction(a, at).X * Direction(b, at).Y - Direction(a, at).Y * Direction(b, at).X;
        return Math.Abs(cross) < 1e-6;
    }

    /// <summary>Groups lines/arcs into chains joined end to end, each oriented from one end to the other.</summary>
    private static List<(List<(string Id, bool Reversed)> Chain, bool Closed)> Chains(List<string> ids, Dictionary<string, SketchCurve> curves)
    {
        static bool Near(Vec2 a, Vec2 b) => (a - b).Length < 1e-6;
        int Touching(Vec2 p, string except) => ids.Count(o => o != except && (Near(End(curves[o], true), p) || Near(End(curves[o], false), p)));
        var unused = ids.ToHashSet(StringComparer.Ordinal);
        var result = new List<(List<(string, bool)>, bool)>();
        while (unused.Count > 0)
        {
            // Start at a free end if the chain has one.
            var first = unused.FirstOrDefault(id => Touching(End(curves[id], true), id) == 0 || Touching(End(curves[id], false), id) == 0) ?? unused.First();
            var reversed = Touching(End(curves[first], true), first) != 0 && Touching(End(curves[first], false), first) == 0;
            var chain = new List<(string, bool)> { (first, reversed) };
            unused.Remove(first);
            var exit = End(curves[first], reversed);
            while (unused.FirstOrDefault(id => Near(End(curves[id], true), exit) || Near(End(curves[id], false), exit)) is { } next)
            {
                var rev = !Near(End(curves[next], true), exit);
                chain.Add((next, rev));
                unused.Remove(next);
                exit = End(curves[next], rev);
            }
            var closed = chain.Count > 1 && Near(exit, End(curves[first], !reversed));
            result.Add((chain, closed));
        }
        return result;
    }

    /// <summary>Changes a parameter's expression (e.g. an offset distance) if the sketch still solves.</summary>
    public bool SetParameter(string name, string expression)
    {
        var text = expression.Trim();
        ParameterValues values;
        try
        {
            var parameters = _document.Parameters.Select(p => p.Name == name ? new Parameter { Name = p.Name, Expression = text, Comment = p.Comment } : p).ToList();
            values = ParameterEvaluator.Evaluate(parameters);
        }
        catch (ExpressionException e)
        {
            Message = $"'{text}': {e.Message}";
            Changed?.Invoke();
            return false;
        }
        // The dimensions that use the parameter, directly or through other parameters.
        var affected = new HashSet<string>(StringComparer.Ordinal) { name };
        while (_document.Parameters.FirstOrDefault(p => !affected.Contains(p.Name) && p.Expression.Dependencies.Overlaps(affected)) is { } dependent)
        {
            affected.Add(dependent.Name);
        }
        var changed = Feature.Constraints.OfType<SketchDimension>()
            .Where(d => d.Value.Dependencies.Overlaps(affected))
            .Select(d => d.Id)
            .ToHashSet(StringComparer.Ordinal);
        // Start from the geometry as shown; parametric entities start where the new values put them.
        var start = Feature.Entities.Select(e => !IsParametric(e) && Solution.Curves.TryGetValue(e.Id, out var c) ? SketchEntity.FromCurve(e, c) : e).ToList();
        var solution = SolveSettled(start, Feature.Constraints, values, changed);
        if (!solution.Succeeded)
        {
            Message = $"{name} = {text}: the sketch can't be solved that way.";
            Changed?.Invoke();
            return false;
        }
        var before = Solution;
        _commit($"{name} = {text}", () =>
        {
            _document.SetParameter(name, text);
            StoreMoved(Feature, before, solution, values);
        });
        Message = null;
        Refresh();
        return true;
    }

    // ---------------------------------------------------------------- mirror

    /// <summary>Mirrors the selected geometry about the selected axis or construction line (symmetric copies).</summary>
    public bool Mirror()
    {
        if (MirrorPlan() is not { } plan)
        {
            Message = "Mirror: select the geometry and one construction line or axis to mirror about.";
            Changed?.Invoke();
            return false;
        }
        return MirrorAbout(plan.About, plan.Originals);
    }

    /// <summary>The mirror line and the geometry to mirror, from the selection (null if it has no single mirror line).</summary>
    private (string About, List<string> Originals)? MirrorPlan()
    {
        var curves = Selected(SketchItemKind.Curve).Select(s => s.Ref).ToList();
        var mirrorLines = curves.Where(c => c is "x-axis" or "y-axis" || (IsConstruction(c) && Solution.Curves.GetValueOrDefault(c) is LineCurve)).ToList();
        var about = mirrorLines.FirstOrDefault(c => c is "x-axis" or "y-axis") ?? (mirrorLines.Count == 1 ? mirrorLines[0] : null);
        var originals = MirrorOriginals(about);
        return about is null || originals.Count == 0 ? null : (about, originals);
    }

    private List<string> MirrorOriginals(string? about) =>
        Selected(SketchItemKind.Curve).Select(s => s.Ref).Where(c => c != about && Solution.Curves.ContainsKey(c))
            .Concat(Selected(SketchItemKind.Point).Select(s => s.Ref).Where(r => Solution.Curves.GetValueOrDefault(r) is PointCurve))
            .Distinct()
            .ToList();

    /// <summary>Whether the Mirror tool has its geometry and waits for the line to mirror about.</summary>
    public bool MirrorPickingLine { get; private set; }

    /// <summary>
    /// The Mirror button: mirrors at once when the selection has the geometry and one mirror
    /// line; otherwise starts the Mirror tool (click the geometry, Enter, click the mirror line).
    /// </summary>
    public void BeginMirror()
    {
        if (MirrorPlan() is { } plan)
        {
            if (MirrorAbout(plan.About, plan.Originals))
            {
                _selection.Clear();
                Changed?.Invoke();
            }
            return;
        }
        var keep = _selection.Where(i => i.Kind != SketchItemKind.Constraint && i.Ref is not ("origin" or "x-axis" or "y-axis")).ToList();
        Tool = SketchTool.Mirror;
        _selection.Clear();
        _selection.UnionWith(keep);
        MirrorPickingLine = _selection.Count > 0;
        Message = Hint;
        Changed?.Invoke();
    }

    /// <summary>Enter in the Mirror tool: done picking geometry, now the mirror line.</summary>
    public void MirrorNext()
    {
        if (MirrorOriginals(null).Count == 0)
        {
            Message = "Mirror: click the geometry to mirror first.";
        }
        else
        {
            MirrorPickingLine = true;
            Message = Hint;
        }
        Changed?.Invoke();
    }

    private void MirrorClick()
    {
        if (ClickedItem() is not { } item || item.Ref == "origin")
        {
            return;
        }
        // An axis can only be the mirror line; so can any line once the geometry is picked.
        if (MirrorPickingLine || item.Ref is "x-axis" or "y-axis")
        {
            if (item.Kind != SketchItemKind.Curve || CurveOf(item.Ref) is not LineCurve)
            {
                Message = "Mirror: click a line or an axis to mirror about.";
                Changed?.Invoke();
                return;
            }
            var originals = MirrorOriginals(item.Ref);
            if (originals.Count == 0)
            {
                Message = "Mirror: click the geometry to mirror first.";
                Changed?.Invoke();
                return;
            }
            if (MirrorAbout(item.Ref, originals))
            {
                _selection.Clear();
                MirrorPickingLine = false;
                Message = "Mirrored. Click more geometry to mirror, or Esc.";
                Changed?.Invoke();
            }
            return;
        }
        if (!_selection.Remove(item))
        {
            _selection.Add(item);
        }
        Message = Hint;
        Changed?.Invoke();
    }

    private bool MirrorAbout(string about, List<string> originals)
    {
        if (CurveOf(about) is not LineCurve axis)
        {
            return false;
        }
        Vec2 R(Vec2 p) => Reflect(p, axis.Start, axis.End);
        bool OnAxis(Vec2 p) => (ClosestOnLine(axis.Start, axis.End, p) - p).Length < 1e-9 * Math.Max(1, p.Length);

        return Change("Mirror", (f, entities, constraints) =>
        {
            foreach (var id in originals)
            {
                var copy = f.NewEntityId();
                var curve = Solution.Curves[id];
                // Pairs of (original point, mirrored point).
                var pairs = new List<(string Original, string Mirrored, Vec2 Position)>();
                SketchCurve mirrored;
                switch (curve)
                {
                    case LineCurve l:
                        mirrored = new LineCurve(R(l.Start), R(l.End));
                        pairs.Add(($"{id}.start", $"{copy}.start", l.Start));
                        pairs.Add(($"{id}.end", $"{copy}.end", l.End));
                        break;
                    case CircleCurve c:
                        mirrored = c with { Center = R(c.Center) };
                        pairs.Add(($"{id}.center", $"{copy}.center", c.Center));
                        constraints.Add(new EqualConstraint { Id = f.NewConstraintId(), A = id, B = copy });
                        break;
                    case ArcCurve a:
                        // Mirroring reverses the direction: the image of the end is the new start.
                        var center = R(a.Center);
                        var (s, e) = (R(a.End), R(a.Start));
                        var a0 = AngleOf(center, s);
                        mirrored = new ArcCurve(center, a.Radius, a0, a0 + Normalize(AngleOf(center, e) - a0));
                        pairs.Add(($"{id}.center", $"{copy}.center", a.Center));
                        pairs.Add(($"{id}.end", $"{copy}.start", a.End));
                        pairs.Add(($"{id}.start", $"{copy}.end", a.Start));
                        break;
                    case PointCurve p:
                        mirrored = new PointCurve(R(p.Position));
                        pairs.Add((id, copy, p.Position));
                        break;
                    default:
                        continue;
                }
                entities.Add(EntityFor(copy, mirrored, IsConstruction(id)));
                foreach (var (original, image, position) in pairs)
                {
                    constraints.Add(OnAxis(position)
                        ? new CoincidentConstraint { Id = f.NewConstraintId(), A = image, B = original }
                        : new SymmetricConstraint { Id = f.NewConstraintId(), A = original, B = image, About = about });
                }
            }
        });
    }

    // ---------------------------------------------------------------- project

    /// <summary>Adds geometry projected from the model (already in sketch coordinates), fixed in place.</summary>
    public bool Project(IReadOnlyList<SketchCurve> curves)
    {
        if (curves.Count == 0)
        {
            Message = "Project: nothing to project there.";
            Changed?.Invoke();
            return false;
        }
        return Change("Project", (f, entities, constraints) =>
        {
            foreach (var curve in curves)
            {
                var id = f.NewEntityId();
                entities.Add(EntityFor(id, curve, construction: false));
                constraints.Add(new FixConstraint { Id = f.NewConstraintId(), Target = id });
            }
        });
    }
}
