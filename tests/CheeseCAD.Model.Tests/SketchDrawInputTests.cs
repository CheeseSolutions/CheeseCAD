using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Model.Sketching.Editing;

namespace CheeseCAD.Model.Tests;

/// <summary>Typing sizes while drawing (Fusion-style value boxes, Tab between them).</summary>
public sealed class SketchDrawInputTests
{
    private const double Pixel = 0.1;

    private static (Document Doc, SketchEditor Editor) NewSketch()
    {
        var doc = new Document();
        doc.Parameters.Add(new Parameter { Name = "wall", Expression = "2 mm" });
        var sketch = doc.Root.Add(new SketchFeature());
        return (doc, new SketchEditor(doc, sketch.Id));
    }

    private static void Move(SketchEditor editor, double x, double y) => editor.PointerMoved(new Vec2(x, y), Pixel);

    private static void Click(SketchEditor editor, double x, double y)
    {
        Move(editor, x, y);
        editor.PointerPressed(new Vec2(x, y), Pixel, false);
        editor.PointerReleased(new Vec2(x, y), Pixel, false);
    }

    [Fact]
    public void Circle_diameter_typed_while_drawing_becomes_a_dimension()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Assert.Empty(editor.DrawInputs);
        Click(editor, 10, 10);
        Move(editor, 13, 14);

        var input = Assert.Single(editor.DrawInputs);
        Assert.Equal("Diameter", input.Name);
        Assert.Equal("10 mm", input.Text);

        Assert.True(editor.LockInput(0, "24"));
        Assert.Equal("24 mm", editor.DrawInputs[0].Text);
        Move(editor, 40, 10);
        Assert.True(editor.PlaceAtInputs());

        var circle = Assert.IsType<CircleCurve>(Assert.Single(editor.Solution.Curves.Values));
        Assert.Equal(12, circle.Radius, 6);
        Assert.Equal("24 mm", Assert.IsType<DiameterDimension>(Assert.Single(editor.Feature.Constraints)).Value.Text);
        Assert.Empty(editor.DrawInputs);
    }

    [Fact]
    public void Rectangle_takes_typed_width_and_the_cursor_for_height()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Rectangle;
        Click(editor, 0, 0);
        Move(editor, -5, 7);
        Assert.Equal(["Width", "Height"], editor.DrawInputs.Select(i => i.Name));

        editor.LockInput(0, "wall * 10");
        editor.NextInput();
        Assert.Equal(1, editor.ActiveInput);
        Move(editor, -5, 7);
        Click(editor, -5, 7);

        var xs = editor.Solution.Curves.Values.OfType<LineCurve>().SelectMany(l => new[] { l.Start.X, l.End.X }).ToList();
        Assert.Equal(-20, xs.Min(), 6);
        Assert.Equal(0, xs.Max(), 6);
        var width = Assert.Single(editor.Feature.Constraints.OfType<DistanceDimension>());
        Assert.Equal("wall * 10", width.Value.Text);
    }

    [Fact]
    public void Polygon_with_typed_sides_and_diameter_is_regular()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Polygon;
        Click(editor, 0, 0);
        Move(editor, 7, 3);
        Assert.Equal(["Sides", "Diameter"], editor.DrawInputs.Select(i => i.Name));
        Assert.Equal("6", editor.DrawInputs[0].Text);

        Assert.True(editor.LockInput(0, "5"));
        Assert.False(editor.LockInput(0, "2"));
        Assert.True(editor.LockInput(1, "20"));
        Assert.True(editor.PlaceAtInputs());

        var lines = editor.Solution.Curves.Values.OfType<LineCurve>().ToList();
        Assert.Equal(5, lines.Count);
        var side = 20 * Math.Sin(Math.PI / 5);
        Assert.All(lines, l => Assert.Equal(side, (l.End - l.Start).Length, 4));
        Assert.Equal(10, Assert.Single(editor.Solution.Curves.Values.OfType<CircleCurve>()).Radius, 6);
        Assert.Equal(4, editor.Feature.Constraints.OfType<EqualConstraint>().Count());
        Assert.Contains(editor.Feature.Constraints, c => c is DiameterDimension { Value.Text: "20 mm" });
        Assert.Equal(5, editor.PolygonSides);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dragging_a_polygon_corner_keeps_it_regular(bool sized)
    {
        var editor = GrabHexagonCorner(sized);
        // Swing the cursor around (and across) the polygon.
        for (var k = 1; k <= 120; k++)
        {
            var t = k / 120.0 * 2 * Math.PI;
            var r = 5 + 3 * Math.Sin(3 * t);
            Move(editor, r * Math.Cos(t), r * Math.Sin(t));
            AssertRegularHexagon(editor);
        }
        editor.PointerReleased(new Vec2(5, 0), Pixel, false);
        AssertRegularHexagon(editor);
    }

    // Wandering about, through the middle and with big jumps: the corner used to land on
    // another solution (a triangle or "rectangle" traced by the six sides) when the cursor
    // jumped about as far as the polygon is big, or went where the corner can't follow.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void Dragging_a_polygon_corner_anywhere_never_folds_it(bool sized, int seed)
    {
        var editor = GrabHexagonCorner(sized);
        var random = new Random(seed);
        var (x, y) = (5.0, 0.0);
        for (var k = 0; k < 1000; k++)
        {
            x = Math.Clamp(x + (random.NextDouble() - 0.5) * 4, -15, 15);
            y = Math.Clamp(y + (random.NextDouble() - 0.5) * 4, -15, 15);
            Move(editor, x, y);
            AssertRegularHexagon(editor);
        }
    }

    /// <summary>A hexagon (diameter 10 if <paramref name="sized"/>) around the origin, its corner at (5, 0) grabbed.</summary>
    private static SketchEditor GrabHexagonCorner(bool sized)
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Polygon;
        Click(editor, 0, 0);
        Move(editor, 5, 0);
        if (sized)
        {
            Assert.True(editor.LockInput(1, "10"));
            Assert.True(editor.PlaceAtInputs());
        }
        else
        {
            Click(editor, 5, 0);
        }
        editor.Tool = SketchTool.Select;
        Move(editor, 5, 0);
        editor.PointerPressed(new Vec2(5, 0), Pixel, false);
        return editor;
    }

    private static void AssertRegularHexagon(SketchEditor editor)
    {
        var lines = editor.Solution.Curves.Values.OfType<LineCurve>().ToList();
        Assert.Equal(6, lines.Count);
        var center = Assert.Single(editor.Solution.Curves.Values.OfType<CircleCurve>()).Center;
        // Regular (not folded): every side turns the same way round the centre, by 60°.
        // (A total of 360° isn't enough: five sides forward and one back at 90° also make it.)
        var turns = lines.Select(l =>
        {
            var (a, b) = (l.Start - center, l.End - center);
            return Math.Atan2(a.X * b.Y - a.Y * b.X, a.X * b.X + a.Y * b.Y);
        }).ToList();
        Assert.All(turns, t => Assert.Equal(Math.PI / 3 * Math.Sign(turns[0]), t, 3));
        Assert.All(lines, l => Assert.Equal((lines[0].End - lines[0].Start).Length, (l.End - l.Start).Length, 3));
    }

    [Fact]
    public void Circumscribed_polygon_sides_touch_the_circle()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.CircumscribedPolygon;
        Click(editor, 0, 0);
        Click(editor, 10, 0);

        var lines = editor.Solution.Curves.Values.OfType<LineCurve>().ToList();
        Assert.Equal(6, lines.Count);
        // The side the cursor was on is vertical at x = 10 (the circle's radius).
        Assert.Contains(lines, l => Math.Abs(l.Start.X - 10) < 1e-6 && Math.Abs(l.End.X - 10) < 1e-6);
        Assert.Equal(6, editor.Feature.Constraints.OfType<TangentConstraint>().Count());
    }

    [Fact]
    public void Line_length_and_angle_typed_become_dimensions()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Line;
        Click(editor, 0, 0);
        Move(editor, 10, 3);
        editor.LockInput(0, "20");
        editor.LockInput(1, "30");
        Assert.True(editor.PlaceAtInputs());

        var line = Assert.IsType<LineCurve>(Assert.Single(editor.Solution.Curves.Values));
        Assert.Equal(20 * Math.Cos(Math.PI / 6), line.End.X, 4);
        Assert.Equal(10, line.End.Y, 4);
        Assert.Contains(editor.Feature.Constraints, c => c is AngleDimension { A: "x-axis", Value.Text: "30 deg" });
        Assert.Contains(editor.Feature.Constraints, c => c is DistanceDimension { Value.Text: "20 mm" });
        // The chain goes on with fresh, unlocked sizes.
        Move(editor, 30, 30);
        Assert.All(editor.DrawInputs, i => Assert.Null(i.Locked));
    }

    [Fact]
    public void Line_angle_of_zero_is_a_horizontal_constraint_and_bad_values_are_refused()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Line;
        Click(editor, 0, 0);
        Move(editor, 10, 3);
        Assert.False(editor.LockInput(0, "-5"));
        Assert.False(editor.LockInput(0, "nope + 1"));
        Assert.True(editor.LockInput(1, "0"));
        Click(editor, 10, 3);

        Assert.Contains(editor.Feature.Constraints, c => c is HorizontalConstraint);
        var line = Assert.IsType<LineCurve>(Assert.Single(editor.Solution.Curves.Values));
        Assert.Equal(10, line.End.X, 4);
        Assert.Equal(0, line.End.Y, 4);
    }
}
