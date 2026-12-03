using System.Text.Json.Serialization;
using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Model.Sketching;

/// <summary>
/// A curve in a sketch, defined in sketch (plane) coordinates by expressions. In M1
/// geometry is fixed by its expressions; M2 adds constraints solved by PlaneGCS.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SketchLine), "line")]
[JsonDerivedType(typeof(SketchCircle), "circle")]
[JsonDerivedType(typeof(SketchArc), "arc")]
public abstract record SketchEntity
{
    /// <summary>Unique within the sketch, e.g. <c>e3</c>. Used by references (side faces of extrusions).</summary>
    public required string Id { get; init; }

    /// <summary>Construction geometry is ignored by profiles but can serve as an axis.</summary>
    public bool Construction { get; init; }

    internal abstract SketchCurve Evaluate(ParameterValues values);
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
