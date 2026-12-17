using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Api;

/// <summary>
/// Draws into a sketch. All coordinates are in sketch (plane) coordinates and can be
/// numbers (mm), unit values (<c>3.Mm()</c>) or expressions over parameters.
/// </summary>
public sealed class Sketch
{
    internal Sketch(SketchFeature feature) => Feature = feature;

    public SketchFeature Feature { get; }

    public string Id => Feature.Id;

    /// <summary>Every closed region of the sketch as one profile.</summary>
    public Profile AllProfiles => new(new ProfileRef { SketchId = Id });

    /// <summary>The region(s) containing the given point(s).</summary>
    public Profile ProfileAt(Expr x, Expr y) => new(new ProfileRef { SketchId = Id, Points = [new Expr2(x, y)] });

    public static implicit operator Profile(Sketch sketch) => sketch.AllProfiles;

    // ---------------------------------------------------------------- reference geometry

    /// <summary>The sketch origin (fixed).</summary>
    public SketchPointRef Origin => new(this, "origin");

    /// <summary>The sketch's horizontal axis (fixed).</summary>
    public SketchLineRef XAxis => new(this, "x-axis");

    /// <summary>The sketch's vertical axis (fixed).</summary>
    public SketchLineRef YAxis => new(this, "y-axis");

    // ---------------------------------------------------------------- primitives

    public SketchLineRef Line(Expr x1, Expr y1, Expr x2, Expr y2, bool construction = false) =>
        new(this, Add(new SketchLine { Id = Feature.NewEntityId(), Start = new(x1, y1), End = new(x2, y2), Construction = construction }));

    public SketchCircleRef Circle(Expr centerX, Expr centerY, Expr radius, bool construction = false) =>
        new(this, Add(new SketchCircle { Id = Feature.NewEntityId(), Center = new(centerX, centerY), Radius = radius, Construction = construction }));

    /// <summary>Arc around a centre, counter-clockwise from <paramref name="startAngle"/> to <paramref name="endAngle"/> (degrees by default).</summary>
    public SketchArcRef Arc(Expr centerX, Expr centerY, Expr radius, Expr startAngle, Expr endAngle, bool construction = false) =>
        new(this, Add(new SketchArc
        {
            Id = Feature.NewEntityId(),
            Center = new(centerX, centerY),
            Radius = radius,
            StartAngle = startAngle,
            EndAngle = endAngle,
            Construction = construction,
        }));

    /// <summary>A standalone point (e.g. a hole centre to dimension against). Never part of a profile.</summary>
    public SketchPointRef Point(Expr x, Expr y) =>
        new(this, Add(new SketchPoint { Id = Feature.NewEntityId(), Position = new(x, y) }));

    // ---------------------------------------------------------------- shapes
    // Shapes come with the constraints a Fusion sketch tool would add (connected corners,
    // horizontal/vertical sides, tangent arcs), so later constraints and dimensions can
    // move them without tearing them apart.

    /// <summary>Open chain of lines through the given points, connected end to end.</summary>
    public IReadOnlyList<SketchLineRef> Polyline(params (Expr X, Expr Y)[] points)
    {
        if (points.Length < 2)
        {
            throw new ArgumentException("A polyline needs at least 2 points.", nameof(points));
        }
        var lines = new List<SketchLineRef>();
        for (var i = 0; i + 1 < points.Length; i++)
        {
            lines.Add(Line(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y));
            if (i > 0)
            {
                Coincident(lines[i - 1].End, lines[i].Start);
            }
        }
        return lines;
    }

    /// <summary>Closed polygon through the given points.</summary>
    public IReadOnlyList<SketchLineRef> Polygon(params (Expr X, Expr Y)[] points)
    {
        if (points.Length < 3)
        {
            throw new ArgumentException("A polygon needs at least 3 points.", nameof(points));
        }
        var lines = Polyline([.. points, points[0]]);
        Coincident(lines[^1].End, lines[0].Start);
        return lines;
    }

    /// <summary>Axis-aligned rectangle from its lower-left corner.</summary>
    public SketchRectangle Rectangle(Expr x, Expr y, Expr width, Expr height)
    {
        var x2 = x + width;
        var y2 = y + height;
        var sides = Polygon((x, y), (x2, y), (x2, y2), (x, y2));
        Horizontal(sides[0]);
        Vertical(sides[1]);
        Horizontal(sides[2]);
        Vertical(sides[3]);
        return new SketchRectangle(sides[0], sides[1], sides[2], sides[3]);
    }

    /// <summary>Axis-aligned rectangle around a centre point.</summary>
    public SketchRectangle CenterRectangle(Expr centerX, Expr centerY, Expr width, Expr height) =>
        Rectangle(centerX - width / 2, centerY - height / 2, width, height);

    /// <summary>Axis-aligned rectangle with rounded corners (radius must be greater than zero).</summary>
    public SketchRoundedRectangle RoundedRectangle(Expr x, Expr y, Expr width, Expr height, Expr radius)
    {
        var x2 = x + width;
        var y2 = y + height;
        var bottom = Line(x + radius, y, x2 - radius, y);
        var c1 = Arc(x2 - radius, y + radius, radius, 270, 360);
        var right = Line(x2, y + radius, x2, y2 - radius);
        var c2 = Arc(x2 - radius, y2 - radius, radius, 0, 90);
        var top = Line(x2 - radius, y2, x + radius, y2);
        var c3 = Arc(x + radius, y2 - radius, radius, 90, 180);
        var left = Line(x, y2 - radius, x, y + radius);
        var c4 = Arc(x + radius, y + radius, radius, 180, 270);
        Horizontal(bottom);
        Vertical(right);
        Horizontal(top);
        Vertical(left);
        Join(bottom, c1, right, c2, top, c3, left, c4);
        Equal(c1, c2);
        Equal(c1, c3);
        Equal(c1, c4);
        return new SketchRoundedRectangle(bottom, right, top, left, [c1, c2, c3, c4]);
    }

    /// <summary>Rounded rectangle around a centre point.</summary>
    public SketchRoundedRectangle CenterRoundedRectangle(Expr centerX, Expr centerY, Expr width, Expr height, Expr radius) =>
        RoundedRectangle(centerX - width / 2, centerY - height / 2, width, height, radius);

    /// <summary>Stadium (slot) between two centre points, any orientation.</summary>
    public SketchSlot Slot(Expr x1, Expr y1, Expr x2, Expr y2, Expr width)
    {
        var r = width / 2;
        var angle = new Expr($"atan2({(y2 - y1).Text}, {(x2 - x1).Text})");
        // Offset from the centre line to the right side of the slot.
        var dx = r * new Expr($"sin({angle.Text})");
        var dy = -r * new Expr($"cos({angle.Text})");
        var right = Line(x1 + dx, y1 + dy, x2 + dx, y2 + dy);
        var end = Arc(x2, y2, r, angle - 90, angle + 90);
        var left = Line(x2 - dx, y2 - dy, x1 - dx, y1 - dy);
        var start = Arc(x1, y1, r, angle + 90, angle + 270);
        Join(right, end, left, start);
        Equal(start, end);
        return new SketchSlot(right, end, left, start);
    }

    /// <summary>Connects a closed loop of alternating lines and arcs end to end, tangent at every joint.</summary>
    private void Join(params SketchCurveRef[] loop)
    {
        for (var i = 0; i < loop.Length; i++)
        {
            var (a, b) = (loop[i], loop[(i + 1) % loop.Length]);
            Coincident(EndOf(a), StartOf(b));
            Tangent(a, b);
        }
    }

    // Every loop drawn above runs counter-clockwise, like the arcs, so each curve
    // starts where the previous one ends.
    private static SketchPointRef StartOf(SketchCurveRef c) => new(c.Sketch, $"{c.EntityId}.start");

    private static SketchPointRef EndOf(SketchCurveRef c) => new(c.Sketch, $"{c.EntityId}.end");

    // ---------------------------------------------------------------- constraints

    /// <summary>Two points at the same place.</summary>
    public SketchConstraintRef Coincident(SketchPointRef a, SketchPointRef b) =>
        Constrain(new CoincidentConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    /// <summary>Two circles/arcs share their centre.</summary>
    public SketchConstraintRef Concentric(SketchCurveRef a, SketchCurveRef b) =>
        Constrain(new ConcentricConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    /// <summary>A point on a curve (on the infinite line for lines, on the full circle for arcs).</summary>
    public SketchConstraintRef PointOn(SketchPointRef point, SketchCurveRef curve) =>
        Constrain(new PointOnConstraint { Id = NewId(), Point = Ref(point), Curve = Ref(curve) });

    public SketchConstraintRef Horizontal(SketchLineRef line) =>
        Constrain(new HorizontalConstraint { Id = NewId(), A = Ref(line) });

    /// <summary>Two points at the same height.</summary>
    public SketchConstraintRef Horizontal(SketchPointRef a, SketchPointRef b) =>
        Constrain(new HorizontalConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    public SketchConstraintRef Vertical(SketchLineRef line) =>
        Constrain(new VerticalConstraint { Id = NewId(), A = Ref(line) });

    /// <summary>Two points above each other.</summary>
    public SketchConstraintRef Vertical(SketchPointRef a, SketchPointRef b) =>
        Constrain(new VerticalConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    public SketchConstraintRef Parallel(SketchLineRef a, SketchLineRef b) =>
        Constrain(new ParallelConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    public SketchConstraintRef Perpendicular(SketchLineRef a, SketchLineRef b) =>
        Constrain(new PerpendicularConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    /// <summary>Tangent curves; if they share an end point (coincident) they're tangent there.</summary>
    public SketchConstraintRef Tangent(SketchCurveRef a, SketchCurveRef b) =>
        Constrain(new TangentConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    /// <summary>Equal length (lines) or equal radius (circles/arcs).</summary>
    public SketchConstraintRef Equal(SketchCurveRef a, SketchCurveRef b) =>
        Constrain(new EqualConstraint { Id = NewId(), A = Ref(a), B = Ref(b) });

    public SketchConstraintRef Midpoint(SketchPointRef point, SketchLineRef line) =>
        Constrain(new MidpointConstraint { Id = NewId(), Point = Ref(point), Line = Ref(line) });

    /// <summary><paramref name="a"/> and <paramref name="b"/> mirror each other about a line.</summary>
    public SketchConstraintRef Symmetric(SketchPointRef a, SketchPointRef b, SketchLineRef about) =>
        Constrain(new SymmetricConstraint { Id = NewId(), A = Ref(a), B = Ref(b), About = Ref(about) });

    /// <summary>
    /// Lines <paramref name="a"/> and <paramref name="b"/> mirror each other about a line, as infinite lines: their end
    /// points stay free to slide along them.
    /// </summary>
    public SketchConstraintRef Symmetric(SketchLineRef a, SketchLineRef b, SketchLineRef about) =>
        Constrain(new SymmetricConstraint { Id = NewId(), A = Ref(a), B = Ref(b), About = Ref(about) });

    /// <summary><paramref name="a"/> and <paramref name="b"/> mirror each other about a point.</summary>
    public SketchConstraintRef Symmetric(SketchPointRef a, SketchPointRef b, SketchPointRef about) =>
        Constrain(new SymmetricConstraint { Id = NewId(), A = Ref(a), B = Ref(b), About = Ref(about) });

    /// <summary>Locks a point where it is.</summary>
    public SketchConstraintRef Fix(SketchPointRef point) => Constrain(new FixConstraint { Id = NewId(), Target = Ref(point) });

    /// <summary>Locks a whole curve (its points and radius) where it is.</summary>
    public SketchConstraintRef Fix(SketchCurveRef curve) => Constrain(new FixConstraint { Id = NewId(), Target = Ref(curve) });

    // ---------------------------------------------------------------- dimensions

    /// <summary>Distance between two points.</summary>
    public SketchConstraintRef Distance(SketchPointRef a, SketchPointRef b, Expr value) =>
        Constrain(new DistanceDimension { Id = NewId(), A = Ref(a), B = Ref(b), Value = value });

    /// <summary>Distance from a point to a line (measured perpendicular to the line).</summary>
    public SketchConstraintRef Distance(SketchPointRef point, SketchLineRef line, Expr value) =>
        Constrain(new DistanceDimension { Id = NewId(), A = Ref(point), B = Ref(line), Value = value });

    /// <summary>
    /// Gap between two concentric circles/arcs: the difference of their radii, such as a wall's thickness. Which one
    /// is larger is kept from the current geometry. Make them concentric separately (<see cref="Concentric"/>).
    /// </summary>
    public SketchConstraintRef Distance(SketchCurveRef a, SketchCurveRef b, Expr value) =>
        a is SketchLineRef || b is SketchLineRef
            ? throw new ArgumentException("A distance between curves needs two circles or arcs; for a line, use one of its points.")
            : Constrain(new DistanceDimension { Id = NewId(), A = Ref(a), B = Ref(b), Value = value });

    /// <summary>Length of a line.</summary>
    public SketchConstraintRef Length(SketchLineRef line, Expr value) => Distance(line.Start, line.End, value);

    /// <summary>Horizontal distance between two points.</summary>
    public SketchConstraintRef HorizontalDistance(SketchPointRef a, SketchPointRef b, Expr value) =>
        Constrain(new HorizontalDistanceDimension { Id = NewId(), A = Ref(a), B = Ref(b), Value = value });

    /// <summary>Vertical distance between two points.</summary>
    public SketchConstraintRef VerticalDistance(SketchPointRef a, SketchPointRef b, Expr value) =>
        Constrain(new VerticalDistanceDimension { Id = NewId(), A = Ref(a), B = Ref(b), Value = value });

    public SketchConstraintRef Radius(SketchCurveRef circle, Expr value) =>
        Constrain(new RadiusDimension { Id = NewId(), Curve = Ref(circle), Value = value });

    public SketchConstraintRef Diameter(SketchCurveRef circle, Expr value) =>
        Constrain(new DiameterDimension { Id = NewId(), Curve = Ref(circle), Value = value });

    /// <summary>Angle between two lines (degrees by default).</summary>
    public SketchConstraintRef Angle(SketchLineRef a, SketchLineRef b, Expr value) =>
        Constrain(new AngleDimension { Id = NewId(), A = Ref(a), B = Ref(b), Value = value });

    // ---------------------------------------------------------------- plumbing

    private string NewId() => Feature.NewConstraintId();

    private SketchConstraintRef Constrain(SketchConstraint constraint)
    {
        Feature.Constraints.Add(constraint);
        return new SketchConstraintRef(this, constraint.Id);
    }

    private string Ref(SketchPointRef point) => Check(point.Sketch, point.Reference);

    private string Ref(SketchCurveRef curve) => Check(curve.Sketch, curve.EntityId);

    private string Check(Sketch owner, string reference) => owner == this
        ? reference
        : throw new ArgumentException($"'{reference}' belongs to another sketch ({owner.Id}); constraints work within one sketch.");

    private string Add(SketchEntity entity)
    {
        Feature.Entities.Add(entity);
        return entity.Id;
    }
}

/// <summary>A point of a sketch: an end point, a centre, a sketch point or the origin.</summary>
public sealed record SketchPointRef(Sketch Sketch, string Reference);

/// <summary>A curve in a sketch.</summary>
public record SketchCurveRef(Sketch Sketch, string EntityId)
{
    /// <summary>Use a sketch line as a revolve axis.</summary>
    public static implicit operator Axis(SketchCurveRef line) => new(new SketchLineAxis(line.Sketch.Id, line.EntityId));
}

public sealed record SketchLineRef(Sketch Sketch, string EntityId) : SketchCurveRef(Sketch, EntityId)
{
    public SketchPointRef Start => new(Sketch, $"{EntityId}.start");
    public SketchPointRef End => new(Sketch, $"{EntityId}.end");
}

public sealed record SketchCircleRef(Sketch Sketch, string EntityId) : SketchCurveRef(Sketch, EntityId)
{
    public SketchPointRef Center => new(Sketch, $"{EntityId}.center");
}

/// <summary>A counter-clockwise arc.</summary>
public sealed record SketchArcRef(Sketch Sketch, string EntityId) : SketchCurveRef(Sketch, EntityId)
{
    public SketchPointRef Center => new(Sketch, $"{EntityId}.center");
    public SketchPointRef Start => new(Sketch, $"{EntityId}.start");
    public SketchPointRef End => new(Sketch, $"{EntityId}.end");
}

/// <summary>A constraint or dimension; its id appears in conflict messages.</summary>
public sealed record SketchConstraintRef(Sketch Sketch, string Id);

public sealed record SketchRectangle(SketchLineRef Bottom, SketchLineRef Right, SketchLineRef Top, SketchLineRef Left);

public sealed record SketchRoundedRectangle(SketchLineRef Bottom, SketchLineRef Right, SketchLineRef Top, SketchLineRef Left, IReadOnlyList<SketchArcRef> Corners);

/// <summary>A slot: two straight sides and two end arcs.</summary>
public sealed record SketchSlot(SketchLineRef Right, SketchArcRef End, SketchLineRef Left, SketchArcRef Start);

/// <summary>One or more sketch regions to extrude or revolve.</summary>
public sealed class Profile
{
    internal Profile(ProfileRef reference) => Reference = reference;

    public ProfileRef Reference { get; }

    /// <summary>Regions of both profiles (must be in the same sketch).</summary>
    public static Profile operator |(Profile a, Profile b)
    {
        if (a.Reference.SketchId != b.Reference.SketchId)
        {
            throw new ArgumentException("Profiles from different sketches can't be combined.");
        }
        if (a.Reference.Points.Count == 0 || b.Reference.Points.Count == 0)
        {
            return new Profile(new ProfileRef { SketchId = a.Reference.SketchId });
        }
        return new Profile(a.Reference with { Points = [.. a.Reference.Points, .. b.Reference.Points] });
    }
}
