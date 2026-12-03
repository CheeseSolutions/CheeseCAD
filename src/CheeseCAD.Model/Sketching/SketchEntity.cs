using System.Text.Json.Serialization;
using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Model.Sketching;

/// <summary>
/// A curve or point in a sketch, defined in sketch (plane) coordinates by expressions.
/// Without constraints the expressions fix the geometry. With constraints they are the
/// solver's starting position: geometry the constraints don't determine stays where
/// the expressions put it, everything else moves to satisfy the constraints.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SketchLine), "line")]
[JsonDerivedType(typeof(SketchCircle), "circle")]
[JsonDerivedType(typeof(SketchArc), "arc")]
[JsonDerivedType(typeof(SketchPoint), "point")]
public abstract record SketchEntity
{
    /// <summary>Unique within the sketch, e.g. <c>e3</c>. Used by references (side faces of extrusions).</summary>
    public required string Id { get; init; }

    /// <summary>Construction geometry is ignored by profiles but can serve as an axis.</summary>
    public bool Construction { get; init; }

    internal abstract SketchCurve Evaluate(ParameterValues values);

    /// <summary>The same entity placed at already-solved geometry (plain numbers).</summary>
    internal static SketchEntity FromCurve(SketchEntity original, SketchCurve curve) => curve switch
    {
        LineCurve l => new SketchLine { Id = original.Id, Construction = original.Construction, Start = (l.Start.X, l.Start.Y), End = (l.End.X, l.End.Y) },
        CircleCurve c => new SketchCircle { Id = original.Id, Construction = original.Construction, Center = (c.Center.X, c.Center.Y), Radius = c.Radius },
        ArcCurve a => new SketchArc
        {
            Id = original.Id,
            Construction = original.Construction,
            Center = (a.Center.X, a.Center.Y),
            Radius = a.Radius,
            StartAngle = a.StartAngle * 180 / Math.PI,
            EndAngle = a.EndAngle * 180 / Math.PI,
        },
        PointCurve p => new SketchPoint { Id = original.Id, Construction = original.Construction, Position = (p.Position.X, p.Position.Y) },
        _ => throw new ArgumentOutOfRangeException(nameof(curve)),
    };
}

/// <summary>A sketch point, e.g. a hole centre. Never part of a profile.</summary>
public sealed record SketchPoint : SketchEntity
{
    public required Expr2 Position { get; init; }

    internal override SketchCurve Evaluate(ParameterValues values) => new PointCurve(values.Point(Position));
}

public sealed record SketchLine : SketchEntity
{
    public required Expr2 Start { get; init; }
    public required Expr2 End { get; init; }

    internal override SketchCurve Evaluate(ParameterValues values) =>
        new LineCurve(values.Point(Start), values.Point(End));
}

public sealed record SketchCircle : SketchEntity
{
    public required Expr2 Center { get; init; }
    public required Expr Radius { get; init; }

    internal override SketchCurve Evaluate(ParameterValues values) =>
        new CircleCurve(values.Point(Center), values.Evaluate(Radius, ValueKind.Length));
}

/// <summary>Arc around <see cref="Center"/>, counter-clockwise from <see cref="StartAngle"/> to <see cref="EndAngle"/>.</summary>
public sealed record SketchArc : SketchEntity
{
    public required Expr2 Center { get; init; }
    public required Expr Radius { get; init; }
    public required Expr StartAngle { get; init; }
    public required Expr EndAngle { get; init; }

    internal override SketchCurve Evaluate(ParameterValues values) =>
        new ArcCurve(values.Point(Center), values.Evaluate(Radius, ValueKind.Length),
            values.Evaluate(StartAngle, ValueKind.Angle), values.Evaluate(EndAngle, ValueKind.Angle));
}

internal static class ParameterValuesExtensions
{
    public static Kernel.Vec2 Point(this ParameterValues values, Expr2 p) =>
        new(values.Evaluate(p.X, ValueKind.Length), values.Evaluate(p.Y, ValueKind.Length));
}
