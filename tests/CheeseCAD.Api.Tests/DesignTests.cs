using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Expressions;

namespace CheeseCAD.Api.Tests;

public sealed class DesignTests
{
    [Theory]
    [InlineData("a", "b", "+", "a + b")]
    [InlineData("a + b", "c", "*", "(a + b) * c")]
    [InlineData("a", "b - c", "-", "a - (b - c)")]
    [InlineData("a * b", "c", "/", "a * b / c")]
    [InlineData("a", "b * c", "/", "a / (b * c)")]
    [InlineData("2", "1e-3", "+", "2 + 1e-3")]
    public void Expression_arithmetic_builds_minimal_text(string a, string b, string op, string expected)
    {
        Expr x = a, y = b;
        var result = op switch { "+" => x + y, "-" => x - y, "*" => x * y, _ => x / y };
        Assert.Equal(expected, result.Text);
    }

    [Fact]
    public void Parameters_drive_geometry_and_stay_parametric()
    {
        var d = new Design();
        var size = d.Parameter("size", 20.Mm());
        var cube = d.Extrude(d.Sketch(Plane.XY, s => s.CenterRectangle(0, 0, size, size)), size / 2);

        Assert.Equal(20 * 20 * 10, d.Build().Bodies.Single().Volume, 1e-6);
        Assert.Equal(30 * 30 * 15, d.Build(parameterOverrides: new Dictionary<string, Expr> { ["size"] = "30 mm" }).Bodies.Single().Volume, 1e-6);
        Assert.Equal("size / 2", ((Model.Features.ExtrudeFeature)cube.Feature).Distance.Text);
    }

    [Fact]
    public void Feature_faces_and_edges_are_selectable()
    {
        var d = new Design();
        var cube = d.Extrude(d.Sketch(Plane.XY, s => s.Rectangle(0, 0, 10, 10)), 10);
        d.Fillet(cube.EndFaces.Edges, 1);
        d.Chamfer(cube.StartFaces.EdgesWith(cube.SideFaces), 0.5);

        var body = d.Build().Bodies.Single();

        Assert.Equal(6 + 4 + 4, body.Shape.Count(TopologyKind.Face));
    }

    [Fact]
    public void Slot_and_profile_selection()
    {
        var d = new Design();
        var sketch = d.Sketch(Plane.XY, s =>
        {
            s.Rectangle(0, 0, 40, 20);
            s.Slot(10, 10, 30, 10, 6);
        });
        d.Extrude(sketch.ProfileAt(2, 2), 5);

        var volume = d.Build().Bodies.Single().Volume;

        var slotArea = 20 * 6 + Math.PI * 9;
        Assert.Equal((40 * 20 - slotArea) * 5, volume, 1e-6);
    }

    [Fact]
    public void Diagonal_slot()
    {
        var d = new Design();
        d.Extrude(d.Sketch(Plane.XY, s => s.Slot(0, 0, 30, 40, 10)), 1);

        Assert.Equal(50 * 10 + Math.PI * 25, d.Build().Bodies.Single().Volume, 1e-6);
    }

    [Fact]
    public void Sketch_on_a_face_and_cut_through()
    {
        var d = new Design();
        var block = d.Extrude(d.Sketch(Plane.XY, s => s.Rectangle(0, 0, 30, 30)), 10);
        var holes = d.Sketch(block.EndFaces, s => s.Circle(15, 15, 3));
        d.ExtrudeThroughAll(holes, flip: true);

        var body = d.Build().Bodies.Single();

        Assert.Equal(30 * 30 * 10 - Math.PI * 9 * 10, body.Volume, 1e-6);
    }

    [Fact]
    public void Revolve_around_sketch_line()
    {
        var d = new Design();
        SketchCurveRef? axis = null;
        var sketch = d.Sketch(Plane.XZ, s =>
        {
            s.Rectangle(5, 0, 5, 20);
            axis = s.Line(0, 0, 0, 1, construction: true);
        });
        d.Revolve(sketch, axis!, 180.Deg());

        Assert.Equal(Math.PI * (100 - 25) * 20 / 2, d.Build().Bodies.Single().Volume, 1e-6);
    }

    [Fact]
    public void Build_errors_name_the_failing_feature()
    {
        var d = new Design();
        var cube = d.Extrude(d.Sketch(Plane.XY, s => s.Rectangle(0, 0, 10, 10)), 10);
        d.Fillet(cube.EndFaces.Edges, 20);

        var e = Assert.Throws<DesignException>(() => d.Build());
        Assert.Equal("Fillet1", Assert.Single(e.Errors).Name);
    }

    [Fact]
    public void Saved_design_reopens_identically()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cheesecad-api-{Guid.NewGuid():N}.cheese");
        try
        {
            var d = new Design();
            var w = d.Parameter("w", 12);
            d.Extrude(d.Sketch(Plane.XY, s => s.CenterRoundedRectangle(0, 0, w, w, 2)), 3);
            d.Save(path);

            var reopened = Design.Open(path);

            Assert.Equal(d.Build().Bodies.Single().Volume, reopened.Build().Bodies.Single().Volume, 1e-9);
            Assert.Equal(d.Document.ToJson(), reopened.Document.ToJson());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
