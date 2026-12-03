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
