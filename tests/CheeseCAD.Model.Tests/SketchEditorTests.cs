using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Model.Sketching.Editing;

namespace CheeseCAD.Model.Tests;

public sealed class SketchEditorTests
{
    private const double Pixel = 0.1;

    private static (Document Doc, SketchEditor Editor) NewSketch()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        return (doc, new SketchEditor(doc, sketch.Id));
    }

    private static void Click(SketchEditor editor, double x, double y, bool additive = false)
    {
        editor.PointerPressed(new Vec2(x, y), Pixel, additive);
        editor.PointerReleased(new Vec2(x, y), Pixel, additive);
    }

    private static void Select(SketchEditor editor, params SketchItem[] items)
    {
        foreach (var item in items)
        {
            editor.SelectCandidate(item, additive: true);
        }
    }

    private static SketchItem Curve(string id) => new(SketchItemKind.Curve, id);

    private static SketchItem Point(string reference) => new(SketchItemKind.Point, reference);

    [Fact]
    public void Line_chain_infers_coincidence_and_horizontal_and_closes_the_loop()
    {
        var (doc, editor) = NewSketch();
        editor.Tool = SketchTool.Line;

        Click(editor, 0.02, 0.01);   // snaps onto the origin
        Click(editor, 20, 0.3);      // nearly level: horizontal
        Click(editor, 20, 10);       // nearly plumb: vertical
        Click(editor, 0.01, 0.02);   // back onto the first point: closes

        var sketch = editor.Feature;
        Assert.Equal(3, sketch.Entities.Count);
        Assert.Contains(sketch.Constraints, c => c is CoincidentConstraint { B: "origin" });
        Assert.Contains(sketch.Constraints, c => c is HorizontalConstraint { A: "e1", B: null });
        Assert.Contains(sketch.Constraints, c => c is VerticalConstraint { A: "e2", B: null });
        Assert.Contains(sketch.Constraints, c => c is CoincidentConstraint { A: "e3.end", B: "e1.start" or "origin" });
        Assert.Equal(SketchTool.Line, editor.Tool);
        Assert.Contains("start point", editor.Hint);   // chain ended

        Assert.True(editor.Solution.Succeeded);
        var bottom = (LineCurve)editor.Solution.Curves["e1"];
        Assert.Equal(0, bottom.Start.Length, 6);
        Assert.Equal(bottom.Start.Y, bottom.End.Y, 9);

        // Four undoable steps.
        for (var i = 0; i < 3; i++)
        {
            doc.Undo();
        }
        editor.Refresh();
        Assert.Empty(editor.Feature.Entities);
    }

    [Fact]
    public void Rectangle_tool_makes_a_closed_axis_aligned_rectangle()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Rectangle;

        Click(editor, 0, 0);
        Click(editor, 30, 20);

        var sketch = editor.Feature;
        Assert.Equal(4, sketch.Entities.Count);
        Assert.Equal(4, sketch.Constraints.Count(c => c is CoincidentConstraint { B: not "origin" }));
        Assert.Contains(sketch.Constraints, c => c is CoincidentConstraint { B: "origin" });
        // Width and height are left: 2 degrees of freedom.
        Assert.Equal(2, editor.Solution.DegreesOfFreedom);

        Select(editor, Curve("e1"));
        var width = editor.AddDimension();
        Assert.NotNull(width);
        Assert.True(editor.SetDimension(width!, "42"));
        editor.SelectCandidate(Curve("e2"), additive: false);
        Assert.NotNull(editor.AddDimension());

        Assert.Equal(0, editor.Solution.DegreesOfFreedom);
        Assert.True(editor.Solution.IsFixed("e1"));
        var bottom = (LineCurve)editor.Solution.Curves["e1"];
        Assert.Equal(42, (bottom.End - bottom.Start).Length, 6);
    }

    [Fact]
    public void Free_geometry_is_reported_until_constrained()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 0, 0);
        Click(editor, 5, 0);

        Assert.False(editor.Solution.IsFixed("e1"));          // radius free
        Assert.True(editor.Solution.IsFixed("e1.center"));    // on the origin

        Select(editor, Curve("e1"));
        var diameter = editor.AddDimension();
        Assert.True(editor.SetDimension(diameter!, "12"));

        Assert.True(editor.Solution.IsFixed("e1"));
        Assert.Equal(6, ((CircleCurve)editor.Solution.Curves["e1"]).Radius, 6);
    }

    [Fact]
    public void Over_constraining_is_refused_and_leaves_the_sketch_unchanged()
    {
        var (doc, editor) = NewSketch();
        editor.Tool = SketchTool.Rectangle;
        Click(editor, 0, 0);
        Click(editor, 30, 20);
        var before = editor.Feature.Constraints.Count;

        editor.SelectCandidate(Curve("e1"), additive: false);
        Assert.False(editor.Apply(ConstraintCommand.Vertical));   // e1 is already horizontal
        Assert.Contains("collapse e1", editor.Message);

        // Opposite sides of a rectangle can't have different lengths.
        Assert.True(editor.SetDimension(editor.AddDimension()!, "30"));
        editor.SelectCandidate(Curve("e3"), additive: false);
        var top = editor.AddDimension();
        Assert.NotNull(top);   // equal to the bottom: redundant, but consistent
        Assert.Contains("redundant", editor.Message);
        Assert.False(editor.SetDimension(top!, "20"));
        Assert.Contains("over-constrain", editor.Message);

        Assert.Equal(before + 2, editor.Feature.Constraints.Count);
        Assert.True(doc.CanUndo);
    }

    [Fact]
    public void Constraint_commands_check_the_selection()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Line;
        Click(editor, 5, 5);
        Click(editor, 15, 8);
        editor.Finish();
        Click(editor, 5, 20);
        Click(editor, 12, 30);
        editor.Finish();
        editor.Tool = SketchTool.Select;

        editor.SelectCandidate(Curve("e1"), additive: false);
        Assert.False(editor.Apply(ConstraintCommand.Parallel));
        Assert.Contains("two lines", editor.Message);

        Select(editor, Curve("e2"));
        Assert.True(editor.Apply(ConstraintCommand.Perpendicular));
        var (a, b) = ((LineCurve)editor.Solution.Curves["e1"], (LineCurve)editor.Solution.Curves["e2"]);
        var dot = (a.End.X - a.Start.X) * (b.End.X - b.Start.X) + (a.End.Y - a.Start.Y) * (b.End.Y - b.Start.Y);
        Assert.Equal(0, dot, 6);
    }

    [Fact]
    public void Hit_testing_ranks_points_before_curves_and_tab_cycles()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Line;
        Click(editor, 10, 10);
        Click(editor, 30, 10);
        editor.Finish();
        editor.Tool = SketchTool.Select;

        editor.PointerMoved(new Vec2(10.2, 10.1), Pixel);
        Assert.Equal(Point("e1.start"), editor.Hovered);
        Assert.Contains(Curve("e1"), editor.Candidates);

        editor.CycleCandidates();
        Assert.Equal(Curve("e1"), editor.Hovered);

        // Still over the same items: the Tab choice sticks.
        editor.PointerMoved(new Vec2(10.25, 10.1), Pixel);
        Assert.Equal(Curve("e1"), editor.Hovered);

        editor.PointerMoved(new Vec2(25, 10.3), Pixel);
        Assert.Equal(Curve("e1"), editor.Hovered);
        Assert.Single(editor.Candidates);
    }

    [Fact]
    public void Dragging_a_point_solves_and_is_one_undo_step()
    {
        var (doc, editor) = NewSketch();
        editor.Tool = SketchTool.Rectangle;
        Click(editor, 0, 0);
        Click(editor, 30, 20);
        editor.Tool = SketchTool.Select;

        // Drag the opposite corner; the rectangle stays a rectangle.
        editor.PointerMoved(new Vec2(30, 20), Pixel);
        editor.PointerPressed(new Vec2(30, 20), Pixel, false);
        editor.PointerMoved(new Vec2(35, 25), Pixel);
        Assert.True(editor.IsDragging);
        editor.PointerMoved(new Vec2(40, 26), Pixel);
        editor.PointerReleased(new Vec2(40, 26), Pixel, false);

        var top = (LineCurve)editor.Solution.Curves["e3"];
        Assert.Equal(40, top.Start.X, 4);
        Assert.Equal(26, top.Start.Y, 4);
        var bottom = (LineCurve)editor.Solution.Curves["e1"];
        Assert.Equal(0, bottom.Start.Length, 6);
        Assert.Equal(40, bottom.End.X, 4);
        Assert.Equal(0, bottom.End.Y, 4);

        doc.Undo();
        editor.Refresh();
        Assert.Equal(30, ((LineCurve)editor.Solution.Curves["e3"]).Start.X, 4);
    }

    [Fact]
    public void Box_selection_window_vs_crossing()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 10, 10);
        Click(editor, 12, 10);
        editor.Tool = SketchTool.Line;
        Click(editor, 0, 30);
        Click(editor, 40, 30);
        editor.Finish();
        editor.Tool = SketchTool.Select;

        // Left to right: only what's fully inside.
        editor.PointerPressed(new Vec2(5, 5), Pixel, false);
        editor.PointerMoved(new Vec2(20, 35), Pixel);
        editor.PointerReleased(new Vec2(20, 35), Pixel, false);
        Assert.Equal([Curve("e1")], editor.Selection);

        // Right to left: anything touched.
        editor.PointerPressed(new Vec2(20, 35), Pixel, false);
        editor.PointerMoved(new Vec2(5, 5), Pixel);
        editor.PointerReleased(new Vec2(5, 5), Pixel, false);
        Assert.Equal(2, editor.Selection.Count);
    }

    [Fact]
    public void Deleting_a_curve_removes_its_constraints()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Rectangle;
        Click(editor, 0, 0);
        Click(editor, 30, 20);

        editor.SelectCandidate(Curve("e2"), additive: false);
        Assert.True(editor.DeleteSelection());

        Assert.Equal(3, editor.Feature.Entities.Count);
        Assert.DoesNotContain(editor.Feature.Constraints, c => SketchEditor.References(c).Any(r => r.StartsWith("e2", StringComparison.Ordinal)));
        Assert.True(editor.Solution.Succeeded);
    }

    [Fact]
    public void Dimensions_accept_parameter_expressions_and_reject_bad_ones()
    {
        var (doc, editor) = NewSketch();
        doc.SetParameter("d", "8 mm");
        editor.Refresh();
        editor.Tool = SketchTool.Circle;
        Click(editor, 0, 0);
        Click(editor, 3, 0);
        editor.SelectCandidate(Curve("e1"), additive: false);
        var id = editor.AddDimension()!;

        Assert.False(editor.SetDimension(id, "nope + 1"));
        Assert.True(editor.SetDimension(id, "d * 2"));
        Assert.Equal(8, ((CircleCurve)editor.Solution.Curves["e1"]).Radius, 6);

        var label = Assert.Single(editor.Annotations(Pixel), a => a.IsDimension);
        Assert.Equal("⌀d * 2 = 16 mm", label.Text);
    }

    [Fact]
    public void Arc_and_center_rectangle_tools()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.CenterRectangle;
        Click(editor, 0, 0);
        Click(editor, 10, 6);
        Assert.Equal(5, editor.Feature.Entities.Count);   // four lines and the centre point
        var top = (LineCurve)editor.Solution.Curves["e3"];
        Assert.Equal(10, top.Start.X, 6);
        Assert.Equal(6, top.Start.Y, 6);
        Assert.Equal(-10, top.End.X, 6);

        editor.Tool = SketchTool.Arc;
        Click(editor, 30, 0);
        Click(editor, 35, 0);
        Click(editor, 30, 5);
        var arc = Assert.IsType<ArcCurve>(editor.Solution.Curves["e6"]);
        Assert.Equal(5, arc.Radius, 6);
        Assert.Equal(Math.PI / 2, arc.EndAngle - arc.StartAngle, 6);
    }
}
