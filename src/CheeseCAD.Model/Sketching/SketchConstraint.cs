using System.Text.Json.Serialization;
using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Model.Sketching;

/// <summary>
/// A geometric constraint or dimension between sketch entities.
/// </summary>
/// <remarks>
/// <para>Points are referenced as <c>e3.start</c>, <c>e3.end</c>, <c>e3.center</c>
/// (entity id plus role), <c>e7</c> for a sketch point, or <c>origin</c>.</para>
/// <para>Curves are referenced by entity id (<c>e3</c>) or as <c>x-axis</c> / <c>y-axis</c>.</para>
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CoincidentConstraint), "coincident")]
[JsonDerivedType(typeof(ConcentricConstraint), "concentric")]
[JsonDerivedType(typeof(PointOnConstraint), "pointOn")]
[JsonDerivedType(typeof(HorizontalConstraint), "horizontal")]
[JsonDerivedType(typeof(VerticalConstraint), "vertical")]
[JsonDerivedType(typeof(ParallelConstraint), "parallel")]
[JsonDerivedType(typeof(PerpendicularConstraint), "perpendicular")]
[JsonDerivedType(typeof(TangentConstraint), "tangent")]
[JsonDerivedType(typeof(EqualConstraint), "equal")]
[JsonDerivedType(typeof(MidpointConstraint), "midpoint")]
[JsonDerivedType(typeof(SymmetricConstraint), "symmetric")]
[JsonDerivedType(typeof(FixConstraint), "fix")]
[JsonDerivedType(typeof(DistanceDimension), "distance")]
[JsonDerivedType(typeof(HorizontalDistanceDimension), "horizontalDistance")]
[JsonDerivedType(typeof(VerticalDistanceDimension), "verticalDistance")]
[JsonDerivedType(typeof(RadiusDimension), "radius")]
[JsonDerivedType(typeof(DiameterDimension), "diameter")]
[JsonDerivedType(typeof(AngleDimension), "angle")]
public abstract record SketchConstraint
{
    /// <summary>Unique within the sketch, e.g. <c>c4</c>. Used in conflict reports.</summary>
    public required string Id { get; init; }

    /// <summary>What a person would call it in a message: <c>distance treeInner (c64)</c>, <c>parallel (c3)</c>.</summary>
    public string Describe()
    {
        var kind = GetType().Name.Replace("Constraint", "").Replace("Dimension", "");
        kind = string.Concat(kind.Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + char.ToLowerInvariant(ch) : char.ToLowerInvariant(ch).ToString()));
        return this is SketchDimension d ? $"{kind} {d.Value.Text} ({Id})" : $"{kind} ({Id})";
    }

    /// <summary>The constraints <paramref name="ids"/> of <paramref name="constraints"/>, described and joined for a message.</summary>
    public static string Describe(IEnumerable<SketchConstraint> constraints, IEnumerable<string> ids)
    {
        var byId = constraints.ToDictionary(c => c.Id, StringComparer.Ordinal);
        return string.Join(", ", ids.Select(id => byId.TryGetValue(id, out var c) ? c.Describe() : id));
    }
}

/// <summary>A constraint with a value (a dimension), which can be an expression over parameters.</summary>
public abstract record SketchDimension : SketchConstraint
{
    public required Expr Value { get; init; }

    /// <summary>Where the user put the label: an offset (sketch mm) from the dimension's base point. Null: automatic.</summary>
    public LabelPosition? Label { get; init; }
}

/// <summary>A dimension label's offset from the dimension's base point (midpoint, centre or vertex).</summary>
public sealed record LabelPosition(double X, double Y);

/// <summary>Two points at the same place.</summary>
public sealed record CoincidentConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
}

/// <summary>Two circles/arcs share a centre.</summary>
public sealed record ConcentricConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
}

/// <summary>A point lies on a curve (on the infinite line for lines, on the full circle for arcs).</summary>
public sealed record PointOnConstraint : SketchConstraint
{
    public required string Point { get; init; }
    public required string Curve { get; init; }
}

/// <summary>A line is horizontal, or (with <see cref="B"/>) two points are level.</summary>
public sealed record HorizontalConstraint : SketchConstraint
{
    /// <summary>A line, or a point when <see cref="B"/> is set.</summary>
    public required string A { get; init; }
    public string? B { get; init; }
}

/// <summary>A line is vertical, or (with <see cref="B"/>) two points are above each other.</summary>
public sealed record VerticalConstraint : SketchConstraint
{
    public required string A { get; init; }
    public string? B { get; init; }
}

public sealed record ParallelConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
}

public sealed record PerpendicularConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
}

/// <summary>
/// Tangency between a line and a circle/arc or two circles/arcs. When the two curves
/// share an end point (via a coincident constraint), they're tangent at that point.
/// </summary>
public sealed record TangentConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
}

/// <summary>Equal length (lines) or equal radius (circles/arcs).</summary>
public sealed record EqualConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
}

public sealed record MidpointConstraint : SketchConstraint
{
    public required string Point { get; init; }
    public required string Line { get; init; }
}

/// <summary>
/// Points <see cref="A"/> and <see cref="B"/> mirror each other about a line or a point; or lines <see cref="A"/> and
/// <see cref="B"/> mirror each other about a line, as infinite lines (their end points stay free to slide along them).
/// </summary>
public sealed record SymmetricConstraint : SketchConstraint
{
    public required string A { get; init; }
    public required string B { get; init; }
    public required string About { get; init; }
}

/// <summary>Locks a point, or every point (and the radius) of an entity, where it is.</summary>
public sealed record FixConstraint : SketchConstraint
{
    public required string Target { get; init; }
}

/// <summary>
/// Distance between two points, from a point (<see cref="A"/>) to a line (<see cref="B"/>), or between two concentric
/// circles/arcs (the difference of their radii; which one is larger is kept from the current geometry).
/// </summary>
public sealed record DistanceDimension : SketchDimension
{
    public required string A { get; init; }
    public required string B { get; init; }
}

/// <summary>Horizontal distance between two points (the side is kept from the current geometry).</summary>
public sealed record HorizontalDistanceDimension : SketchDimension
{
    public required string A { get; init; }
    public required string B { get; init; }
}

/// <summary>Vertical distance between two points (the side is kept from the current geometry).</summary>
public sealed record VerticalDistanceDimension : SketchDimension
{
    public required string A { get; init; }
    public required string B { get; init; }
}

public sealed record RadiusDimension : SketchDimension
{
    public required string Curve { get; init; }
}

public sealed record DiameterDimension : SketchDimension
{
    public required string Curve { get; init; }
}

/// <summary>Angle between two lines (the side is kept from the current geometry).</summary>
public sealed record AngleDimension : SketchDimension
{
    public required string A { get; init; }
    public required string B { get; init; }
}
