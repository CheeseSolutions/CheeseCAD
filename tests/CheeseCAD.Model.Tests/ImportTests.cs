using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Model.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheesecad-import-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Step(string name, params Shape[] solids)
    {
        var path = Path.Combine(_dir, name);
        using var shape = solids.Length == 1 ? solids[0].Transformed(Transform3.Identity) : Shape.Compound(solids);
        shape.WriteStep(path);
        return path;
    }

    [Theory]
    [InlineData("design.cheesecad")]
    [InlineData("design.json")]
    public void Imported_step_survives_save_and_load_without_the_source(string fileName)
    {
        var step = Step("part.step", Shape.Box(Vec3.Zero, 10, 20, 30));
        var doc = new Document();
        var import = doc.Root.Add(ImportFeature.FromFile(doc, step));
        import.OffsetZ = 5;
        var saved = Path.Combine(_dir, fileName);
        doc.Save(saved);
        File.Delete(step);

        var loaded = Document.Load(saved);
        var result = loaded.Regenerate();

        Assert.False(result.HasErrors, string.Join("; ", result.Errors.Select(e => e.Message)));
        var body = Assert.Single(result.State.Bodies);
        Assert.Equal(6000, body.Shape.Volume, 3);
        Assert.Equal(5, body.Shape.Bounds.Min.Z, 6);
        Assert.Equal("part", loaded.Root.Features[0].Name);
        Assert.Equal(6, body.FaceNames.Count(n => n.Any(x => x.StartsWith("f1/face", StringComparison.Ordinal))));
    }

    [Fact]
    public void Each_solid_becomes_a_body_and_features_can_use_them()
    {
        var step = Step("two.step", Shape.Box(Vec3.Zero, 10, 10, 10), Shape.Box(new Vec3(5, 0, 0), 10, 10, 10));
        var doc = new Document();
        doc.Root.Add(ImportFeature.FromFile(doc, step));
        doc.Root.Add(new CombineFeature { Target = "f1.1", Tools = ["f1.2"] });

        var body = Assert.Single(doc.Regenerate().State.Bodies);
        Assert.Equal(1500, body.Shape.Volume, 3);
    }

    [Fact]
    public void Unreferenced_attachments_are_not_saved()
    {
        var doc = new Document();
        doc.Transact("Import", () => doc.Root.Add(ImportFeature.FromFile(doc, Step("a.step", Shape.Box(Vec3.Zero, 1, 1, 1)))));
        doc.Undo();
        var saved = Path.Combine(_dir, "empty.cheesecad");
        doc.Save(saved);
        Assert.Empty(Document.Load(saved).Attachments.Names);
    }

    [Fact]
    public void Unsupported_files_are_refused()
    {
        var path = Path.Combine(_dir, "mesh.stl");
        File.WriteAllText(path, "solid x\nendsolid x\n");
        Assert.Throws<ModelException>(() => ImportFeature.FromFile(new Document(), path));
    }
}
