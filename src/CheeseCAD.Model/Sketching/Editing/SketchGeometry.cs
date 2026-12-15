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

    public static double AngleOf(Vec2 center, Vec2 p) => Math.Atan2(p.Y - center.Y, p.X - center.X);

    /// <summary>Mirror image of <paramref name="p"/> across the line through a and b.</summary>
    public static Vec2 Reflect(Vec2 p, Vec2 a, Vec2 b) => ClosestOnLine(a, b, p) * 2 - p;

    /// <summary>Centre of the circle through three points (null when they're collinear).</summary>
    public static Vec2? Circumcenter(Vec2 a, Vec2 b, Vec2 c)
    {
        var d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-12 * Math.Max(1, (b - a).Length * (c - a).Length))
        {
            return null;
        }
        double Sq(Vec2 v) => v.X * v.X + v.Y * v.Y;
        return new Vec2(
            (Sq(a) * (b.Y - c.Y) + Sq(b) * (c.Y - a.Y) + Sq(c) * (a.Y - b.Y)) / d,
            (Sq(a) * (c.X - b.X) + Sq(b) * (a.X - c.X) + Sq(c) * (b.X - a.X)) / d);
    }

    private static (Vec2 Center, double Radius)? CircleOf(SketchCurve curve) => curve switch
    {
        CircleCurve c => (c.Center, c.Radius),
        ArcCurve a => (a.Center, a.Radius),
        _ => null,
    };

    /// <summary>Is a point (known to lie on the curve's line/circle) within the curve's extent?</summary>
    public static bool WithinExtent(SketchCurve curve, Vec2 p, double tolerance = 1e-9) => curve switch
    {
        LineCurve l => LineParam(l, p) is var t && t >= -tolerance && t <= 1 + tolerance,
        ArcCurve a => InSweep(AngleOf(a.Center, p), a.StartAngle - tolerance, a.EndAngle + tolerance),
        CircleCurve => true,
        _ => false,
    };

    public static double LineParam(LineCurve l, Vec2 p)
    {
        var d = l.End - l.Start;
        return Dot(p - l.Start, d) / Math.Max(Dot(d, d), 1e-300);
    }

    /// <summary>Curves this close count as touching: the solver leaves tangent ones a tiny gap or overlap.</summary>
    public const double TouchTolerance = 1e-5;

    /// <summary>
    /// Where the underlying line/circle of two curves touch without crossing (null when they don't), and how far
    /// along the curves the spot is uncertain: within that distance the two are still <see cref="TouchTolerance"/> apart.
    /// </summary>
    public static (Vec2 Point, double Spread)? Touch(SketchCurve a, SketchCurve b)
    {
        static double Spread(double radius) => 2 * Math.Sqrt(2 * radius * TouchTolerance);
        if ((a as LineCurve ?? b as LineCurve) is { } line)
        {
            if ((CircleOf(a) ?? CircleOf(b)) is not { } circle || (line.End - line.Start).Length < 1e-12)
            {
                return null;
            }
            var foot = ClosestOnLine(line.Start, line.End, circle.Center);
            return Math.Abs((foot - circle.Center).Length - circle.Radius) <= TouchTolerance ? (foot, Spread(circle.Radius)) : null;
        }
        if (CircleOf(a) is not { } c1 || CircleOf(b) is not { } c2)
        {
            return null;
        }
        var d = (c2.Center - c1.Center).Length;
        var (sum, difference) = (c1.Radius + c2.Radius, Math.Abs(c1.Radius - c2.Radius));
        var u = Normalized(c2.Center - c1.Center);
        if (Math.Abs(d - sum) <= TouchTolerance)
        {
            return (c1.Center + u * c1.Radius, Spread(c1.Radius * c2.Radius / sum));
        }
        // Nearly the same circle touches itself everywhere.
        if (difference > 100 * TouchTolerance && Math.Abs(d - difference) <= TouchTolerance)
        {
            return (c1.Center + u * (c1.Radius > c2.Radius ? c1.Radius : -c1.Radius), Spread(c1.Radius * c2.Radius / difference));
        }
        return null;
    }

    /// <summary>Intersections of the underlying line/circle of <paramref name="a"/> with <paramref name="b"/>.</summary>
    public static List<Vec2> CarrierIntersections(SketchCurve a, SketchCurve b)
    {
        if (Touch(a, b) is { } touch)
        {
            return [touch.Point];
        }
        var raw = new List<Vec2>();
        if (a is LineCurve l1 && b is LineCurve l2)
        {
            var (d1, d2) = (l1.End - l1.Start, l2.End - l2.Start);
            var cross = d1.X * d2.Y - d1.Y * d2.X;
            if (Math.Abs(cross) > 1e-12 * d1.Length * d2.Length)
            {
                var w = l2.Start - l1.Start;
                raw.Add(l1.Start + d1 * ((w.X * d2.Y - w.Y * d2.X) / cross));
            }
        }
        else if (a is LineCurve line && CircleOf(b) is { } circle)
        {
            raw.AddRange(LineCircle(line.Start, line.End, circle.Center, circle.Radius));
        }
        else if (b is LineCurve line2 && CircleOf(a) is { } circle2)
        {
            raw.AddRange(LineCircle(line2.Start, line2.End, circle2.Center, circle2.Radius));
        }
        else if (CircleOf(a) is { } c1 && CircleOf(b) is { } c2)
        {
            var d = (c2.Center - c1.Center).Length;
            if (d > 1e-12 && d <= c1.Radius + c2.Radius + 1e-9 && d >= Math.Abs(c1.Radius - c2.Radius) - 1e-9)
            {
                var along = (d * d + c1.Radius * c1.Radius - c2.Radius * c2.Radius) / (2 * d);
                var h = Math.Sqrt(Math.Max(c1.Radius * c1.Radius - along * along, 0));
                var u = Normalized(c2.Center - c1.Center);
                var m = c1.Center + u * along;
                raw.Add(m + Perpendicular(u) * h);
                if (h > 1e-12)
                {
                    raw.Add(m - Perpendicular(u) * h);
                }
            }
        }
        return raw;
    }

    /// <summary>Where two curves actually cross (within both extents).</summary>
    public static List<Vec2> Intersections(SketchCurve a, SketchCurve b) =>
        [.. CarrierIntersections(a, b).Where(p => WithinExtent(a, p) && WithinExtent(b, p))];

    private static IEnumerable<Vec2> LineCircle(Vec2 a, Vec2 b, Vec2 c, double r)
    {
        var d = b - a;
        var f = a - c;
        var (qa, qb, qc) = (Dot(d, d), 2 * Dot(f, d), Dot(f, f) - r * r);
        var disc = qb * qb - 4 * qa * qc;
        if (qa < 1e-300 || disc < -1e-12 * qb * qb)
        {
            yield break;
        }
        var root = Math.Sqrt(Math.Max(disc, 0));
        yield return a + d * ((-qb - root) / (2 * qa));
        if (root > 1e-12)
        {
            yield return a + d * ((-qb + root) / (2 * qa));
        }
    }
}
