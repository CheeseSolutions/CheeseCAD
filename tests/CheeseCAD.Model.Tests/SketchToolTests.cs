using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Model.Sketching.Editing;

namespace CheeseCAD.Model.Tests;

public sealed class SketchToolTests
{
    private const double Pixel = 0.1;
    private const double Tolerance = 1e-5;

    private static (Document Doc, SketchEditor Editor) NewSketch()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        return (doc, new SketchEditor(doc, sketch.Id));
    }

    private static void Click(SketchEditor editor, double x, double y)
    {
        editor.PointerPressed(new Vec2(x, y), Pixel, false);
        editor.PointerReleased(new Vec2(x, y), Pixel, false);
    }

    private static void Line(SketchEditor editor, double x0, double y0, double x1, double y1)
    {
        editor.Tool = SketchTool.Line;
        Click(editor, x0, y0);
        Click(editor, x1, y1);
        editor.Finish();
    }

    private static void Rectangle(SketchEditor editor, double x0, double y0, double x1, double y1)
    {
        editor.Tool = SketchTool.Rectangle;
        Click(editor, x0, y0);
        Click(editor, x1, y1);
    }

    private static void Select(SketchEditor editor, params string[] curves)
    {
        editor.Tool = SketchTool.Select;
        foreach (var id in curves)
        {
            editor.SelectCandidate(new SketchItem(SketchItemKind.Curve, id), additive: true);
        }
    }

    private static void Near(Vec2 expected, Vec2 actual)
    {
        Assert.Equal(expected.X, actual.X, Tolerance);
        Assert.Equal(expected.Y, actual.Y, Tolerance);
    }

    private static T Curve<T>(SketchEditor editor, string id) where T : SketchCurve => Assert.IsType<T>(editor.Solution.Curves[id]);

    [Fact]
    public void A_line_starts_where_a_circle_crosses_an_axis()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 0, 0);
        Click(editor, 30, 0);

        Line(editor, 0.2, 29.9, -12, 15);

        Near(new Vec2(0, 30), Curve<LineCurve>(editor, "e2").Start);
        Assert.Contains(editor.Feature.Constraints, c => c is PointOnConstraint { Point: "e2.start", Curve: "e1" });
        Assert.Contains(editor.Feature.Constraints, c => c is PointOnConstraint { Point: "e2.start", Curve: "y-axis" });
    }

    [Fact]
    public void A_line_snaps_onto_an_axis()
    {
        var (_, editor) = NewSketch();

        Line(editor, 10, 20, 0.3, 5);

        Near(new Vec2(0, 5), Curve<LineCurve>(editor, "e1").End);
        Assert.Contains(editor.Feature.Constraints, c => c is PointOnConstraint { Point: "e1.end", Curve: "y-axis" });
    }

    [Fact]
    public void Three_point_arc_passes_through_the_third_point()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.ThreePointArc;
        Click(editor, 10, 0);
        Click(editor, -10, 0);
        Click(editor, 0, -10);   // below: the arc runs counter-clockwise from (-10, 0)

        var arc = Curve<ArcCurve>(editor, "e1");
        Near(Vec2.Zero, arc.Center);
        Assert.Equal(10, arc.Radius, Tolerance);
        Near(new Vec2(-10, 0), arc.Start);
        Near(new Vec2(10, 0), arc.End);
    }

    [Fact]
    public void Tangent_arc_continues_a_line()
    {
        var (_, editor) = NewSketch();
        Line(editor, 0, 0, 10, 0);
        editor.Tool = SketchTool.TangentArc;
        Click(editor, 10, 0);
        Click(editor, 10, 10);

        var arc = Curve<ArcCurve>(editor, "e2");
        Near(new Vec2(10, 5), arc.Center);
        Assert.Equal(5, arc.Radius, Tolerance);
        Assert.Contains(editor.Feature.Constraints, c => c is TangentConstraint { A: "e1", B: "e2" });
        Assert.True(editor.Solution.Succeeded);
    }

    [Fact]
    public void Tangent_arc_needs_a_curve_end()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.TangentArc;
        Click(editor, 5, 5);
        Assert.Contains("end of a line or arc", editor.Message);
        Assert.Empty(editor.Feature.Entities);
    }

    [Fact]
    public void Fillet_rounds_a_rectangle_corner_with_a_radius_dimension()
    {
        var (_, editor) = NewSketch();
        Rectangle(editor, 0, 0, 30, 20);
        var dof = editor.Solution.DegreesOfFreedom;
        string? requested = null;
        editor.EditDimensionRequested += id => requested = id;
        editor.Tool = SketchTool.Fillet;

        Assert.True(editor.Fillet(new Vec2(30, 0), radius: 3));

        var arc = Curve<ArcCurve>(editor, "e5");
        Near(new Vec2(27, 3), arc.Center);
        Assert.Equal(3, arc.Radius, Tolerance);
        Near(new Vec2(27, 0), Curve<LineCurve>(editor, "e1").End);
        Near(new Vec2(30, 3), Curve<LineCurve>(editor, "e2").Start);
        Assert.True(editor.Solution.Succeeded);
        Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
        Assert.NotNull(requested);
        Assert.True(editor.SetDimension(requested!, "5"));
        Assert.Equal(5, Curve<ArcCurve>(editor, "e5").Radius, Tolerance);
    }

    [Fact]
    public void Trim_shortens_a_line_to_the_crossing()
    {
        var (_, editor) = NewSketch();
        Line(editor, 0, 0, 20, 0);
        Line(editor, 10, -5, 10, 5);
        editor.Tool = SketchTool.Trim;

        Assert.True(editor.Trim(new Vec2(15, 0)));

        var line = Curve<LineCurve>(editor, "e1");
        Near(new Vec2(10, 0), line.End);
        Assert.Contains(editor.Feature.Constraints, c => c is PointOnConstraint { Point: "e1.end", Curve: "e2" });
        Assert.True(editor.Solution.Succeeded);
    }

    [Fact]
    public void Trim_between_two_crossings_splits_the_line()
    {
        var (_, editor) = NewSketch();
        Line(editor, 0, 10, 30, 10);
        Line(editor, 10, 5, 10, 15);
        Line(editor, 20, 5, 20, 15);

        Assert.True(editor.Trim(new Vec2(15, 10)));

        Near(new Vec2(10, 10), Curve<LineCurve>(editor, "e1").End);
        var piece = Curve<LineCurve>(editor, "e4");
        Near(new Vec2(20, 10), piece.Start);
        Near(new Vec2(30, 10), piece.End);
        Assert.True(editor.Solution.Succeeded);
    }

    [Fact]
    public void Trim_turns_a_circle_into_an_arc_and_deletes_lone_curves()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 0, 0);
        Click(editor, 10, 0.5);
        Line(editor, -20, 3, 20, 3);
        Line(editor, 40, 40, 50, 40);

        Assert.True(editor.Trim(new Vec2(0, 10)));
        var arc = Curve<ArcCurve>(editor, "e1");
        Assert.True(arc.Start.Y > 0 && arc.End.Y > 0);
        Assert.True(arc.Start.X < 0 && arc.End.X > 0);
        // The bottom remains: the arc's mid point is below the line.
        var mid = arc.StartAngle + (arc.EndAngle - arc.StartAngle) / 2;
        Assert.True(Math.Sin(mid) < 0);

        Assert.True(editor.Trim(new Vec2(45, 40)));
        Assert.DoesNotContain(editor.Feature.Entities, e => e.Id == "e3");
    }

    /// <summary>
    /// An arm ending in a round hand: a circle (e1) touching a big one (e2), two lines (e3, e4) tangent to the
    /// hand that end on it, and the arm's construction centre line (e5).
    /// </summary>
    private static (SketchEditor Editor, Vec2 Center, double Radius, double Arm) Hand(double slack)
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        var (angle, r) = (2.6, 4.5);
        var center = new Vec2(Math.Cos(angle), Math.Sin(angle)) * (30 - r);
        var arm = -0.35;
        var (along, side) = (new Vec2(Math.Cos(arm), Math.Sin(arm)), new Vec2(-Math.Sin(arm), Math.Cos(arm)));
        SketchLine ArmLine(string id, double offset, bool construction = false)
        {
            var from = center + side * offset;
            var to = from + along * 20;
            return new SketchLine { Id = id, Start = (from.X, from.Y), End = (to.X, to.Y), Construction = construction };
        }
        sketch.Entities =
        [
            new SketchCircle { Id = "e1", Center = (center.X, center.Y), Radius = r },
            new SketchCircle { Id = "e2", Center = (0, 0), Radius = 30 + slack },
            ArmLine("e3", r + slack),
            ArmLine("e4", -r - slack),
            ArmLine("e5", 0, construction: true),
        ];
        sketch.Constraints =
        [
            new TangentConstraint { Id = "c1", A = "e1", B = "e2" },
            new TangentConstraint { Id = "c2", A = "e3", B = "e1" },
            new TangentConstraint { Id = "c3", A = "e4", B = "e1" },
            new PointOnConstraint { Id = "c4", Point = "e3.start", Curve = "e1" },
            new PointOnConstraint { Id = "c5", Point = "e4.start", Curve = "e1" },
            new CoincidentConstraint { Id = "c6", A = "e5.start", B = "e1.center" },
        ];
        return (new SketchEditor(doc, sketch.Id), center, r, arm);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1e-7)]
    [InlineData(-1e-7)]
    [InlineData(1e-3)]
    [InlineData(-1e-3)]
    public void Trim_cuts_a_circle_where_tangent_lines_end_on_it(double slack)
    {
        var (editor, center, r, arm) = Hand(slack);
        Vec2 OnHand(double fromArm) => center + new Vec2(Math.Cos(arm + fromArm), Math.Sin(arm + fromArm)) * r;

        // The centre line cuts the inside in two.
        Assert.True(editor.Trim(OnHand(0.8)));
        Assert.True(editor.Trim(OnHand(-0.8)), editor.Message);

        var hand = Curve<ArcCurve>(editor, "e1");
        Assert.Equal(Math.PI, hand.EndAngle - hand.StartAngle, 1e-2);
        Assert.True((hand.Start - Curve<LineCurve>(editor, "e3").Start).Length < Tolerance);
        Assert.True((hand.End - Curve<LineCurve>(editor, "e4").Start).Length < Tolerance);
        Assert.True(editor.Solution.Succeeded);
        Assert.Empty(editor.Solution.Conflicting);
        Assert.Equal(4, editor.Feature.Entities.Count(e => e.Id != "e5"));
    }

    [Fact]
    public void Trim_cuts_a_circle_where_it_touches_another()
    {
        var (editor, center, r, _) = Hand(1e-7);
        // Between the upper arm line and the big circle.
        var touch = Math.Atan2(center.Y, center.X);
        Assert.True(editor.Trim(center + new Vec2(Math.Cos(touch - 0.3), Math.Sin(touch - 0.3)) * r), editor.Message);

        var hand = Curve<ArcCurve>(editor, "e1");
        Assert.True((hand.End - Curve<LineCurve>(editor, "e3").Start).Length < Tolerance);
        Assert.True((hand.Start - center * (30 / center.Length)).Length < 0.05);
        Assert.True(editor.Solution.Succeeded);

        // The piece left at the touch point is not cut again right next to its end.
        Assert.True(editor.Trim(center + new Vec2(Math.Cos(touch + 0.3), Math.Sin(touch + 0.3)) * r), editor.Message);
        Assert.True((Curve<ArcCurve>(editor, "e1").Start - Curve<LineCurve>(editor, "e4").Start).Length < Tolerance);
    }

    [Fact]
    public void Construction_can_be_toggled_in_a_sketch_that_cant_be_solved()
    {
        // A triangle with sides 10, 10 and s: from s = 20 on there is none.
        var doc = new Document();
        doc.SetParameter("s", "10 mm");
        var sketch = doc.Root.Add(new SketchFeature());
        sketch.Entities =
        [
            new SketchLine { Id = "e1", Start = (0, 0), End = (10, 0) },
            new SketchLine { Id = "e2", Start = (10, 0), End = (5, 8.66) },
            new SketchLine { Id = "e3", Start = (5, 8.66), End = (0, 0) },
        ];
        sketch.Constraints =
        [
            new CoincidentConstraint { Id = "c1", A = "e1.end", B = "e2.start" },
            new CoincidentConstraint { Id = "c2", A = "e2.end", B = "e3.start" },
            new CoincidentConstraint { Id = "c3", A = "e3.end", B = "e1.start" },
            new DistanceDimension { Id = "c4", A = "e1.start", B = "e1.end", Value = "10 mm" },
            new DistanceDimension { Id = "c5", A = "e2.start", B = "e2.end", Value = "10 mm" },
            new DistanceDimension { Id = "c6", A = "e3.start", B = "e3.end", Value = "s" },
        ];
        var editor = new SketchEditor(doc, sketch.Id);
        doc.SetParameter("s", "50 mm");
        editor.Refresh();
        Assert.False(editor.Solution.Succeeded);

        Select(editor, "e1");
        Assert.True(editor.ToggleConstruction(), editor.Message);
        Assert.True(editor.Feature.Entities.Single(e => e.Id == "e1").Construction);
        Assert.True(editor.ToggleConstruction());
        Assert.False(editor.Feature.Entities.Single(e => e.Id == "e1").Construction);
    }

    [Fact]
    public void Extend_reaches_the_next_curve()
    {
        var (_, editor) = NewSketch();
        Line(editor, 1, 1, 5, 1);
        Line(editor, 10, -5, 10, 5);

        Assert.True(editor.Extend(new Vec2(4.5, 1)));

        Near(new Vec2(10, 1), Curve<LineCurve>(editor, "e1").End);
        Assert.True(editor.Solution.Succeeded);
    }

    [Fact]
    public void Offset_of_a_rectangle_is_a_joined_rectangle_driven_by_one_parameter()
    {
        var (doc, editor) = NewSketch();
        Rectangle(editor, 0, 0, 30, 20);
        Select(editor, "e1", "e2", "e3", "e4");
        var dof = editor.Solution.DegreesOfFreedom;

        var parameter = editor.Offset(2);

        Assert.Equal("offset1", parameter);
        Assert.Contains(doc.Parameters, p => p.Name == "offset1");
        Assert.True(editor.Solution.Succeeded);
        Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
        Near(new Vec2(-2, -2), Curve<LineCurve>(editor, "e5").Start);
        Near(new Vec2(32, 22), Curve<LineCurve>(editor, "e7").Start);

        Assert.True(editor.SetParameter("offset1", "5 mm"));
        Near(new Vec2(-5, -5), Curve<LineCurve>(editor, "e5").Start);
        // The original is free to move (no dimensions); the offset follows it at 5.
        Assert.Equal(Curve<LineCurve>(editor, "e1").End.X + 5, Curve<LineCurve>(editor, "e5").End.X, Tolerance);
    }

    [Fact]
    public void Changing_an_offset_moves_the_copy_and_keeps_the_original()
    {
        // A free (unconstrained) tree outline: the solver could reshape it to meet the new distance.
        var (doc, editor) = NewSketch();
        (double X, double Y)[] tree = [(0, 30), (-13, 15), (-5, 16), (-20, 2), (-7, 3), (-25, -16), (-4, -14), (-4, -30),
            (4, -30), (4, -14), (25, -16), (7, 3), (20, 2), (5, 16), (13, 15)];
        editor.Tool = SketchTool.Line;
        foreach (var (x, y) in tree.Append(tree[0]))
        {
            Click(editor, x, y);
        }
        editor.Finish();
        var outline = editor.Solution.Curves.Keys.ToList();
        Select(editor, [.. outline]);
        var before = outline.ToDictionary(id => id, id => Curve<LineCurve>(editor, id));

        var parameter = editor.Offset(2);
        Assert.True(parameter is not null, editor.Message);
        Assert.True(editor.SetParameter(parameter, "6 mm"));

        foreach (var (id, line) in before)
        {
            Near(line.Start, Curve<LineCurve>(editor, id).Start);
            Near(line.End, Curve<LineCurve>(editor, id).End);
        }
        // The copy of the apex's left side sits 6 mm outside it.
        var copy = editor.Solution.Curves.Keys.Except(outline).Select(id => Curve<LineCurve>(editor, id)).First();
        var side = before[outline[0]];
        var direction = (side.End - side.Start) * (1 / (side.End - side.Start).Length);
        var away = copy.Start - side.Start;
        Assert.Equal(6, Math.Abs(away.X * direction.Y - away.Y * direction.X), Tolerance);
        // What is stored is what is shown, so the next edit starts from there.
        var sketch = (SketchFeature)doc.Root.Find(editor.SketchId)!;
        var stored = sketch.Solve(doc.EvaluateParameters());
        foreach (var (id, curve) in editor.Solution.Curves)
        {
            Near(((LineCurve)curve).Start, ((LineCurve)stored.Curves[id]).Start);
        }
    }

    [Fact]
    public void Negative_offset_goes_inside()
    {
        var (_, editor) = NewSketch();
        Rectangle(editor, 0, 0, 30, 20);
        Select(editor, "e1", "e2", "e3", "e4");

        Assert.NotNull(editor.Offset(-2));
        Near(new Vec2(2, 2), Curve<LineCurve>(editor, "e5").Start);
    }

    /// <summary>A round head (e1) on a neck: lines from its ends (e2, e4) that don't meet it smoothly, and a base (e3).</summary>
    private static (Document Doc, SketchEditor Editor) Head()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        Vec2 At(double degrees) => new Vec2(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * 9;
        var (right, left) = (At(-40), At(220));
        sketch.Entities =
        [
            new SketchArc { Id = "e1", Center = (0, 0), Radius = 9, StartAngle = -40, EndAngle = 220 },
            new SketchLine { Id = "e2", Start = (left.X, left.Y), End = (-22, -15) },
            new SketchLine { Id = "e3", Start = (-22, -15), End = (22, -15) },
            new SketchLine { Id = "e4", Start = (22, -15), End = (right.X, right.Y) },
        ];
        sketch.Constraints =
        [
            new CoincidentConstraint { Id = "c1", A = "e1.end", B = "e2.start" },
            new CoincidentConstraint { Id = "c2", A = "e2.end", B = "e3.start" },
            new CoincidentConstraint { Id = "c3", A = "e3.end", B = "e4.start" },
            new CoincidentConstraint { Id = "c4", A = "e4.end", B = "e1.start" },
        ];
        (sketch.NextEntityNumber, sketch.NextConstraintNumber) = (5, 5);
        return (doc, new SketchEditor(doc, sketch.Id));
    }

    [Theory]
    [InlineData(2, "0.5 mm", 9.5)]
    [InlineData(-2, "0.5 mm", 8.5)]
    public void Offset_joins_lines_to_an_arc_at_a_sharp_corner(double distance, string changed, double radius)
    {
        var (_, editor) = Head();
        Select(editor, "e1", "e2", "e3", "e4");
        var dof = editor.Solution.DegreesOfFreedom;

        var parameter = editor.Offset(distance);
        Assert.True(parameter is not null, editor.Message);

        void Joined(double expected)
        {
            var head = Curve<ArcCurve>(editor, "e5");
            Assert.Equal(expected, head.Radius, Tolerance);
            Near(head.End, Curve<LineCurve>(editor, "e6").Start);
            Near(head.Start, Curve<LineCurve>(editor, "e8").End);
            Assert.True(head.Start.X > 0 && head.Start.Y < 0 && head.End.X < 0 && head.End.Y < 0);
            Assert.True(editor.Solution.Succeeded);
            Assert.Empty(editor.Solution.Redundant);
            Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
            // The original stays.
            Assert.Equal(9, Curve<ArcCurve>(editor, "e1").Radius, Tolerance);
        }
        Joined(9 + distance);
        Assert.True(editor.SetParameter(parameter, changed), editor.Message);
        Joined(radius);
        // The head's distance has a label like the others.
        var gap = Assert.Single(editor.Feature.Constraints.OfType<DistanceDimension>(), d => d is { A: "e5", B: "e1" });
        Assert.Contains(editor.Annotations(Pixel), a => a.Item.Ref == gap.Id && a.Text.Contains("0.5"));
    }

    [Fact]
    public void Offset_of_a_figure_with_smooth_and_sharp_arcs_stays_one_outline()
    {
        // A head with sharp corners at the neck and arms ending in round hands, like a gingerbread man.
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        static Vec2 Polar(double degrees, double r) => new Vec2(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * r;
        var neck = Polar(220, 9);
        var shoulder = neck + Polar(211, 15);
        var hand = shoulder + Polar(301, 5);
        var wrist = shoulder + Polar(301, 10);
        var waist = wrist + Polar(31, 8);
        SketchLine Segment(string id, Vec2 a, Vec2 b) => new() { Id = id, Start = (a.X, a.Y), End = (b.X, b.Y) };
        static Vec2 Flip(Vec2 p) => new(-p.X, p.Y);
        sketch.Entities =
        [
            new SketchArc { Id = "e1", Center = (0, 0), Radius = 9, StartAngle = -40, EndAngle = 220 },
            Segment("e2", neck, shoulder),
            new SketchArc { Id = "e3", Center = (hand.X, hand.Y), Radius = 5, StartAngle = 121, EndAngle = 301 },
            Segment("e4", wrist, waist),
            Segment("e5", waist, Flip(waist)),
            Segment("e6", Flip(waist), Flip(wrist)),
            new SketchArc { Id = "e7", Center = (-hand.X, hand.Y), Radius = 5, StartAngle = -121, EndAngle = 59 },
            Segment("e8", Flip(shoulder), Flip(neck)),
        ];
        sketch.NextEntityNumber = 9;
        for (var i = 1; i <= 8; i++)
        {
            sketch.Constraints.Add(new CoincidentConstraint { Id = sketch.NewConstraintId(), A = $"e{i}.end", B = $"e{i % 8 + 1}.start" });
        }
        foreach (var (line, arc) in new[] { ("e2", "e3"), ("e4", "e3"), ("e6", "e7"), ("e8", "e7") })
        {
            sketch.Constraints.Add(new TangentConstraint { Id = sketch.NewConstraintId(), A = line, B = arc });
        }
        var editor = new SketchEditor(doc, sketch.Id);
        var before = editor.Solution.Curves.ToDictionary();
        Select(editor, [.. before.Keys]);

        var dof = editor.Solution.DegreesOfFreedom;
        var parameter = editor.Offset(2);
        Assert.True(parameter is not null, editor.Message);
        Assert.True(editor.SetParameter(parameter, "0.5 mm"), editor.Message);

        for (var i = 9; i <= 16; i++)
        {
            Vec2 End(int n, string role) => SketchGeometry.Points(editor.Solution.Curves[$"e{n}"]).First(x => x.Role == role).Position;
            Near(End(i, "end"), End(i == 16 ? 9 : i + 1, "start"));
        }
        Assert.Equal(9.5, Curve<ArcCurve>(editor, "e9").Radius, Tolerance);
        Assert.Equal(5.5, Curve<ArcCurve>(editor, "e11").Radius, Tolerance);
        Assert.Equal(5.5, Curve<ArcCurve>(editor, "e15").Radius, Tolerance);
        Assert.Empty(editor.Solution.Redundant);
        Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
        foreach (var (id, curve) in before)
        {
            foreach (var ((_, was), (_, now)) in SketchGeometry.Points(curve).Zip(SketchGeometry.Points(editor.Solution.Curves[id])))
            {
                Near(was, now);
            }
        }
    }

    [Fact]
    public void Offset_circle_follows_the_parameter()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 0, 0);
        Click(editor, 10, 0);
        Select(editor, "e1");

        var parameter = editor.Offset(2);
        Assert.True(parameter is not null, editor.Message);
        Assert.True(editor.SetParameter(parameter, "3 mm"));

        Assert.Equal(10, Curve<CircleCurve>(editor, "e1").Radius, Tolerance);
        Assert.Equal(13, Curve<CircleCurve>(editor, "e2").Radius, Tolerance);
    }

    [Fact]
    public void Offset_of_a_slot_needs_one_distance()
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        sketch.Entities =
        [
            new SketchLine { Id = "e1", Start = (0, 0), End = (20, 0) },
            new SketchArc { Id = "e2", Center = (20, 5), Radius = 5, StartAngle = -90, EndAngle = 90 },
            new SketchLine { Id = "e3", Start = (20, 10), End = (0, 10) },
            new SketchArc { Id = "e4", Center = (0, 5), Radius = 5, StartAngle = 90, EndAngle = 270 },
        ];
        sketch.NextEntityNumber = 5;
        for (var i = 1; i <= 4; i++)
        {
            var next = i % 4 + 1;
            sketch.Constraints.Add(new CoincidentConstraint { Id = sketch.NewConstraintId(), A = $"e{i}.end", B = $"e{next}.start" });
            sketch.Constraints.Add(new TangentConstraint { Id = sketch.NewConstraintId(), A = $"e{i}", B = $"e{next}" });
        }
        var editor = new SketchEditor(doc, sketch.Id);
        Select(editor, "e1", "e2", "e3", "e4");

        var dof = editor.Solution.DegreesOfFreedom;
        var parameter = editor.Offset(2);
        Assert.True(parameter is not null, editor.Message);
        Assert.Single(editor.Feature.Constraints.OfType<DistanceDimension>());
        Assert.True(editor.SetParameter(parameter, "1 mm"), editor.Message);
        Assert.Equal(6, Curve<ArcCurve>(editor, "e6").Radius, Tolerance);
        Assert.Equal(6, Curve<ArcCurve>(editor, "e8").Radius, Tolerance);
        Assert.Empty(editor.Solution.Redundant);
        Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
        Near(new Vec2(20, 0), Curve<LineCurve>(editor, "e1").End);
        Assert.Equal(5, Curve<ArcCurve>(editor, "e2").Radius, Tolerance);
    }

    [Fact]
    public void Mirror_about_an_axis_makes_symmetric_copies()
    {
        var (_, editor) = NewSketch();
        Line(editor, 5, 5, 15, 8);
        editor.Tool = SketchTool.Circle;
        Click(editor, 10, 20);
        Click(editor, 12, 20);
        Select(editor, "e1", "e2", "y-axis");

        Assert.True(editor.Mirror());

        var line = Curve<LineCurve>(editor, "e3");
        Near(new Vec2(-5, 5), line.Start);
        Near(new Vec2(-15, 8), line.End);
        Near(new Vec2(-10, 20), Curve<CircleCurve>(editor, "e4").Center);
        Assert.Equal(3, editor.Feature.Constraints.Count(c => c is SymmetricConstraint { About: "y-axis" }));

        // The copies follow the originals.
        editor.SelectCandidate(new SketchItem(SketchItemKind.Point, "e1.start"), additive: false);
        editor.PointerMoved(new Vec2(5, 5), Pixel);
        editor.PointerPressed(new Vec2(5, 5), Pixel, false);
        editor.PointerMoved(new Vec2(6, 2), Pixel);
        editor.PointerReleased(new Vec2(6, 2), Pixel, false);
        Near(new Vec2(-6, 2), Curve<LineCurve>(editor, "e3").Start);
    }

    [Theory]
    [InlineData(20, 200, "y-axis")]
    [InlineData(0, 180, "y-axis")]
    [InlineData(90, 270, "y-axis")]
    [InlineData(90, 270, "x-axis")]
    [InlineData(45, 100, "line")]
    public void Mirrored_arc_has_no_redundant_constraint(double start, double end, string about)
    {
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        sketch.Entities =
        [
            new SketchArc { Id = "e1", Center = (10, 5), Radius = 4, StartAngle = start, EndAngle = end },
            new SketchLine { Id = "e2", Start = (-3, -20), End = (3, 20), Construction = true },
        ];
        sketch.NextEntityNumber = 3;
        var editor = new SketchEditor(doc, sketch.Id);
        Select(editor, "e1", about == "line" ? "e2" : about);

        Assert.True(editor.Mirror(), editor.Message);

        Assert.True(editor.Solution.Succeeded);
        Assert.Empty(editor.Solution.Redundant);
        // Only the original (5) and the line (4) are free.
        Assert.Equal(9, editor.Solution.DegreesOfFreedom);
        Assert.Equal(3, editor.Feature.Constraints.Count(c => c is SymmetricConstraint));

        // The copy follows every point of the original.
        foreach (var role in new[] { "start", "end", "center" })
        {
            var from = SketchGeometry.Points(editor.Solution.Curves["e1"]).First(p => p.Role == role).Position;
            var to = from + new Vec2(1, 1.5);
            editor.Tool = SketchTool.Select;
            editor.SelectCandidate(new SketchItem(SketchItemKind.Point, $"e1.{role}"), additive: false);
            editor.PointerMoved(from, Pixel);
            editor.PointerPressed(from, Pixel, false);
            editor.PointerMoved(to, Pixel);
            editor.PointerReleased(to, Pixel, false);

            var axis = about switch
            {
                "x-axis" => new LineCurve(Vec2.Zero, new Vec2(1, 0)),
                "y-axis" => new LineCurve(Vec2.Zero, new Vec2(0, 1)),
                _ => Curve<LineCurve>(editor, "e2"),
            };
            var (arc, copy) = (Curve<ArcCurve>(editor, "e1"), Curve<ArcCurve>(editor, "e3"));
            Near(SketchGeometry.Reflect(arc.Center, axis.Start, axis.End), copy.Center);
            Near(SketchGeometry.Reflect(arc.Start, axis.Start, axis.End), copy.End);
            Near(SketchGeometry.Reflect(arc.End, axis.Start, axis.End), copy.Start);
        }
    }

    [Fact]
    public void Mirror_of_half_a_figure_has_no_redundant_constraints()
    {
        // Half an outline with a round hand: it starts and ends on the axis, and the hand is tangent to the arm.
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        sketch.Entities =
        [
            new SketchLine { Id = "e1", Start = (0, 10), End = (-20, 10) },
            new SketchArc { Id = "e2", Center = (-20, 5), Radius = 5, StartAngle = 90, EndAngle = 270 },
            new SketchLine { Id = "e3", Start = (-20, 0), End = (0, 0) },
        ];
        sketch.Constraints =
        [
            new CoincidentConstraint { Id = "c1", A = "e1.end", B = "e2.start" },
            new CoincidentConstraint { Id = "c2", A = "e2.end", B = "e3.start" },
            new TangentConstraint { Id = "c3", A = "e1", B = "e2" },
            new TangentConstraint { Id = "c4", A = "e2", B = "e3" },
            new PointOnConstraint { Id = "c5", Point = "e1.start", Curve = "y-axis" },
            new PointOnConstraint { Id = "c6", Point = "e3.end", Curve = "y-axis" },
        ];
        (sketch.NextEntityNumber, sketch.NextConstraintNumber) = (4, 7);
        var editor = new SketchEditor(doc, sketch.Id);
        var dof = editor.Solution.DegreesOfFreedom;
        Select(editor, "e1", "e2", "e3", "y-axis");

        Assert.True(editor.Mirror(), editor.Message);

        Assert.Empty(editor.Solution.Redundant);
        Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
        Near(Curve<LineCurve>(editor, "e4").End, Curve<ArcCurve>(editor, "e5").End);
        Near(Curve<LineCurve>(editor, "e6").Start, Curve<ArcCurve>(editor, "e5").Start);
    }

    [Theory]
    [InlineData(-40, 220, "y-axis")]
    [InlineData(-90, 90, "y-axis")]
    public void Mirror_of_an_arc_that_touches_the_axis_has_no_redundant_constraint(double start, double end, string about)
    {
        // Centre and, for the half circle, both ends are on the axis.
        var doc = new Document();
        var sketch = doc.Root.Add(new SketchFeature());
        sketch.Entities = [new SketchArc { Id = "e1", Center = (0, 5), Radius = 4, StartAngle = start, EndAngle = end }];
        sketch.Constraints = [new PointOnConstraint { Id = "c1", Point = "e1.center", Curve = about }];
        if (start == -90)
        {
            sketch.Constraints.Add(new PointOnConstraint { Id = "c2", Point = "e1.start", Curve = about });
            sketch.Constraints.Add(new PointOnConstraint { Id = "c3", Point = "e1.end", Curve = about });
        }
        (sketch.NextEntityNumber, sketch.NextConstraintNumber) = (2, 4);
        var editor = new SketchEditor(doc, sketch.Id);
        var dof = editor.Solution.DegreesOfFreedom;
        Select(editor, "e1", about);

        Assert.True(editor.Mirror(), editor.Message);

        Assert.Empty(editor.Solution.Redundant);
        Assert.Equal(dof, editor.Solution.DegreesOfFreedom);
    }

    [Fact]
    public void Mirror_needs_a_mirror_line()
    {
        var (_, editor) = NewSketch();
        Line(editor, 5, 5, 15, 8);
        Select(editor, "e1");
        Assert.False(editor.Mirror());
        Assert.Contains("construction line or axis", editor.Message);
    }

    [Fact]
    public void Projected_geometry_is_fixed()
    {
        var (_, editor) = NewSketch();
        Assert.True(editor.Project([new LineCurve(new Vec2(1, 2), new Vec2(10, 12)), new CircleCurve(new Vec2(5, 5), 2)]));
        Assert.Equal(0, editor.Solution.DegreesOfFreedom);
        Assert.True(editor.Solution.IsFixed("e1"));
        Assert.True(editor.Solution.IsFixed("e2"));
    }

    [Fact]
    public void Lasso_selects_what_it_encloses()
    {
        var (_, editor) = NewSketch();
        editor.Tool = SketchTool.Circle;
        Click(editor, 10, 10);
        Click(editor, 12, 10);
        Line(editor, 30, 30, 40, 30);
        editor.Tool = SketchTool.Select;
        editor.Lasso = true;

        editor.PointerPressed(new Vec2(5, 5), Pixel, false);
        foreach (var p in new[] { new Vec2(15, 5), new Vec2(15, 15), new Vec2(5, 15), new Vec2(5, 5.5) })
        {
            editor.PointerMoved(p, Pixel);
        }
        editor.PointerReleased(new Vec2(5, 5.5), Pixel, false);

        Assert.Equal([new SketchItem(SketchItemKind.Curve, "e1")], editor.Selection);
    }

    [Fact]
    public void Aborted_press_neither_selects_nor_drags()
    {
        var (_, editor) = NewSketch();
        Line(editor, 10, 10, 30, 10);
        editor.Tool = SketchTool.Select;
        editor.PointerMoved(new Vec2(20, 10), Pixel);
        editor.PointerPressed(new Vec2(20, 10), Pixel, false);
        editor.AbortPress();
        editor.PointerMoved(new Vec2(25, 15), Pixel);
        editor.PointerReleased(new Vec2(25, 15), Pixel, false);

        Assert.Empty(editor.Selection);
        Near(new Vec2(10, 10), Curve<LineCurve>(editor, "e1").Start);
    }
}
