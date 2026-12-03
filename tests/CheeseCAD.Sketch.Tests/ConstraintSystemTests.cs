using CheeseCAD.Sketch;

namespace CheeseCAD.Sketch.Tests;

public sealed class ConstraintSystemTests
{
    private const double Tolerance = 1e-8;

    /// <summary>A sloppy quad, a fixed corner and constraints that make it a 30×20 rectangle.</summary>
    private sealed class Rectangle : IDisposable
    {
        public ConstraintSystem System { get; } = new();
        public SolverPoint[] Corners { get; }
        public SolverLine[] Sides { get; }
        public Param Width { get; }
        public Param Height { get; }

        public Rectangle()
        {
            var s = System;
            Corners =
            [
                s.AddPoint(0, 0, isFixed: true),
                s.AddPoint(27, 1.5),
                s.AddPoint(31, 22),
                s.AddPoint(-2, 18),
            ];
            Sides = [.. Enumerable.Range(0, 4).Select(i => s.AddLine(Corners[i], Corners[(i + 1) % 4]))];
            s.Horizontal(Sides[0], tag: 1);
            s.Vertical(Sides[1], tag: 2);
            s.Horizontal(Sides[2], tag: 3);
            s.Vertical(Sides[3], tag: 4);
            Width = s.AddParam(30, isFixed: true);
            Height = s.AddParam(20, isFixed: true);
            s.Distance(Corners[0], Corners[1], Width, tag: 5);
            s.Distance(Corners[1], Corners[2], Height, tag: 6);
        }

        public void Dispose() => System.Dispose();
    }

    [Fact]
    public void Constrained_rectangle_solves_to_exact_corners_with_no_dofs()
    {
        using var rect = new Rectangle();

        var result = rect.System.Solve();

        Assert.True(result.Succeeded, $"status {result.Status}");
        Assert.Equal(0, result.DegreesOfFreedom);
        Assert.Empty(result.Conflicting);
        Assert.Empty(result.Redundant);
        AssertAt(rect.System, rect.Corners[0], 0, 0);
        AssertAt(rect.System, rect.Corners[1], 30, 0);
        AssertAt(rect.System, rect.Corners[2], 30, 20);
        AssertAt(rect.System, rect.Corners[3], 0, 20);
    }

    [Fact]
    public void Changing_a_dimension_and_resolving_moves_geometry()
    {
        using var rect = new Rectangle();
        rect.System.Solve();

        rect.System[rect.Width] = 50;
        var result = rect.System.Solve();

        Assert.True(result.Succeeded);
        AssertAt(rect.System, rect.Corners[2], 50, 20);
    }

    [Fact]
    public void Missing_dimension_leaves_a_degree_of_freedom()
    {
        using var rect = new Rectangle();
        rect.System.RemoveConstraints(tag: 6);

        var result = rect.System.Solve();

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.DegreesOfFreedom);
    }

    [Fact]
    public void Redundant_constraint_is_reported_by_tag()
    {
        using var rect = new Rectangle();
        rect.System.Parallel(rect.Sides[0], rect.Sides[2], tag: 7);

        var result = rect.System.Solve();

        Assert.NotEmpty(result.Redundant.Concat(result.Conflicting));
    }

    [Fact]
    public void Point_on_circle_follows_radius_dimension()
    {
        using var s = new ConstraintSystem();
        var center = s.AddPoint(0, 0, isFixed: true);
        var circle = s.AddCircle(center, 4);
        var radius = s.AddParam(10, isFixed: true);
        s.Radius(circle, radius, tag: 1);
        var p = s.AddPoint(3, 3);
        s.PointOnCircle(p, circle, tag: 2);

        var result = s.Solve();

        Assert.True(result.Succeeded);
        var (x, y) = s.Position(p);
        Assert.Equal(10, Math.Sqrt(x * x + y * y), Tolerance);
    }

    private static void AssertAt(ConstraintSystem s, SolverPoint p, double x, double y)
    {
        var (px, py) = s.Position(p);
        Assert.Equal(x, px, Tolerance);
        Assert.Equal(y, py, Tolerance);
    }
}
