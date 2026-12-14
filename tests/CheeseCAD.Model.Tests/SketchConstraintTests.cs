using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Tests;

public sealed class SketchConstraintTests
{
    private const double Tolerance = 1e-6;

    /// <summary>
    /// A deliberately sloppy quad, made an exact w × h rectangle with its lower-left
    /// corner on the origin purely by constraints and dimensions.
    /// </summary>
    private static (Document Doc, SketchFeature Sketch, ExtrudeFeature Extrude, SketchConstraint Width) ConstrainedRectangle()
    {
        var doc = new Document();
        doc.SetParameter("w", "40 mm");
        doc.SetParameter("h", "w / 2");
        var sketch = doc.Root.Add(new SketchFeature());
        Expr2[] corners = [(1, -2), (37, 3), (44, 18), (-3, 25)];
        var lines = new string[4];
        for (var i = 0; i < 4; i++)
        {
            lines[i] = sketch.NewEntityId();
            sketch.Entities.Add(new SketchLine { Id = lines[i], Start = corners[i], End = corners[(i + 1) % 4] });
        }
        for (var i = 0; i < 4; i++)
        {
            sketch.Constraints.Add(new CoincidentConstraint { Id = sketch.NewConstraintId(), A = $"{lines[i]}.end", B = $"{lines[(i + 1) % 4]}.start" });
        }
        sketch.Constraints.Add(new HorizontalConstraint { Id = sketch.NewConstraintId(), A = lines[0] });
        sketch.Constraints.Add(new VerticalConstraint { Id = sketch.NewConstraintId(), A = lines[1] });
        sketch.Constraints.Add(new HorizontalConstraint { Id = sketch.NewConstraintId(), A = lines[2] });
        sketch.Constraints.Add(new VerticalConstraint { Id = sketch.NewConstraintId(), A = lines[3] });
        sketch.Constraints.Add(new CoincidentConstraint { Id = sketch.NewConstraintId(), A = $"{lines[0]}.start", B = "origin" });
        var width = new DistanceDimension { Id = sketch.NewConstraintId(), A = $"{lines[0]}.start", B = $"{lines[0]}.end", Value = "w" };
        sketch.Constraints.Add(width);
        sketch.Constraints.Add(new DistanceDimension { Id = sketch.NewConstraintId(), A = $"{lines[1]}.start", B = $"{lines[1]}.end", Value = "h" });
        var extrude = doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = sketch.Id }, Distance = 10 });
        return (doc, sketch, extrude, width);
    }

    private static SketchResult SketchOf(RegenResult result, SketchFeature sketch) => result.State.Sketches[sketch.Id];

    private static void AssertNear(Vec2 expected, Vec2 actual)
    {
        Assert.Equal(expected.X, actual.X, Tolerance);
        Assert.Equal(expected.Y, actual.Y, Tolerance);
    }

    [Fact]
    public void Constraints_and_dimensions_drive_a_fully_constrained_rectangle()
    {
        var (doc, sketch, _, _) = ConstrainedRectangle();

        var result = doc.Regenerate();

        Assert.False(result.HasErrors, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, SketchOf(result, sketch).Solution!.DegreesOfFreedom);
        var top = (LineCurve)SketchOf(result, sketch).Curves["e3"];
        AssertNear(new Vec2(40, 20), top.Start);
        AssertNear(new Vec2(0, 20), top.End);
        Assert.Equal(40 * 20 * 10, result.State.Bodies.Single().Shape.Volume, 1e-6);
    }

    [Fact]
    public void Changing_a_parameter_re_solves_the_sketch_and_keeps_face_names()
    {
        var (doc, _, extrude, _) = ConstrainedRectangle();
        doc.Regenerate();

        doc.SetParameter("w", "60 mm");
        var result = doc.Regenerate();

        Assert.Equal(60 * 30 * 10, result.State.Bodies.Single().Shape.Volume, 1e-6);
        var right = Assert.Single(new NamedFaces($"{extrude.Id}/side/e2").Resolve(result.State));
        Assert.Equal(60, right.Info.Center.X, Tolerance);
    }

    [Fact]
    public void Dimension_parameter_dependencies_invalidate_the_cache()
    {
        var (doc, sketch, _, _) = ConstrainedRectangle();
        doc.Regenerate();
        doc.SetParameter("w", "50 mm");

        var result = doc.Regenerate();

        Assert.False(result.Features.Single(f => f.FeatureId == sketch.Id).FromCache);
    }

    [Fact]
    public void Conflicting_dimensions_fail_the_sketch_and_name_the_constraints()
    {
        var (doc, sketch, _, width) = ConstrainedRectangle();
        var extra = new HorizontalDistanceDimension { Id = sketch.NewConstraintId(), A = "e1.start", B = "e1.end", Value = 30 };
        sketch.Constraints.Add(extra);

        var result = doc.Regenerate();

        var error = Assert.Single(result.Errors, e => e.FeatureId == sketch.Id);
        Assert.Contains("over-constrained", error.Message);
        Assert.Contains(extra.Id, error.Message);
    }

    [Fact]
    public void Redundant_constraints_are_a_warning()
    {
        var (doc, sketch, _, _) = ConstrainedRectangle();
        var parallel = new ParallelConstraint { Id = sketch.NewConstraintId(), A = "e1", B = "e3" };
        sketch.Constraints.Add(parallel);

        var result = doc.Regenerate();

        Assert.False(result.HasErrors, string.Join("; ", result.Errors.Select(e => e.Message)));
        var status = result.Features.Single(f => f.FeatureId == sketch.Id);
        Assert.Equal(FeatureState.Warning, status.State);
        Assert.Contains("Redundant", status.Message);
        Assert.Contains($"parallel ({parallel.Id})", status.Message);
        Assert.Single(result.State.Bodies);
    }

    [Fact]
    public void Under_constrained_sketch_reports_remaining_freedom()
    {
        var (doc, sketch, _, width) = ConstrainedRectangle();
        sketch.Constraints.Remove(width);

        var result = doc.Regenerate();

        Assert.Equal(1, SketchOf(result, sketch).Solution!.DegreesOfFreedom);
    }

    [Fact]
    public void Constrained_slot_with_tangent_arcs()
    {
        var doc = new Document();
        var s = doc.Root.Add(new SketchFeature());
        // Rough slot around centres (0,0) and (30,0), radius ~4.
        s.Entities.Add(new SketchLine { Id = "e1", Start = (1, 4.5), End = (29, 3.5) });
        s.Entities.Add(new SketchArc { Id = "e2", Center = (31, 1), Radius = 4, StartAngle = -90, EndAngle = 90 });
        s.Entities.Add(new SketchLine { Id = "e3", Start = (29, -4.2), End = (0, -3.8) });
        s.Entities.Add(new SketchArc { Id = "e4", Center = (-1, 0.5), Radius = 4.4, StartAngle = 90, EndAngle = 270 });
        s.NextEntityNumber = 5;
        void C(SketchConstraint c) => s.Constraints.Add(c);
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e1.end", B = "e2.end" });
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e2.start", B = "e3.start" });
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e3.end", B = "e4.end" });
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e4.start", B = "e1.start" });
        foreach (var (a, b) in new[] { ("e1", "e2"), ("e2", "e3"), ("e3", "e4"), ("e4", "e1") })
        {
            C(new TangentConstraint { Id = s.NewConstraintId(), A = a, B = b });
        }
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e4.center", B = "origin" });
        C(new PointOnConstraint { Id = s.NewConstraintId(), Point = "e2.center", Curve = "x-axis" });
        C(new EqualConstraint { Id = s.NewConstraintId(), A = "e2", B = "e4" });
        C(new DistanceDimension { Id = s.NewConstraintId(), A = "e4.center", B = "e2.center", Value = 30 });
        C(new DiameterDimension { Id = s.NewConstraintId(), Curve = "e2", Value = 8 });
        doc.Root.Add(new ExtrudeFeature { Profile = new ProfileRef { SketchId = s.Id }, Distance = 2 });

        var result = doc.Regenerate();

        Assert.False(result.HasErrors, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, result.State.Sketches[s.Id].Solution!.DegreesOfFreedom);
        Assert.Equal((30 * 8 + Math.PI * 16) * 2, result.State.Bodies.Single().Shape.Volume, 1e-5);
    }

    [Fact]
    public void Symmetric_midpoint_angle_and_axis_distances()
    {
        var doc = new Document();
        var s = doc.Root.Add(new SketchFeature());
        // A triangle symmetric about the y axis, apex angle 60° → equilateral.
        s.Entities.Add(new SketchLine { Id = "e1", Start = (-9, 1), End = (11, -1) });
        s.Entities.Add(new SketchLine { Id = "e2", Start = (11, -1), End = (1, 15) });
        s.Entities.Add(new SketchLine { Id = "e3", Start = (1, 15), End = (-9, 1) });
        s.Entities.Add(new SketchPoint { Id = "e4", Position = (0.5, 0.5) });
        s.NextEntityNumber = 5;
        void C(SketchConstraint c) => s.Constraints.Add(c);
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e1.end", B = "e2.start" });
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e2.end", B = "e3.start" });
        C(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e3.end", B = "e1.start" });
        C(new SymmetricConstraint { Id = s.NewConstraintId(), A = "e1.start", B = "e1.end", About = "y-axis" });
        C(new PointOnConstraint { Id = s.NewConstraintId(), Point = "e2.end", Curve = "y-axis" });
        C(new MidpointConstraint { Id = s.NewConstraintId(), Point = "e4", Line = "e1" });
        C(new VerticalDistanceDimension { Id = s.NewConstraintId(), A = "origin", B = "e4", Value = 0 });
        C(new AngleDimension { Id = s.NewConstraintId(), A = "e2", B = "e3", Value = "120 deg" });
        C(new HorizontalDistanceDimension { Id = s.NewConstraintId(), A = "e1.start", B = "e1.end", Value = 20 });

        var solution = s.Solve(ParameterValues.Empty);

        Assert.True(solution.Succeeded, solution.Status.ToString());
        Assert.Equal(0, solution.DegreesOfFreedom);
        var apex = ((LineCurve)solution.Curves["e2"]).End;
        AssertNear(new Vec2(0, 10 * Math.Sqrt(3)), apex);
    }

    [Fact]
    public void Dragging_moves_free_geometry_and_respects_constraints()
    {
        var s = new SketchFeature();
        s.Entities.Add(new SketchLine { Id = "e1", Start = (0, 0), End = (10, 0) });
        s.Constraints.Add(new FixConstraint { Id = "c1", Target = "e1.start" });
        s.Constraints.Add(new HorizontalConstraint { Id = "c2", A = "e1" });

        var solution = s.Solve(ParameterValues.Empty, new Dictionary<string, Vec2> { ["e1.end"] = new(25, 7) });

        Assert.True(solution.Succeeded);
        var line = (LineCurve)solution.Curves["e1"];
        AssertNear(Vec2.Zero, line.Start);
        Assert.Equal(0, line.End.Y, Tolerance);
        Assert.True(line.End.X > 20, $"dragged end at {line.End}");

        // Committing the drag stores the solved positions; re-solving keeps them.
        s.ApplySolution(solution);
        var again = (LineCurve)s.Solve(ParameterValues.Empty).Curves["e1"];
        AssertNear(line.End, again.End);
    }

    [Fact]
    public void Bad_references_name_the_constraint()
    {
        var doc = new Document();
        var s = doc.Root.Add(new SketchFeature());
        s.Entities.Add(new SketchLine { Id = s.NewEntityId(), Start = (0, 0), End = (10, 0) });
        s.Constraints.Add(new CoincidentConstraint { Id = s.NewConstraintId(), A = "e1", B = "origin" });

        var error = Assert.Single(doc.Regenerate().Errors);

        Assert.Contains("c1", error.Message);
        Assert.Contains("e1.start", error.Message);
    }

    [Fact]
    public void Constraints_round_trip_through_json()
    {
        var (doc, _, _, _) = ConstrainedRectangle();

        var json = doc.ToJson();
        var reloaded = Document.FromJson(json);

        Assert.Equal(json, reloaded.ToJson());
        Assert.Contains("\"type\": \"distance\"", json);
        Assert.Equal(40 * 20 * 10, reloaded.Regenerate().State.Bodies.Single().Shape.Volume, 1e-6);
    }
}
