using CheeseCAD.Kernel;

namespace CheeseCAD.Model.Sketching.Editing;

/// <summary>2D helpers over solved sketch geometry.</summary>
internal static class SketchGeometry
{
    public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

    public static Vec2 Normalized(Vec2 v) => v.Length < 1e-12 ? new Vec2(1, 0) : v * (1 / v.Length);

    public static Vec2 Perpendicular(Vec2 v) => new(-v.Y, v.X);

    public static Vec2 Polar(double angle) => new(Math.Cos(angle), Math.Sin(angle));

    public static Vec2 ClosestOnSegment(Vec2 a, Vec2 b, Vec2 p)
    {
        var d = b - a;
        var t = d.Length < 1e-12 ? 0 : Math.Clamp(Dot(p - a, d) / Dot(d, d), 0, 1);
        return a + d * t;
    }

    public static Vec2 ClosestOnLine(Vec2 a, Vec2 b, Vec2 p)
    {
        var d = b - a;
        var t = d.Length < 1e-12 ? 0 : Dot(p - a, d) / Dot(d, d);
        return a + d * t;
    }

    /// <summary>Is <paramref name="angle"/> inside the counter-clockwise sweep from start to end?</summary>
    public static bool InSweep(double angle, double start, double end)
    {
        var sweep = Normalize(end - start);
        return Normalize(angle - start) <= sweep + 1e-12;
    }

    public static double Normalize(double angle)
    {
        var a = angle % (2 * Math.PI);
        return a < 0 ? a + 2 * Math.PI : a;
    }

    /// <summary>The point of a curve closest to <paramref name="p"/> (infinite for the sketch axes).</summary>
    public static Vec2 Closest(SketchCurve curve, Vec2 p, bool infinite = false) => curve switch
    {
        LineCurve l => infinite ? ClosestOnLine(l.Start, l.End, p) : ClosestOnSegment(l.Start, l.End, p),
        CircleCurve c => c.Center + Normalized(p - c.Center) * c.Radius,
        ArcCurve a => InSweep(Math.Atan2(p.Y - a.Center.Y, p.X - a.Center.X), a.StartAngle, a.EndAngle)
            ? a.Center + Normalized(p - a.Center) * a.Radius
            : ((a.Start - p).Length < (a.End - p).Length ? a.Start : a.End),
        PointCurve pt => pt.Position,
        _ => p,
    };

    /// <summary>A sample of points along the curve, for box selection.</summary>
    public static IEnumerable<Vec2> Samples(SketchCurve curve, int count = 24) => curve switch
    {
        LineCurve l => Enumerable.Range(0, count + 1).Select(i => l.Start + (l.End - l.Start) * (i / (double)count)),
        CircleCurve c => Enumerable.Range(0, count).Select(i => c.Center + Polar(2 * Math.PI * i / count) * c.Radius),
        ArcCurve a => Enumerable.Range(0, count + 1).Select(i => a.Center + Polar(a.StartAngle + Normalize(a.EndAngle - a.StartAngle) * i / count) * a.Radius),
        PointCurve p => [p.Position],
        _ => [],
    };

    /// <summary>Named points of an entity, as (role, position); role "" for a sketch point.</summary>
    public static IEnumerable<(string Role, Vec2 Position)> Points(SketchCurve curve) => curve switch
    {
        LineCurve l => [("start", l.Start), ("end", l.End)],
        CircleCurve c => [("center", c.Center)],
        ArcCurve a => [("center", a.Center), ("start", a.Start), ("end", a.End)],
        PointCurve p => [("", p.Position)],
        _ => [],
    };

    /// <summary>Where a label for the curve goes, and the direction away from it.</summary>
    public static (Vec2 Position, Vec2 Outward, Vec2 Along) LabelSpot(SketchCurve curve) => curve switch
    {
        LineCurve l => ((l.Start + l.End) * 0.5, Perpendicular(Normalized(l.End - l.Start)), Normalized(l.End - l.Start)),
        CircleCurve c => (c.Center + Polar(Math.PI / 4) * c.Radius, Polar(Math.PI / 4), Polar(3 * Math.PI / 4)),
        ArcCurve a => MidOfArc(a),
        PointCurve p => (p.Position, new Vec2(0.7, 0.7), new Vec2(1, 0)),
        _ => (Vec2.Zero, new Vec2(0, 1), new Vec2(1, 0)),
    };

    private static (Vec2, Vec2, Vec2) MidOfArc(ArcCurve a)
    {
        var mid = a.StartAngle + Normalize(a.EndAngle - a.StartAngle) / 2;
        return (a.Center + Polar(mid) * a.Radius, Polar(mid), Perpendicular(Polar(mid)));
    }
}
