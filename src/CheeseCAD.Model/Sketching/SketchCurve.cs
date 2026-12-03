using CheeseCAD.Kernel;

namespace CheeseCAD.Model.Sketching;

/// <summary>Evaluated sketch geometry in plane coordinates.</summary>
public abstract record SketchCurve
{
    public abstract Shape ToEdge(Plane3 plane);
}

public sealed record LineCurve(Vec2 Start, Vec2 End) : SketchCurve
{
    public override Shape ToEdge(Plane3 plane)
    {
        if ((End - Start).Length < 1e-9)
        {
            throw new ModelException($"Line from {Start} to {End} has zero length.");
        }
        return Shape.Segment(plane.ToWorld(Start), plane.ToWorld(End));
    }
}

public sealed record PointCurve(Vec2 Position) : SketchCurve
{
    public override Shape ToEdge(Plane3 plane) => throw new ModelException("A sketch point has no edge.");
}

public sealed record CircleCurve(Vec2 Center, double Radius) : SketchCurve
{
    public override Shape ToEdge(Plane3 plane)
    {
        if (Radius <= 0)
        {
            throw new ModelException($"Circle at {Center} must have a positive radius.");
        }
        return Shape.Circle(plane.ToWorld(Center), plane.Normal, Radius);
    }
}

public sealed record ArcCurve(Vec2 Center, double Radius, double StartAngle, double EndAngle) : SketchCurve
{
    public Vec2 Start => Center + new Vec2(Math.Cos(StartAngle), Math.Sin(StartAngle)) * Radius;
    public Vec2 End => Center + new Vec2(Math.Cos(EndAngle), Math.Sin(EndAngle)) * Radius;

    public override Shape ToEdge(Plane3 plane)
    {
        if (Radius <= 0)
        {
            throw new ModelException($"Arc at {Center} must have a positive radius.");
        }
        var sweep = EndAngle - StartAngle;
        sweep -= Math.Floor(sweep / (2 * Math.PI)) * 2 * Math.PI;
        if (sweep < 1e-9)
        {
            throw new ModelException($"Arc at {Center} has no sweep (start and end angle are equal).");
        }
        return Shape.Arc(plane.ToWorld(Center), plane.Normal, plane.ToWorld(Start), plane.ToWorld(End));
    }
}
