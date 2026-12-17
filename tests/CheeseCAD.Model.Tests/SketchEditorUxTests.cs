using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Model.Sketching.Editing;

namespace CheeseCAD.Model.Tests;

/// <summary>Esc, click-first constraint and dimension tools, movable dimension labels.</summary>
public sealed class SketchEditorUxTests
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
        editor.PointerMoved(new Vec2(x, y), Pixel);
        editor.PointerPressed(new Vec2(x, y), Pixel, additive);
        editor.PointerReleased(new Vec2(x, y), Pixel, additive);
    }

    private static void Line(SketchEditor editor, double x1, double y1, double x2, double y2)
    {
        editor.Tool = SketchTool.Line;
        Click(editor, x1, y1);
        Click(editor, x2, y2);
        editor.Cancel();
    }

    [Fact]
    public void Mirror_without_a_selection_guides_through_clicks()
    {
        var (_, editor) = NewSketch();
        Line(editor, 5, 0, 5, 20);
        Line(editor, 10, 0, 10, 20);
        editor.Tool = SketchTool.Circle;
        Click(editor, 30, 30);

        editor.BeginMirror();
        Assert.Equal(SketchTool.Mirror, editor.Tool);
        Assert.Empty(editor.Preview);
        Click(editor, 10, 10);
        Assert.Single(editor.Selection);
        editor.MirrorNext();
        Assert.True(editor.MirrorPickingLine);
        Click(editor, 5, 10);

        var lines = editor.Solution.Curves.Values.OfType<LineCurve>().ToList();
        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, l => Math.Abs(l.Start.X) < 1e-6 && Math.Abs(l.End.X) < 1e-6);
        Assert.Contains(editor.Feature.Constraints, c => c is SymmetricConstraint);
    }

    [Fact]
    public void One_escape_ends_a_drawing_tool_even_mid_chain()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Line;
        Click(editor, 5, 5);
        Click(editor, 30, 17);

        editor.Cancel();

        Assert.Equal(SketchTool.Select, editor.Tool);
        Assert.Empty(editor.Preview);
        Assert.Single(editor.Feature.Entities);
    }

    [Fact]
    public void Constraint_buttons_without_a_selection_guide_through_clicks()
    {
        var (_, editor) = NewSketch();
        Line(editor, 0, 10, 30, 13);
        Line(editor, 0, 30, 30, 40);

        editor.BeginConstraint(ConstraintCommand.Parallel);
        Assert.Equal(SketchTool.Constrain, editor.Tool);
        Assert.Contains("two lines", editor.Hint);

        Click(editor, 15, 11.5);          // middle of e1
        Assert.Empty(editor.Feature.Constraints.OfType<ParallelConstraint>());
        Click(editor, 15, 35);            // middle of e2: now it fits
        Assert.Single(editor.Feature.Constraints.OfType<ParallelConstraint>());
        Assert.Empty(editor.Selection);
        Assert.Equal(SketchTool.Constrain, editor.Tool);   // ready for the next pair

        // A single line fits Horizontal at once.
        editor.BeginConstraint(ConstraintCommand.Horizontal);
        var e1 = (LineCurve)editor.Solution.Curves["e1"];   // moved by the solver
        var middle = (e1.Start + e1.End) * 0.5;
        Click(editor, middle.X, middle.Y);
        Assert.Single(editor.Feature.Constraints.OfType<HorizontalConstraint>());

        editor.Cancel();
        Assert.Equal(SketchTool.Select, editor.Tool);
    }

    [Fact]
    public void Constraint_buttons_apply_to_a_fitting_selection_directly()
    {
        var (_, editor) = NewSketch();
        Line(editor, 0, 10, 30, 13);
        editor.SelectCandidate(new SketchItem(SketchItemKind.Curve, "e1"), additive: false);

        editor.BeginConstraint(ConstraintCommand.Horizontal);

        Assert.Single(editor.Feature.Constraints.OfType<HorizontalConstraint>());
        Assert.Equal(SketchTool.Select, editor.Tool);
    }

    [Fact]
    public void Dimension_tool_measures_clicked_items_and_puts_the_label_where_clicked()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 0.01, 0.01);
        Click(editor, 10, 0);
        editor.Tool = SketchTool.Circle;
        Click(editor, 0.01, 0.01);
        Click(editor, 20, 0);
        string? edited = null;
        editor.EditDimensionRequested += id => edited = id;

        editor.Tool = SketchTool.Dimension;
        Click(editor, 0, 10);                     // on the small circle
        editor.PointerMoved(new Vec2(-30, 25), Pixel);
        var preview = Assert.IsType<Annotation>(editor.DimensionPreview);
        Assert.Equal("⌀20 mm", preview.Text);
        Click(editor, -30, 25);                   // empty space: place

        var dimension = Assert.Single(editor.Feature.Constraints.OfType<DiameterDimension>());
        Assert.Equal(dimension.Id, edited);
        Assert.Equal("20 mm", dimension.Value.Text);
        Assert.Equal(new LabelPosition(-30, 25), dimension.Label);
        var shown = editor.Annotations(Pixel).Single(a => a.Item.Ref == dimension.Id);
        Assert.Equal(-30, shown.Anchor.X, 6);
        Assert.Equal(25, shown.Anchor.Y, 6);
        Assert.Equal(SketchTool.Dimension, editor.Tool);
    }

    [Fact]
    public void Dimension_tool_sizes_the_gap_between_concentric_circles()
    {
        var (_, editor) = NewSketch();
        foreach (var r in new[] { 10.0, 12.0 })
        {
            editor.Tool = SketchTool.Circle;
            Click(editor, 0.01, 0.01);
            Click(editor, r, 0);
        }
        var (inner, outer) = (editor.Feature.Entities[0].Id, editor.Feature.Entities[1].Id);
        string? edited = null;
        editor.EditDimensionRequested += id => edited = id;

        editor.Tool = SketchTool.Dimension;
        Click(editor, 0, 10);                     // on the inner circle
        Click(editor, 0, -12);                    // on the outer circle
        editor.PointerMoved(new Vec2(30, 30), Pixel);
        Assert.Equal("2 mm", Assert.IsType<Annotation>(editor.DimensionPreview).Text);
        Click(editor, 30, 30);                    // empty space: place

        var gap = Assert.Single(editor.Feature.Constraints.OfType<SketchDimension>());
        var distance = Assert.IsType<DistanceDimension>(gap);
        Assert.Equal((inner, outer), (distance.A, distance.B));
        Assert.Equal(gap.Id, edited);

        Assert.True(editor.SetDimension(gap.Id, "3"));
        var radii = new[] { inner, outer }.Select(id => ((CircleCurve)editor.Solution.Curves[id]).Radius).ToList();
        Assert.Equal(3, radii[1] - radii[0], 6);

        // The label goes anywhere around the circles, and the measurement follows it.
        var shown = editor.Annotations(Pixel).Single(a => a.Item.Ref == gap.Id);
        Assert.Equal(new Vec2(30, 30), shown.Anchor);
        Assert.Equal(radii[0] / Math.Sqrt(2), shown.From!.Value.X, 6);
        editor.MoveLabel(gap.Id, new Vec2(0, -25));
        shown = editor.Annotations(Pixel).Single(a => a.Item.Ref == gap.Id);
        Assert.Equal(new Vec2(0, -25), shown.Anchor);
        Assert.Equal(-radii[0], shown.From!.Value.Y, 6);
        Assert.Equal(-radii[1], shown.To!.Value.Y, 6);
    }

    [Fact]
    public void Dimension_tool_measures_between_the_centres_of_circles_apart()
    {
        var (_, editor) = NewSketch();
        foreach (var x in new[] { 0.0, 30.0 })
        {
            editor.Tool = SketchTool.Circle;
            Click(editor, x + 0.01, 0.01);
            Click(editor, x + 5, 0);
        }
        var (left, right) = (editor.Feature.Entities[0].Id, editor.Feature.Entities[1].Id);

        editor.Tool = SketchTool.Dimension;
        Click(editor, 0, 5);
        Click(editor, 30, 5);
        Assert.NotNull(editor.PlaceDimension(null));

        var distance = Assert.IsType<DistanceDimension>(Assert.Single(editor.Feature.Constraints.OfType<SketchDimension>()));
        Assert.Equal(($"{left}.center", $"{right}.center"), (distance.A, distance.B));
        Assert.Equal(30, double.Parse(distance.Value.Text.Replace(" mm", ""), System.Globalization.CultureInfo.InvariantCulture), 1);
    }

    [Fact]
    public void Concentric_diameters_fan_out_and_labels_drag_without_rebuilding()
    {
        var (doc, editor) = NewSketch();
        foreach (var r in new[] { 10.0, 20.0 })
        {
            editor.Tool = SketchTool.Circle;
            Click(editor, 0.01, 0.01);
            Click(editor, r, 0);
            editor.Tool = SketchTool.Select;
            editor.SelectCandidate(new SketchItem(SketchItemKind.Curve, editor.Feature.Entities[^1].Id), additive: false);
            Assert.NotNull(editor.AddDimension());
        }
        var labels = editor.Annotations(Pixel).Where(a => a.IsDimension).ToList();
        Assert.Equal(2, labels.Count);
        var angles = labels.Select(a => Math.Atan2(a.Anchor.Y, a.Anchor.X)).ToList();
        Assert.True(Math.Abs(angles[0] - angles[1]) > 0.3, "concentric diameters share a direction");

        doc.Regenerate();
        var first = labels[0];
        editor.Tool = SketchTool.Select;
        editor.PointerMoved(first.Anchor, Pixel);
        editor.PointerPressed(first.Anchor, Pixel, false);
        editor.PointerMoved(first.Anchor + new Vec2(-5, -40), Pixel);
        editor.PointerReleased(first.Anchor + new Vec2(-5, -40), Pixel, false);

        var moved = editor.Annotations(Pixel).Single(a => a.Item == first.Item);
        Assert.InRange(moved.Anchor.Y, first.Anchor.Y - 40.01, first.Anchor.Y - 39.99);
        Assert.All(doc.Regenerate().Features, f => Assert.True(f.FromCache));
    }

    [Fact]
    public void New_dimensions_keep_their_unit()
    {
        var (_, editor) = NewSketch();
        Line(editor, 0, 0, 25, 0);
        editor.SelectCandidate(new SketchItem(SketchItemKind.Curve, "e1"), additive: false);
        var id = editor.AddDimension()!;
        Assert.Equal("25 mm", ((SketchDimension)editor.Feature.Constraints.Single(c => c.Id == id)).Value.Text);
        Assert.True(editor.SetDimension(id, "1 in"));
        Assert.Equal("1 in = 25.4 mm", editor.Annotations(Pixel).Single(a => a.Item.Ref == id).Text);
    }
}
