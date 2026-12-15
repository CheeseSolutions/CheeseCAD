using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Tests;

public sealed class FeatureEditingTests
{
    private const double BoxVolume = 40 * 30 * 10;

    /// <summary>A 40 × 30 × 10 box (f1 sketch, f2 extrude) and a sketch on its top with two points (f3).</summary>
    private static (Document Doc, SketchFeature Points) BoxWithPoints()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        Expr2[] corners = [(0, 0), (40, 0), (40, 30), (0, 30)];
        for (var i = 0; i < 4; i++)
        {
            sketch.Entities.Add(new SketchLine { Id = sketch.NewEntityId(), Start = corners[i], End = corners[(i + 1) % 4] });
        }
        doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = 10 });
        var points = doc.Root.Add(new SketchFeature { Plane = new FacePlane(new NamedFaces("f2/end")) });
        points.Entities.Add(new SketchPoint { Id = points.NewEntityId(), Position = (10, 10) });
        points.Entities.Add(new SketchPoint { Id = points.NewEntityId(), Position = (30, 10) });
        return (doc, points);
    }

    private static double Volume(RegenResult result) => result.State.Bodies.Sum(b => b.Shape.Volume);

    private static RegenResult Ok(Document doc)
    {
        var result = doc.Regenerate();
        Assert.False(result.HasErrors, string.Join("; ", result.Errors.Select(e => $"{e.Name}: {e.Message}")));
        return result;
    }

    [Fact]
    public void Through_holes_at_sketch_points()
    {
        var (doc, points) = BoxWithPoints();
        doc.Root.Add(new HoleFeature { SketchId = points.Id, Diameter = 3.4, Extent = ExtentKind.ThroughAll });

        var result = Ok(doc);

        Assert.Equal(BoxVolume - 2 * Math.PI * 1.7 * 1.7 * 10, Volume(result), 3);
        var body = result.State.Bodies.Single();
        Assert.Equal(2, body.FaceNames.Count(n => n.Contains("f4/wall")));
    }

    [Fact]
    public void Hole_without_a_position_asks_for_a_click()
    {
        var (doc, _) = BoxWithPoints();
        doc.Root.Add(new HoleFeature { SketchId = "" });

        var result = doc.Regenerate();

        Assert.StartsWith("No position yet", Assert.Single(result.Errors).Message);
    }

    [Fact]
    public void Counterbored_blind_holes()
    {
        var (doc, points) = BoxWithPoints();
        var hole = doc.Root.Add(new HoleFeature { SketchId = points.Id, Points = ["e1"], Depth = 8 });
        HolePresets.Apply(hole, HolePresets.All.Single(p => p.Name == "M3 socket head counterbore"));

        var removed = Math.PI * (1.7 * 1.7 * 8 + (3.25 * 3.25 - 1.7 * 1.7) * 3.3);
        Assert.Equal(BoxVolume - removed, Volume(Ok(doc)), 3);
    }

    [Fact]
    public void Countersunk_through_holes()
    {
        var (doc, points) = BoxWithPoints();
        var hole = doc.Root.Add(new HoleFeature { SketchId = points.Id, Points = ["e2"], Extent = ExtentKind.ThroughAll });
        HolePresets.Apply(hole, HolePresets.All.Single(p => p.Name == "M3 countersunk"));

        var (big, small, h) = (3.25, 1.7, 1.55);
        var removed = Math.PI * small * small * 10 + Math.PI * h / 3 * (big * big + big * small + small * small) - Math.PI * small * small * h;
        Assert.Equal(BoxVolume - removed, Volume(Ok(doc)), 3);
    }

    [Fact]
    public void Heat_set_insert_preset_sets_a_blind_depth()
    {
        var hole = new HoleFeature { SketchId = "x", Extent = ExtentKind.ThroughAll };
        HolePresets.Apply(hole, HolePresets.All.Single(p => p.Name == "M3 heat-set insert"));
        Assert.Equal(ExtentKind.Distance, hole.Extent);
        Assert.Equal("4 mm", hole.Diameter.Text);
        Assert.Equal("6 mm", hole.Depth.Text);
    }

    [Fact]
    public void Linear_pattern_joins_copies()
    {
        var (doc, _) = BoxWithPoints();
        doc.Root.Add(new PatternFeature { Bodies = ["f2"], Axis = AxisRef.X, Count = 3, Spacing = 50 });

        var result = Ok(doc);

        var body = Assert.Single(result.State.Bodies);
        Assert.Equal(3 * BoxVolume, body.Shape.Volume, 3);
        Assert.Equal(140, body.Shape.Bounds.Max.X, 6);
        Assert.Equal(3, body.FaceNames.Count(n => n.Contains("f2/end")));
    }

    [Fact]
    public void Circular_pattern_as_new_bodies()
    {
        var (doc, _) = BoxWithPoints();
        doc.Root.Add(new PatternFeature { Bodies = ["f2"], Kind = PatternKind.Circular, Axis = AxisRef.Z, Count = 4, Join = false });

        var result = Ok(doc);

        Assert.Equal(4, result.State.Bodies.Count);
        Assert.All(result.State.Bodies, b => Assert.Equal(BoxVolume, b.Shape.Volume, 3));
        Assert.Equal(-40, result.State.Bounds!.Value.Min.X, 6);
    }

    [Fact]
    public void Mirror_joins_the_image()
    {
        var (doc, _) = BoxWithPoints();
        doc.Root.Add(new MirrorFeature { Bodies = ["f2"], Plane = PlaneRef.YZ });

        var body = Assert.Single(Ok(doc).State.Bodies);
        Assert.Equal(2 * BoxVolume, body.Shape.Volume, 3);
        Assert.Equal(-40, body.Shape.Bounds.Min.X, 6);
    }

    [Fact]
    public void Marker_rolls_back_and_new_features_go_there()
    {
        var (doc, points) = BoxWithPoints();
        doc.Root.Add(new HoleFeature { SketchId = points.Id, Extent = ExtentKind.ThroughAll });
        doc.Root.Marker = 3;

        var result = Ok(doc);
        Assert.Equal(3, result.Features.Count);
        Assert.Equal(BoxVolume, Volume(result), 6);

        var plane = doc.Root.Add(new OffsetPlaneFeature { Base = PlaneRef.XY, Offset = 5 });
        Assert.Equal(3, doc.Root.Features.IndexOf(plane));
        Assert.Equal(4, doc.Root.Marker);

        doc.Root.Marker = null;
        Assert.True(Volume(Ok(doc)) < BoxVolume);
    }

    [Fact]
    public void Moving_respects_dependencies()
    {
        var (doc, points) = BoxWithPoints();
        var hole = doc.Root.Add(new HoleFeature { SketchId = points.Id, Extent = ExtentKind.ThroughAll });
        var plane = doc.Root.Add(new OffsetPlaneFeature { Base = PlaneRef.XY, Offset = 5 });

        Assert.Equal(["f3"], doc.Root.References(hole));
        Assert.Equal(["f2"], doc.Root.References(points));
        var e = Assert.Throws<ModelException>(() => doc.Root.Move(hole.Id, 1));
        Assert.Contains("uses", e.Message);
        Assert.Throws<ModelException>(() => doc.Root.Move("f1", 3));

        doc.Root.Move(plane.Id, 0);
        Assert.Equal(plane, doc.Root.Features[0]);
        Ok(doc);
    }

    [Fact]
    public void Dialog_edits_commit_as_one_step_or_revert()
    {
        var (doc, points) = BoxWithPoints();
        var before = doc.Snapshot();
        var hole = doc.Root.Add(new HoleFeature { SketchId = points.Id });
        hole.Diameter = 5;
        hole.Depth = 4;
        doc.CommitSince("Hole", before);

        Assert.Equal("Hole", doc.UndoName);
        doc.Undo();
        Assert.Equal(3, doc.Root.Features.Count);

        var again = doc.Snapshot();
        doc.Root.Add(new HoleFeature { SketchId = points.Id });
        doc.Revert(again);
        Assert.Equal(3, doc.Root.Features.Count);
    }

    [Fact]
    public void Measure_distance_angle_and_hole_diameter()
    {
        var (doc, points) = BoxWithPoints();
        doc.Root.Add(new HoleFeature { SketchId = points.Id, Extent = ExtentKind.ThroughAll });
        var body = Ok(doc).State.Bodies.Single();
        var top = body.FaceNames.Select((n, i) => (n, i)).Single(x => x.n.Contains("f2/end")).i;
        var bottom = body.FaceNames.Select((n, i) => (n, i)).Single(x => x.n.Contains("f2/start")).i;
        var walls = body.FaceNames.Select((n, i) => (n, i)).Where(x => x.n.Contains("f4/wall")).Select(x => x.i).ToList();

        var distance = Measure.Of([new MeasureTarget(body, TopologyKind.Face, top), new MeasureTarget(body, TopologyKind.Face, bottom)]);
        Assert.Contains(("Distance", "10 mm"), distance);
        Assert.Contains(("Angle", "0°"), distance);

        var holes = Measure.Of([new MeasureTarget(body, TopologyKind.Face, walls[0]), new MeasureTarget(body, TopologyKind.Face, walls[1])]);
        Assert.Contains(("Axis to axis", "20 mm"), holes);
        Assert.Contains(("Angle", "0°"), holes);
        Assert.Contains(("Diameter", "3.4 mm"), Measure.Of([new MeasureTarget(body, TopologyKind.Face, walls[0])]));
        Assert.Contains(Measure.Of([MeasureTarget.Whole(body)]), l => l.Label == "Volume");
    }

    [Fact]
    public void Measure_graphics_draw_the_distance_and_the_box()
    {
        var (doc, points) = BoxWithPoints();
        doc.Root.Add(new HoleFeature { SketchId = points.Id, Extent = ExtentKind.ThroughAll });
        var body = Ok(doc).State.Bodies.Single();
        var walls = body.FaceNames.Select((n, i) => (n, i)).Where(x => x.n.Contains("f4/wall")).Select(x => x.i).ToList();

        var holes = Measure.Graphics([new MeasureTarget(body, TopologyKind.Face, walls[0]), new MeasureTarget(body, TopologyKind.Face, walls[1])]);
        Assert.Equal(MeasureLineKind.Main, holes[0].Kind);
        Assert.Contains(holes, g => g.Label == "axes 20 mm");

        var box = Measure.Graphics([MeasureTarget.Whole(body)]);
        Assert.Equal(12, box.Count);
        Assert.Equal(["40 mm", "30 mm", "10 mm"], box.Where(g => g.Label is not null).Select(g => g.Label));
    }

    [Fact]
    public void Renamed_bodies_keep_their_name_without_rebuilding()
    {
        var (doc, _) = BoxWithPoints();
        Assert.Equal("Body1", Ok(doc).State.Bodies.Single().Name);

        doc.Transact("Rename", () => doc.Root.BodyNames = new() { ["f2"] = "Lid" });
        var result = Ok(doc);

        Assert.Equal("Lid", result.State.Bodies.Single().Name);
        Assert.All(result.Features, f => Assert.True(f.FromCache));
        Assert.Equal("Lid", Document.FromJson(doc.ToJson()).Regenerate().State.Bodies.Single().Name);
    }

    [Fact]
    public void Picked_faces_and_edges_become_exact_named_references()
    {
        var (doc, _) = BoxWithPoints();
        doc.Root.Add(new PatternFeature { Bodies = ["f2"], Axis = AxisRef.X, Count = 2, Spacing = 50 });
        var state = Ok(doc).State;
        var body = state.Bodies.Single();

        for (var i = 0; i < body.Faces.Count; i++)
        {
            var query = PickQueries.Face(state, body.Id, i);
            Assert.NotNull(query);
            Assert.Equal(i, Assert.Single(query.Resolve(state)).Index);
        }
        var resolved = 0;
        for (var i = 0; i < body.Edges.Count; i++)
        {
            if (PickQueries.Edge(state, body.Id, i) is { } query)
            {
                Assert.Equal(i, Assert.Single(query.Resolve(state)).Index);
                resolved++;
            }
        }
        Assert.Equal(body.Edges.Count, resolved);
    }

    /// <summary>Two overlapping boxes as separate bodies (f2, f3), and a third on the same profile that joins or cuts (f4).</summary>
    private static (Document Doc, ExtrudeFeature Last) ThreeBoxes(FeatureOperation operation)
    {
        var (doc, _) = BoxWithPoints();
        var profile = ((ExtrudeFeature)doc.Root.Find("f2")!).Profile;
        foreach (var feature in doc.Root.Features.Where(f => f.Id is not ("f1" or "f2")).ToList())
        {
            doc.Root.Features.Remove(feature);
        }
        doc.Root.Add(new ExtrudeFeature { Profile = profile, Distance = 4 });
        var last = doc.Root.Add(new ExtrudeFeature { Profile = profile, Distance = 20, Operation = operation });
        return (doc, last);
    }

    [Fact]
    public void Excluded_bodies_are_left_alone()
    {
        var (doc, last) = ThreeBoxes(FeatureOperation.Join);
        Assert.Single(Ok(doc).State.Bodies);

        last.ExcludedBodies = ["f2", "gone"];
        var before = doc.Regenerate().StateAfter(doc.Root.Features[^2].Id).GetBody("f2").Shape.Volume;
        var state = Ok(doc).State;
        Assert.Equal(2, state.Bodies.Count);
        Assert.Equal(before, state.GetBody("f2").Shape.Volume, 6);
        Assert.Equal(2, Ok(Document.FromJson(doc.ToJson())).State.Bodies.Count);

        // Bodies chosen by hand win.
        last.Participants = ["f2"];
        Assert.Equal(before, 0.5 * Ok(doc).State.GetBody("f2").Shape.Volume, 6);
    }

    [Fact]
    public void Cutting_only_excluded_bodies_says_so()
    {
        var (doc, last) = ThreeBoxes(FeatureOperation.Cut);
        last.ExcludedBodies = [.. doc.Root.Features.SkipLast(1).Select(f => f.Id)];
        var error = Assert.Single(doc.Regenerate().Errors);
        Assert.Contains("leaves out", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Leaving_a_body_out_is_not_a_reference_to_it()
    {
        var (doc, last) = ThreeBoxes(FeatureOperation.Join);
        last.ExcludedBodies = ["f2"];
        Assert.DoesNotContain("f2", doc.Root.References(last));
        last.Participants = ["f2"];
        Assert.Contains("f2", doc.Root.References(last));
    }
}
