using CheeseCAD.Sketch;

namespace CheeseCAD.Sketch.Tests;

public sealed class CurveConstraintTests
{
    private const double Tolerance = 1e-7;

    private static void AssertAt(ConstraintSystem s, SolverPoint p, double x, double y)
    {
        var (px, py) = s.Position(p);
        Assert.Equal(x, px, Tolerance);
        Assert.Equal(y, py, Tolerance);
    }

    [Fact]
    public void Slot_from_two_lines_and_two_tangent_arcs_is_fully_constrained()
    {
        using var s = new ConstraintSystem();
        // Rough slot: centers (0,0) and (20,0), radius ~5.
        var c1 = s.AddPoint(0, 0, isFixed: true);
        var c2 = s.AddPoint(21, 1);
        var top1 = s.AddPoint(0.5, 5.5);
        var top2 = s.AddPoint(20, 4.5);
        var bot1 = s.AddPoint(-0.5, -5);
        var bot2 = s.AddPoint(19, -5.5);
        var top = s.AddLine(top1, top2);
        var bottom = s.AddLine(bot2, bot1);
        var right = s.AddArc(c2, bot2, top2);
        var left = s.AddArc(c1, top1, bot1);

        s.Horizontal(c1, c2, 1);
        s.Tangent(top, left, top1, 2);
        s.Tangent(top, right, top2, 3);
        s.Tangent(bottom, left, bot1, 4);
        s.Tangent(bottom, right, bot2, 5);
        s.Equal(left, right, 6);
        s.Distance(c1, c2, s.AddParam(20, isFixed: true), 7);
        s.Diameter(left, s.AddParam(10, isFixed: true), 8);

        var result = s.Solve();

        Assert.True(result.Succeeded, result.Status.ToString());
        Assert.Equal(0, result.DegreesOfFreedom);
        AssertAt(s, c2, 20, 0);
        AssertAt(s, top1, 0, 5);
        AssertAt(s, top2, 20, 5);
        AssertAt(s, bot1, 0, -5);
        AssertAt(s, bot2, 20, -5);
        Assert.Equal(5, s[right.Radius], Tolerance);
    }

    [Fact]
    public void Circle_tangent_to_two_lines()
    {
        using var s = new ConstraintSystem();
        var o = s.AddPoint(0, 0, isFixed: true);
        var x = s.AddLine(o, s.AddPoint(50, 0, isFixed: true));
        var y = s.AddLine(o, s.AddPoint(0, 50, isFixed: true));
        var circle = s.AddCircle(s.AddPoint(9, 11), 4);
        s.Tangent(x, circle, 1);
        s.Tangent(circle, y, 2);
        s.Radius(circle, s.AddParam(6, isFixed: true), 3);

        var result = s.Solve();

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.DegreesOfFreedom);
        AssertAt(s, circle.Center, 6, 6);
    }

    [Fact]
    public void Midpoint_and_symmetry()
    {
        using var s = new ConstraintSystem();
        var a = s.AddPoint(-10, 0, isFixed: true);
        var b = s.AddPoint(11, 2);
        var m = s.AddPoint(1, 1);
        var line = s.AddLine(a, b);
        s.Horizontal(line, 1);
        s.Distance(a, b, s.AddParam(20, isFixed: true), 2);
        s.Midpoint(m, line, 3);

        var p = s.AddPoint(3, 4, isFixed: true);
        var q = s.AddPoint(1, -3);
        var axisStart = s.AddPoint(0, 0, isFixed: true);
        var axisEnd = s.AddPoint(1, 0, isFixed: true);
        s.Symmetric(p, q, s.AddLine(axisStart, axisEnd), 4);

        var center = s.AddPoint(0, 0, isFixed: true);
        var u = s.AddPoint(5, 7, isFixed: true);
        var v = s.AddPoint(-4, -8);
        s.Symmetric(u, v, center, 5);

        Assert.True(s.Solve().Succeeded);
        AssertAt(s, b, 10, 0);
        AssertAt(s, m, 0, 0);
        AssertAt(s, q, 3, -4);
        AssertAt(s, v, -5, -7);
    }

    [Fact]
    public void Point_line_distance_and_coordinate_difference()
    {
        using var s = new ConstraintSystem();
        var a = s.AddPoint(0, 0, isFixed: true);
        var b = s.AddPoint(10, 0, isFixed: true);
        var p = s.AddPoint(3, 2);
        s.Distance(p, s.AddLine(a, b), s.AddParam(7, isFixed: true), 1);
        s.Difference(a.X, p.X, s.AddParam(4, isFixed: true), 2);

        Assert.True(s.Solve().Succeeded);
        AssertAt(s, p, 4, 7);
    }

    [Fact]
    public void Satisfiable_redundant_constraint_still_succeeds_from_a_sloppy_start()
    {
        using var s = new ConstraintSystem();
        var p = new[] { s.AddPoint(0, 0, isFixed: true), s.AddPoint(37, 3), s.AddPoint(44, 18), s.AddPoint(-3, 25) };
        var l = Enumerable.Range(0, 4).Select(i => s.AddLine(p[i], p[(i + 1) % 4])).ToArray();
        s.Horizontal(l[0], 1);
        s.Vertical(l[1], 2);
        s.Horizontal(l[2], 3);
        s.Vertical(l[3], 4);
        s.Distance(p[0], p[1], s.AddParam(40, isFixed: true), 5);
        s.Distance(p[1], p[2], s.AddParam(20, isFixed: true), 6);
        s.Parallel(l[0], l[2], 7);

        var result = s.Solve();

        Assert.Equal(SolveStatus.Success, result.Status);
        Assert.Equal([7], result.Redundant);
        AssertAt(s, p[2], 40, 20);
    }

    [Fact]
    public void Free_params_name_the_unconstrained_geometry()
    {
        using var s = new ConstraintSystem();
        var a = s.AddPoint(0, 0, isFixed: true);
        var b = s.AddPoint(10, 1);
        var free = s.AddPoint(5, 5);
        var line = s.AddLine(a, b);
        s.Horizontal(line, 1);
        s.Distance(a, b, s.AddParam(10, isFixed: true), 2);
        s.AddLine(b, free);

        var result = s.Solve();

        Assert.Equal(2, result.DegreesOfFreedom);
        Assert.Contains(free.X, result.FreeParams);
        Assert.Contains(free.Y, result.FreeParams);
        Assert.DoesNotContain(b.X, result.FreeParams);
        Assert.DoesNotContain(b.Y, result.FreeParams);
    }

    [Fact]
    public void Conflicts_never_report_internal_arc_rules()
    {
        using var s = new ConstraintSystem();
        var c = s.AddPoint(0, 0, isFixed: true);
        var arc = s.AddArc(c, s.AddPoint(5, 0), s.AddPoint(0, 5));
        s.Radius(arc, s.AddParam(5, isFixed: true), 1);
        s.Radius(arc, s.AddParam(6, isFixed: true), 2);

        var result = s.Solve();

        Assert.False(result.Succeeded);
        Assert.Equal([1, 2], result.Conflicting.Order());
    }
}
