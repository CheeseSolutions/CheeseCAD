using CheeseCAD.Kernel;
using CheeseCAD.Model.Export;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Tests;

public sealed class ModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheesecad-model-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>width × depth rectangle sketch on XY, extruded by "height", top edges filleted.</summary>
    private static (Document Doc, SketchFeature Sketch, ExtrudeFeature Extrude, FilletFeature Fillet) Block()
    {
        var doc = new Document();
        doc.SetParameter("width", "40 mm");
        doc.SetParameter("depth", "30 mm");
        doc.SetParameter("height", "10 mm");
        var sketch = doc.Root.Add(new SketchFeature());
        Expr2[] corners = [(0, 0), ("width", 0), ("width", "depth"), (0, "depth")];
        for (var i = 0; i < 4; i++)
        {
            sketch.Entities.Add(new SketchLine { Id = sketch.NewEntityId(), Start = corners[i], End = corners[(i + 1) % 4] });
        }
        var extrude = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = "height" });
        var fillet = doc.Root.Add(new FilletFeature
        {
            Edges = new EdgesBetween(new NamedFaces($"{extrude.Id}/end"), new NamedFaces($"{extrude.Id}/side")),
            Radius = "2 mm",
        });
        return (doc, sketch, extrude, fillet);
    }

    private static void AssertOk(RegenResult result) =>
        Assert.False(result.HasErrors, string.Join("; ", result.Errors.Select(e => $"{e.Name}: {e.Message}")));

    [Fact]
    public void Block_regenerates_with_named_faces()
    {
        var (doc, _, extrude, fillet) = Block();

        var result = doc.Regenerate();

        AssertOk(result);
        var body = Assert.Single(result.State.Bodies);
        Assert.Equal("Body1", body.Name);
        Assert.True(body.Shape.IsValid);
        // 6 planar faces + 4 fillet strips along the top edges (mitred at the corners).
        Assert.Equal(10, body.Shape.Count(TopologyKind.Face));
        Assert.Equal(4, new NamedFaces($"{extrude.Id}/side").Resolve(result.StateAfter(extrude.Id)).Count());
        Assert.Contains(body.FaceNames, n => n.Contains($"{fillet.Id}/fillet"));
        Assert.Single(new NamedFaces($"{extrude.Id}/end").Resolve(result.State));
        Assert.Single(new NamedFaces($"{extrude.Id}/side/e1").Resolve(result.State));
    }

    [Fact]
    public void References_survive_parameter_changes()
    {
        var (doc, _, _, _) = Block();
        var before = doc.Regenerate().State.Bodies[0].Shape.Volume;

        doc.SetParameter("height", "25 mm");
        var after = doc.Regenerate();

        AssertOk(after);
        Assert.True(after.State.Bodies[0].Shape.Volume > before * 2);
        Assert.Equal(10, after.State.Bodies[0].Shape.Count(TopologyKind.Face));
    }

    [Fact]
    public void Unchanged_features_come_from_cache()
    {
        var (doc, _, _, fillet) = Block();
        doc.Regenerate();

        var again = doc.Regenerate();
        Assert.All(again.Features, f => Assert.True(f.FromCache));

        fillet.Radius = "3 mm";
        var edited = doc.Regenerate();
        Assert.True(edited.Features[0].FromCache);
        Assert.True(edited.Features[1].FromCache);
        Assert.False(edited.Features[2].FromCache);
    }

    [Fact]
    public void Failing_feature_is_reported_and_skipped()
    {
        var (doc, _, _, fillet) = Block();
        fillet.Radius = "50 mm";

        var result = doc.Regenerate();

        var error = Assert.Single(result.Errors);
        Assert.Equal(fillet.Id, error.FeatureId);
        Assert.Equal(6, Assert.Single(result.State.Bodies).Shape.Count(TopologyKind.Face));
    }

    [Fact]
    public void Cut_through_all_from_a_sketch_on_the_top_face_makes_a_hole()
    {
        var (doc, _, extrude, _) = Block();
        var holeSketch = doc.Root.Add(new SketchFeature { Plane = new FacePlane(new NamedFaces($"{extrude.Id}/end")) });
        holeSketch.Entities.Add(new SketchCircle { Id = holeSketch.NewEntityId(), Center = (20, 15), Radius = 4 });
        doc.Root.Add(new ExtrudeFeature
        {
            Profile = new ProfileRef { SketchId = holeSketch.Id },
            Extent = ExtentKind.ThroughAll,
            Flip = true,
            Operation = FeatureOperation.Cut,
        });

        var result = doc.Regenerate();

        AssertOk(result);
        var body = Assert.Single(result.State.Bodies);
        Assert.Contains(body.Faces, f => f.Type == SurfaceType.Cylinder && Math.Abs(f.Radius - 4) < 1e-9);
        var filled = result.StateAfter(doc.Root.Features[2].Id).Bodies[0].Shape.Volume;
        Assert.Equal(filled - Math.PI * 16 * 10, body.Shape.Volume, 1e-3);
    }

    [Fact]
    public void Profile_points_select_regions()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        Expr2[] corners = [(0, 0), (40, 0), (40, 30), (0, 30)];
        for (var i = 0; i < 4; i++)
        {
            sketch.Entities.Add(new SketchLine { Id = sketch.NewEntityId(), Start = corners[i], End = corners[(i + 1) % 4] });
        }
        sketch.Entities.Add(new SketchCircle { Id = sketch.NewEntityId(), Center = (20, 15), Radius = 5 });
        doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id, Points = [(2, 2)] }, Distance = 5 });

        var result = doc.Regenerate();

        AssertOk(result);
        Assert.Equal((40 * 30 - Math.PI * 25) * 5, result.State.Bodies[0].Shape.Volume, 1e-6);
    }

    [Fact]
    public void Shell_opens_the_top_and_names_inner_faces()
    {
        var (doc, _, extrude, fillet) = Block();
        doc.Root.Features.Remove(fillet);
        var shell = doc.Root.Add(new ShellFeature { OpenFaces = new NamedFaces($"{extrude.Id}/end"), Thickness = "2 mm" });

        var result = doc.Regenerate();

        AssertOk(result);
        Assert.Equal(40 * 30 * 10 - 36 * 26 * 8, result.State.Bodies[0].Shape.Volume, 1e-6);
        Assert.NotEmpty(new NamedFaces($"{shell.Id}/inner").Resolve(result.State));
    }

    [Fact]
    public void Revolve_around_a_construction_line()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature { Plane = PlaneRef.XZ });
        Expr2[] corners = [(5, 0), (10, 0), (10, 20), (5, 20)];
        for (var i = 0; i < 4; i++)
        {
            sketch.Entities.Add(new SketchLine { Id = sketch.NewEntityId(), Start = corners[i], End = corners[(i + 1) % 4] });
        }
        var axis = new SketchLine { Id = sketch.NewEntityId(), Start = (0, 0), End = (0, 10), Construction = true };
        sketch.Entities.Add(axis);
        doc.Root.Add(new RevolveFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Axis = new SketchLineAxis(sketch.Id, axis.Id) });

        var result = doc.Regenerate();

        AssertOk(result);
        Assert.Equal(Math.PI * (100 - 25) * 20, result.State.Bodies[0].Shape.Volume, 1e-6);
    }

    [Fact]
    public void Join_merges_into_existing_body_and_new_body_adds_one()
    {
        var (doc, sketch, _, fillet) = Block();
        doc.Root.Features.Remove(fillet);
        var boss = doc.Root.Add(new SketchFeature { Plane = PlaneRef.XY });
        boss.Entities.Add(new SketchCircle { Id = boss.NewEntityId(), Center = (20, 15), Radius = 3 });
        doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = boss.Id }, Distance = 15, Operation = FeatureOperation.Join });
        doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = 5, StartOffset = 40 });

        var result = doc.Regenerate();

        AssertOk(result);
        Assert.Equal(2, result.State.Bodies.Count);
        Assert.Equal(40 * 30 * 10 + Math.PI * 9 * 5, result.State.Bodies[0].Shape.Volume, 1e-6);
        Assert.Equal(40, result.State.Bodies[1].Shape.Bounds.Min.Z, 1e-9);
    }

    [Fact]
    public void Undo_and_redo_restore_the_document()
    {
        var (doc, _, extrude, _) = Block();
        doc.Transact("Change height", () => doc.SetParameter("height", "50 mm"));
        doc.Transact("Delete extrude", () => doc.Root.Features.RemoveAll(f => f.Id == extrude.Id));

        Assert.Equal(2, doc.Root.Features.Count);
        doc.Undo();
        Assert.Equal(3, doc.Root.Features.Count);
        doc.Undo();
        Assert.Equal("10 mm", doc.Parameters.Single(p => p.Name == "height").Expression.Text);
        doc.Redo();
        Assert.Equal("50 mm", doc.Parameters.Single(p => p.Name == "height").Expression.Text);
        Assert.Equal("Delete extrude", doc.RedoName);
    }

    [Fact]
    public void Save_and_load_round_trip_preserves_model_and_unknown_sections()
    {
        var (doc, _, _, _) = Block();
        var json = doc.ToJson().TrimEnd('}') + ", \"manufacture\": { \"setups\": [1, 2] } }";
        doc = Document.FromJson(json);
        var path = Path.Combine(_dir, "block.cheesecad");

        doc.Save(path);
        var loaded = Document.Load(path);

        Assert.Equal(doc.ToJson(), loaded.ToJson());
        Assert.Contains("\"manufacture\"", loaded.ToJson());
        var a = doc.Regenerate().State.Bodies[0].Shape.Volume;
        var b = loaded.Regenerate().State.Bodies[0].Shape.Volume;
        Assert.Equal(a, b, 1e-9);
        // New features get fresh ids after loading.
        Assert.Equal("f4", loaded.Root.Add(new OffsetPlaneFeature { Base = PlaneRef.XY }).Id);
    }

    [Fact]
    public void Exports_step_stl_and_watertight_3mf()
    {
        var (doc, _, _, _) = Block();
        var state = doc.Regenerate().State;

        foreach (var ext in new[] { ".step", ".stl", ".3mf" })
        {
            var path = Path.Combine(_dir, "block" + ext);
            Exporter.Export(state, path);
            Assert.True(new FileInfo(path).Length > 1000, ext);
        }

        var mesh = WeldedMesh.From(state.Bodies[0].Shape.Tessellate(0.01, 0.1));
        Assert.Equal(0, mesh.BoundaryEdgeCount());
        using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(_dir, "block.3mf"));
        Assert.NotNull(zip.GetEntry("3D/3dmodel.model"));
    }
}
