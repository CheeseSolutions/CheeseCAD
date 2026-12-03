using System.Globalization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model;

/// <summary>Something to measure: a whole body, or one face, edge or vertex of it.</summary>
public sealed record MeasureTarget(Body Body, TopologyKind Kind, int Index = 0)
{
    public static MeasureTarget Whole(Body body) => new(body, TopologyKind.Solid, -1);

    internal Shape Shape => Index < 0 ? Body.Shape : Body.Shape.SubShape(Kind, Index);

    /// <summary>The centre of a circular edge or a cylinder face (for centre-to-centre distances).</summary>
    internal Vec3? Center => Kind switch
    {
        TopologyKind.Edge when Body.Edges[Index].Type == CurveType.Circle => Body.Edges[Index].Center,
        TopologyKind.Face when Body.Faces[Index].Type == SurfaceType.Cylinder => Body.Faces[Index].Origin,
        _ => null,
    };

    /// <summary>True when <see cref="Direction"/> is a plane's normal (rather than a line or axis direction).</summary>
    internal bool IsNormal => Kind == TopologyKind.Face && Body.Faces[Index].Type == SurfaceType.Plane;

    /// <summary>A direction to measure angles against: plane normal, line direction, cylinder axis.</summary>
    internal Vec3? Direction => Kind switch
    {
        TopologyKind.Face when Body.Faces[Index].Type == SurfaceType.Plane => Body.Faces[Index].Normal,
        TopologyKind.Face when Body.Faces[Index].Type == SurfaceType.Cylinder => Body.Faces[Index].Axis,
        TopologyKind.Edge when Body.Edges[Index].Type == CurveType.Line => Body.Edges[Index].Direction,
        TopologyKind.Edge when Body.Edges[Index].Type == CurveType.Circle => Body.Edges[Index].Direction,
        _ => null,
    };
}

/// <summary>What a measure line is: the measurement itself, its X/Y/Z legs, or a guide (box edges, axes).</summary>
public enum MeasureLineKind
{
    Main,
    X,
    Y,
    Z,
    Guide,
}

/// <summary>A line to draw for a measurement (A == B: just a label at a point), with an optional label.</summary>
public sealed record MeasureGraphic(Vec3 A, Vec3 B, string? Label, MeasureLineKind Kind = MeasureLineKind.Main);

/// <summary>Measurements of one or two targets, as labelled values (mm, mm², mm³, degrees).</summary>
public static class Measure
{
    public static IReadOnlyList<(string Label, string Value)> Of(IReadOnlyList<MeasureTarget> targets) => targets.Count switch
    {
        0 => [],
        1 => Single(targets[0]),
        2 => Between(targets[0], targets[1]),
        _ => [("Selected", $"{targets.Count} items (measure takes one or two)")],
    };

    /// <summary>Lines and labels showing the measurements in the view.</summary>
    public static IReadOnlyList<MeasureGraphic> Graphics(IReadOnlyList<MeasureTarget> targets) => targets.Count switch
    {
        1 => SingleGraphics(targets[0]),
        2 => BetweenGraphics(targets[0], targets[1]),
        _ => [],
    };

    private static IReadOnlyList<MeasureGraphic> SingleGraphics(MeasureTarget t)
    {
        switch (t.Kind)
        {
            case TopologyKind.Face:
                var face = t.Body.Faces[t.Index];
                return face.Type == SurfaceType.Cylinder
                    ? [new(face.Center, face.Center, $"⌀{Mm(2 * face.Radius)} mm · {Mm(face.Area)} mm²")]
                    : [new(face.Center, face.Center, $"{Mm(face.Area)} mm²")];
            case TopologyKind.Edge:
                var edge = t.Body.Edges[t.Index];
                if (edge.Type == CurveType.Circle)
                {
                    // A diameter across the circle, perpendicular to its axis.
                    var axis = edge.Direction.Normalized();
                    var across = Vec3.Cross(axis, Vec3.AreParallel(axis, Vec3.UnitX, 1e-3) ? Vec3.UnitY : Vec3.UnitX).Normalized() * edge.Radius;
                    return [new(edge.Center - across, edge.Center + across, $"⌀{Mm(2 * edge.Radius)} mm")];
                }
                return edge.Type == CurveType.Line
                    ? [new(edge.Start, edge.End, $"{Mm(edge.Length)} mm")]
                    : [new(edge.Middle, edge.Middle, $"{Mm(edge.Length)} mm")];
            case TopologyKind.Vertex:
                var v = t.Body.Shape.Vertices()[t.Index];
                return [new(v, v, Point(v))];
            default:
                // The bounding box: its edges, with the three sizes on the edges from the low corner.
                var box = t.Body.Shape.Bounds;
                var (lo, hi) = (box.Min, box.Max);
                var size = box.Size;
                var lines = new List<MeasureGraphic>
                {
                    new(lo, new Vec3(hi.X, lo.Y, lo.Z), $"{Mm(size.X)} mm", MeasureLineKind.X),
                    new(lo, new Vec3(lo.X, hi.Y, lo.Z), $"{Mm(size.Y)} mm", MeasureLineKind.Y),
                    new(lo, new Vec3(lo.X, lo.Y, hi.Z), $"{Mm(size.Z)} mm", MeasureLineKind.Z),
                };
                Vec3 C(int i) => new((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z);
                for (var i = 0; i < 8; i++)
                {
                    foreach (var bit in new[] { 1, 2, 4 })
                    {
                        if ((i & bit) == 0 && i != 0)
                        {
                            lines.Add(new(C(i), C(i | bit), null, MeasureLineKind.Guide));
                        }
                    }
                }
                return lines;
        }
    }

    private static IReadOnlyList<MeasureGraphic> BetweenGraphics(MeasureTarget a, MeasureTarget b)
    {
        var lines = new List<MeasureGraphic>();
        var (distance, pa, pb) = a.Shape.DistanceTo(b.Shape);
        var d = pb - pa;
        lines.Add(new(pa, pb, $"{Mm(distance)} mm"));
        // The X, Y and Z legs, when the distance isn't along one axis already.
        var legs = new[] { Math.Abs(d.X), Math.Abs(d.Y), Math.Abs(d.Z) }.Count(x => x > 1e-6 * Math.Max(1, distance));
        if (legs > 1)
        {
            var (px, py) = (pa + new Vec3(d.X, 0, 0), pa + new Vec3(d.X, d.Y, 0));
            if (Math.Abs(d.X) > 1e-9)
            {
                lines.Add(new(pa, px, $"X {Mm(Math.Abs(d.X))}", MeasureLineKind.X));
            }
            if (Math.Abs(d.Y) > 1e-9)
            {
                lines.Add(new(px, py, $"Y {Mm(Math.Abs(d.Y))}", MeasureLineKind.Y));
            }
            if (Math.Abs(d.Z) > 1e-9)
            {
                lines.Add(new(py, pb, $"Z {Mm(Math.Abs(d.Z))}", MeasureLineKind.Z));
            }
        }
        if (a.Center is { } ca && b.Center is { } cb)
        {
            var between = cb - ca;
            if (a.Direction is { } axisA && b.Direction is { } axisB && Vec3.AreParallel(axisA, axisB))
            {
                var axis = axisA.Normalized();
                var foot = ca + axis * Vec3.Dot(between, axis);
                lines.Add(new(foot, cb, $"axes {Mm((cb - foot).Length)} mm", MeasureLineKind.Guide));
            }
            else
            {
                lines.Add(new(ca, cb, $"centres {Mm(between.Length)} mm", MeasureLineKind.Guide));
            }
        }
        return lines;
    }

    private static string Mm(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Point(Vec3 p) => $"({Mm(p.X)}, {Mm(p.Y)}, {Mm(p.Z)})";

    private static IReadOnlyList<(string, string)> Single(MeasureTarget t)
    {
        var lines = new List<(string, string)>();
        switch (t.Kind)
        {
            case TopologyKind.Face:
                var face = t.Body.Faces[t.Index];
                lines.Add(("Face", face.Type.ToString()));
                lines.Add(("Area", $"{Mm(face.Area)} mm²"));
                if (face.Type == SurfaceType.Cylinder)
                {
                    lines.Add(("Diameter", $"{Mm(2 * face.Radius)} mm"));
                }
                if (face.Type == SurfaceType.Plane)
                {
                    lines.Add(("Normal", Point(face.Normal)));
                }
                break;
            case TopologyKind.Edge:
                var edge = t.Body.Edges[t.Index];
                lines.Add(("Edge", edge.Type.ToString()));
                lines.Add(("Length", $"{Mm(edge.Length)} mm"));
                if (edge.Type == CurveType.Circle)
                {
                    lines.Add(("Diameter", $"{Mm(2 * edge.Radius)} mm"));
                    lines.Add(("Centre", Point(edge.Center)));
                }
                break;
            case TopologyKind.Vertex:
                var v = t.Body.Shape.Vertices()[t.Index];
                lines.Add(("Vertex", Point(v)));
                break;
            default:
                var size = t.Body.Shape.Bounds.Size;
                lines.Add(("Body", t.Body.Name));
                lines.Add(("Volume", $"{Mm(t.Body.Shape.Volume)} mm³"));
                lines.Add(("Area", $"{Mm(t.Body.Shape.Area)} mm²"));
                lines.Add(("Size", $"{Mm(size.X)} × {Mm(size.Y)} × {Mm(size.Z)} mm"));
                break;
        }
        return lines;
    }

    private static IReadOnlyList<(string, string)> Between(MeasureTarget a, MeasureTarget b)
    {
        var lines = new List<(string, string)>();
        var (distance, pa, pb) = a.Shape.DistanceTo(b.Shape);
        var d = pb - pa;
        lines.Add(("Distance", $"{Mm(distance)} mm"));
        if (distance > 1e-9)
        {
            lines.Add(("ΔX ΔY ΔZ", $"{Mm(Math.Abs(d.X))}, {Mm(Math.Abs(d.Y))}, {Mm(Math.Abs(d.Z))} mm"));
        }
        if (a.Center is { } ca && b.Center is { } cb)
        {
            var between = cb - ca;
            if (a.Direction is { } axisA && b.Direction is { } axisB && Vec3.AreParallel(axisA, axisB))
            {
                // Parallel holes/bosses: the distance between their axes, whatever their depth.
                var axis = axisA.Normalized();
                lines.Add(("Axis to axis", $"{Mm((between - axis * Vec3.Dot(between, axis)).Length)} mm"));
            }
            else
            {
                lines.Add(("Centre to centre", $"{Mm(between.Length)} mm"));
            }
        }
        if (a.Direction is { } da && b.Direction is { } db)
        {
            var cos = Math.Abs(Vec3.Dot(da.Normalized(), db.Normalized()));
            var angle = Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI;
            // A face normal against a line direction: report the angle to the face itself.
            var mixed = a.IsNormal != b.IsNormal;
            lines.Add(("Angle", $"{Mm(mixed ? 90 - angle : angle)}°"));
        }
        return lines;
    }
}
