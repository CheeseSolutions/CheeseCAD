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
    public void Distance_between_concentric_circles_sets_the_wall()
    {
        var d = new Design();
        d.Extrude(d.Sketch(Plane.XY, s =>
        {
            var inner = s.Circle(0, 0, 10);
            var outer = s.Circle(0, 0, 15);
            s.Concentric(inner, outer);
            s.Fix(inner);
            s.Distance(inner, outer, 2);
        }), 10);

        // The extrusion fills both regions (the ring and the inner disc): a solid disc of the outer radius, 10 + 2.
        Assert.Equal(Math.PI * 12 * 12 * 10, d.Build().Bodies.Single().Volume, 1e-6);
        Assert.Throws<ArgumentException>(() => d.Sketch(Plane.XY, s => s.Distance(s.Line(0, 0, 1, 0), s.Circle(0, 0, 1), 1)));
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
        var path = Path.Combine(Path.GetTempPath(), $"cheesecad-api-{Guid.NewGuid():N}.cheesecad");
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

    [Fact]
    public void Rough_sketch_made_exact_by_constraints_and_parameter_dimensions()
    {
        var d = new Design();
        var w = d.Parameter("w", 30.Mm());
        Sketch? sketch = null;
        var profile = d.Sketch(Plane.XY, s =>
        {
            sketch = s;
            var l = s.Polygon((1, -1), (28, 2), (14, 17));
            s.Coincident(l[0].Start, s.Origin);
            s.Horizontal(l[0]);
            s.Length(l[0], w);
            s.Equal(l[0], l[1]);
            s.Equal(l[1], l[2]);
        });
        d.Extrude(profile, 1);

        var result = d.Build();

        Assert.Equal(0, result.SketchStatus(sketch!).DegreesOfFreedom);
        Assert.Equal(Math.Sqrt(3) / 4 * 30 * 30, result.Bodies.Single().Volume, 1e-6);
        var bigger = d.Build(parameterOverrides: new Dictionary<string, Expr> { ["w"] = "40 mm" });
        Assert.Equal(Math.Sqrt(3) / 4 * 40 * 40, bigger.Bodies.Single().Volume, 1e-6);
    }

    [Fact]
    public void Shape_helpers_come_with_their_constraints()
    {
        var d = new Design();
        Sketch? sketch = null;
        d.Extrude(d.Sketch(Plane.XY, s =>
        {
            sketch = s;
            var r = s.RoundedRectangle(0, 0, 40, 20, 5);
            // Pin it down: corner position, size and radius.
            s.Radius(r.Corners[0], 5);
            s.Length(r.Bottom, 30);
            s.Length(r.Left, 10);
            s.HorizontalDistance(s.Origin, r.Left.Start, 0);
            s.VerticalDistance(s.Origin, r.Bottom.Start, 0);
        }), 1);

        var result = d.Build();

        Assert.Equal(0, result.SketchStatus(sketch!).DegreesOfFreedom);
        Assert.Equal(40 * 20 - (4 - Math.PI) * 25, result.Bodies.Single().Volume, 1e-6);
    }

    [Fact]
    public void Conflicting_constraints_fail_the_sketch()
    {
        var d = new Design();
        var profile = d.Sketch(Plane.XY, s =>
        {
            var r = s.Rectangle(0, 0, 10, 10);
            s.Length(r.Bottom, 10);
            s.Length(r.Top, 12);
        });
        d.Extrude(profile, 1);

        var e = Assert.Throws<DesignException>(() => d.Build());
        Assert.Contains("over-constrained", e.Message);
    }

    [Fact]
    public void Constraints_across_sketches_are_rejected()
    {
        var d = new Design();
        SketchLineRef? first = null;
        d.Sketch(Plane.XY, s => first = s.Line(0, 0, 1, 0));

        Assert.Throws<ArgumentException>(() => d.Sketch(Plane.XY, s => s.Horizontal(first!)));
    }

    [Fact]
    public void Holes_patterns_and_mirror_from_scripts()
    {
        var d = new Design();
        var plate = d.Extrude(d.Sketch(Plane.XY, s => s.Rectangle(0, 0, 40, 30)), 5);
        var top = d.Sketch(plate.EndFaces, s =>
        {
            s.Point(10, 10);
            s.Point(30, 10);
        });
        d.Hole(top, "M3 heat-set insert");
        d.LinearPattern(Axis.Y, 2, 40, true, plate.Body);
        d.Mirror(Plane.YZ, true, plate.Body);

        var body = d.Build().Bodies.Single();
        var insert = Math.PI * 2 * 2 * 5; // 6 mm deep insert hole, clipped by the 5 mm plate
        Assert.Equal(4 * (40 * 30 * 5 - 2 * insert), body.Volume, 1e-3);
        Assert.Throws<ArgumentException>(() => d.Hole(top, "M7 nonsense"));
    }

    [Fact]
    public void Imported_step_can_be_modified_and_exported_watertight()
    {
        var dir = Directory.CreateTempSubdirectory("cheesecad-api-").FullName;
        try
        {
            var source = new Design();
            source.Extrude(source.Sketch(Plane.XY, s => s.Rectangle(0, 0, 20, 20)), 10);
            source.Export(Path.Combine(dir, "part.step"));

            var d = new Design();
            var part = d.Import(Path.Combine(dir, "part.step"), z: 5);
            d.Fillet(part.Body.Edges, 1);
            d.Build();
            var files = Model.Export.Exporter.Export(d.Document.Regenerate().State, Path.Combine(dir, "out.stl"));

            Assert.True(Assert.Single(files).Watertight);
            Assert.True(new FileInfo(Path.Combine(dir, "out.stl")).Length > 84);
            Assert.Equal(5, d.Build().Bodies.Single().Bounds.Min.Z, 6);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
