using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Model.Sketching.Editing;

namespace CheeseCAD.Model.Tests;

/// <summary>Cases found by driving the model and the sketch editor with random edits.</summary>
public sealed class RobustnessTests
{
    private static Document WithRectangle(double x0, double y0, double x1, double y1, out SketchFeature sketch)
    {
        var doc = new Document();
        sketch = doc.Root.Add(new SketchFeature());
        (double X, double Y)[] p = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        for (var i = 0; i < 4; i++)
        {
            sketch.Entities.Add(new SketchLine { Id = sketch.NewEntityId(), Start = p[i], End = p[(i + 1) % 4] });
        }
        return doc;
    }

    private static string? ErrorOf(Document doc, Feature feature)
    {
        var status = doc.Regenerate().Features.Single(f => f.FeatureId == feature.Id);
        return status.State == FeatureState.Error ? status.Message : null;
    }

    private static void Click(SketchEditor editor, double x, double y)
    {
        editor.PointerPressed(new Vec2(x, y), 0.1, false);
        editor.PointerReleased(new Vec2(x, y), 0.1, false);
    }

    [Fact]
    public void A_mirror_or_pattern_that_does_not_join_stays_that_way_when_saved()
    {
        var doc = WithRectangle(1, 0, 5, 5, out var sketch);
        var body = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = 5 });
        doc.Root.Add(new MirrorFeature { Bodies = [body.Id], Join = false });
        doc.Root.Add(new PatternFeature { Bodies = [body.Id], Axis = AxisRef.Z, Count = 2, Spacing = 20, Join = false });

        var loaded = Document.FromJson(doc.ToJson());

        Assert.False(loaded.Root.Features.OfType<MirrorFeature>().Single().Join);
        Assert.False(loaded.Root.Features.OfType<PatternFeature>().Single().Join);
        Assert.Equal(3, loaded.Regenerate().State.Bodies.Count);
    }

    [Fact]
    public void Revolving_around_the_sketch_normal_is_refused()
    {
        var doc = WithRectangle(5, 0, 10, 5, out var sketch);
        var revolve = doc.Root.Add(new RevolveFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Axis = AxisRef.Z });

        Assert.Contains("perpendicular", ErrorOf(doc, revolve));
    }

    [Fact]
    public void Revolving_a_profile_across_its_axis_is_refused_but_touching_it_is_fine()
    {
        var crossing = WithRectangle(-2, 0, 10, 5, out var a);
        var touching = WithRectangle(0, 0, 10, 5, out var b);
        var bad = crossing.Root.Add(new RevolveFeature { Profile = new ProfileRef { SketchId = a.Id }, Axis = AxisRef.Y });
        var good = touching.Root.Add(new RevolveFeature { Profile = new ProfileRef { SketchId = b.Id }, Axis = AxisRef.Y });

        Assert.Contains("through the profile", ErrorOf(crossing, bad));
        Assert.Null(ErrorOf(touching, good));
        Assert.Equal(Math.PI * 100 * 5, touching.Regenerate().State.Bodies.Single().Shape.Volume, 1e-3);
    }

    [Fact]
    public void A_combine_that_leaves_nothing_fails_and_keeps_the_bodies()
    {
        var doc = WithRectangle(0, 0, 5, 5, out var sketch);
        var small = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = 5 });
        var big = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = 10 });
        var combine = doc.Root.Add(new CombineFeature { Target = small.Id, Tools = [big.Id], Operation = FeatureOperation.Cut });

        Assert.Contains("nothing", ErrorOf(doc, combine));
        Assert.Equal(2, doc.Regenerate().State.Bodies.Count);
    }

    [Fact]
    public void Trimming_a_polygon_side_leaves_the_other_sides_alone()
    {
        var doc = new Document();
        var editor = new SketchEditor(doc, doc.Root.Add(new SketchFeature()).Id) { Tool = SketchTool.Polygon };
        Click(editor, 30, 30);
        Click(editor, 50, 30);
        editor.Tool = SketchTool.Line;
        Click(editor, 43, 60);
        Click(editor, 43, 0);
        editor.Finish();
        var before = editor.Solution.Curves;
        var side = before.First(c => c.Value is LineCurve l && c.Key != before.Keys.Last() && SketchGeometry.Intersections(l, before[before.Keys.Last()]).Count > 0);
        var line = (LineCurve)side.Value;
        var outside = line.Start.X > line.End.X ? line.Start : line.End;

        Assert.True(editor.Trim(outside + (line.Start + line.End - outside - outside) * 0.02));

        foreach (var (id, curve) in before.Where(c => c.Key != side.Key && c.Value is LineCurve))
        {
            var now = (LineCurve)editor.Solution.Curves[id];
            Assert.True((now.Start - ((LineCurve)curve).Start).Length < 1e-5 && (now.End - ((LineCurve)curve).End).Length < 1e-5, id);
        }
    }

    [Fact]
    public void An_arc_whose_last_click_is_on_a_far_point_does_not_move_that_point()
    {
        var doc = new Document();
        var editor = new SketchEditor(doc, doc.Root.Add(new SketchFeature()).Id) { Tool = SketchTool.Circle };
        Click(editor, 20, 20);
        Click(editor, 23, 20);
        editor.Tool = SketchTool.Arc;
        Click(editor, 0, 0);
        Click(editor, 10, 0);
        Click(editor, 20, 20);

        var circle = Assert.IsType<CircleCurve>(editor.Solution.Curves["e1"]);
        Assert.Equal(3, circle.Radius, 1e-6);
        Assert.True((circle.Center - new Vec2(20, 20)).Length < 1e-6);
        Assert.Equal(10, Assert.IsType<ArcCurve>(editor.Solution.Curves["e2"]).Radius, 1e-6);
    }
}
