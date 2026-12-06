using CheeseCAD.Model;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Api.Tests;

public sealed class ScriptTests
{
    private const string Pegs = """
        var n = Count("count", 3);
        var size = Length("size", 10);
        for (var i = 0; i < n; i++)
        {
            Add(Shape.Box(V(i * 2 * size, 0, 0), size, size, size));
        }
        """;

    [Fact]
    public void Script_inputs_default_or_come_from_parameters()
    {
        var d = new Design();
        d.Parameter("peg", 5.Mm());
        d.Script(Pegs);
        Assert.Equal(3, d.Build().Bodies.Count);
        Assert.Equal(3000, d.Build().Bodies.Sum(b => b.Volume), 1e-6);

        var script = (ScriptFeature)d.Document.Root.Features[^1];
        script.Inputs["count"] = 2;
        script.Inputs["size"] = "peg * 2";
        Assert.Equal(2 * 1000, d.Build().Bodies.Sum(b => b.Volume), 1e-6);
        Assert.Equal(["count", "size"], script.DeclaredInputs().Select(i => i.Name));
    }

    [Fact]
    public void Script_can_cut_existing_bodies_with_math()
    {
        var d = new Design();
        d.Extrude(d.Sketch(Plane.XY, s => s.Rectangle(0, 0, 20, 20)), 10);
        d.Script("""
            var r = Length("radius", 2);
            Add(Shape.Cylinder(V(10, 10, -1), V(0, 0, 1), r, 12));
            Warn($"area {PI * Pow(r, 2):F1}");
            """, Operation.Cut);

        var result = d.Build();
        Assert.Equal(4000 - Math.PI * 4 * 10, result.Bodies.Single().Volume, 1e-3);
        Assert.Contains(d.Document.Regenerate().Features, f => f.Message == "area 12.6");
    }

    [Fact]
    public void Errors_name_the_line()
    {
        var d = new Design();
        d.Script("var x = 1;\nAdd(Shape.Box(V(0, 0, 0), x, 1, undefinedThing));");
        d.Script("""
            var size = 1;
            var boxes = new List<Shape>();
            Add(boxes[size]);
            """);
        var statuses = d.Document.Regenerate().Features;

        Assert.Contains("line 2", statuses[0].Message);
        Assert.Contains("undefinedThing", statuses[0].Message);
        Assert.Contains("line 3", statuses[1].Message);
    }

    [Fact]
    public void Scripts_from_files_run_only_when_trusted()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cheesecad-script-{Guid.NewGuid():N}.cheesecad");
        try
        {
            var doc = new Document();
            // Code nobody in this process trusted yet.
            doc.Root.Add(new ScriptFeature { Code = $"Add(Shape.Box(V(0, 0, 0), 1, 2, 3)); // {Guid.NewGuid()}" });
            doc.Save(path);

            var opened = Design.Open(path);
            var status = opened.Build(throwOnError: false);
            Assert.Contains("not trusted", opened.Document.Regenerate().Features.Single().Message);
            Assert.Single(ScriptRuntime.Untrusted(opened.Document));

            opened.TrustScripts();
            Assert.Equal(6, opened.Build().Bodies.Single().Volume, 1e-6);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
