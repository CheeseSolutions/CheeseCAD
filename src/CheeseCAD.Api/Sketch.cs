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

    // ---------------------------------------------------------------- primitives

    public SketchCurveRef Line(Expr x1, Expr y1, Expr x2, Expr y2, bool construction = false) =>
        Add(new SketchLine { Id = Feature.NewEntityId(), Start = new(x1, y1), End = new(x2, y2), Construction = construction });

    public SketchCurveRef Circle(Expr centerX, Expr centerY, Expr radius, bool construction = false) =>
        Add(new SketchCircle { Id = Feature.NewEntityId(), Center = new(centerX, centerY), Radius = radius, Construction = construction });

    /// <summary>Arc around a centre, counter-clockwise from <paramref name="startAngle"/> to <paramref name="endAngle"/> (degrees by default).</summary>
    public SketchCurveRef Arc(Expr centerX, Expr centerY, Expr radius, Expr startAngle, Expr endAngle, bool construction = false) =>
        Add(new SketchArc
        {
            Id = Feature.NewEntityId(),
            Center = new(centerX, centerY),
            Radius = radius,
            StartAngle = startAngle,
            EndAngle = endAngle,
            Construction = construction,
        });

    // ---------------------------------------------------------------- shapes

    /// <summary>Axis-aligned rectangle from its lower-left corner.</summary>
    public SketchRectangle Rectangle(Expr x, Expr y, Expr width, Expr height)
    {
        var x2 = x + width;
        var y2 = y + height;
        return new SketchRectangle(Line(x, y, x2, y), Line(x2, y, x2, y2), Line(x2, y2, x, y2), Line(x, y2, x, y));
    }

    /// <summary>Axis-aligned rectangle around a centre point.</summary>
    public SketchRectangle CenterRectangle(Expr centerX, Expr centerY, Expr width, Expr height) =>
        Rectangle(centerX - width / 2, centerY - height / 2, width, height);

    /// <summary>Axis-aligned rectangle with rounded corners (radius must be greater than zero).</summary>
    public void RoundedRectangle(Expr x, Expr y, Expr width, Expr height, Expr radius)
    {
        var x2 = x + width;
        var y2 = y + height;
        Line(x + radius, y, x2 - radius, y);
        Arc(x2 - radius, y + radius, radius, 270, 360);
        Line(x2, y + radius, x2, y2 - radius);
        Arc(x2 - radius, y2 - radius, radius, 0, 90);
        Line(x2 - radius, y2, x + radius, y2);
        Arc(x + radius, y2 - radius, radius, 90, 180);
        Line(x, y2 - radius, x, y + radius);
        Arc(x + radius, y + radius, radius, 180, 270);
    }

    /// <summary>Rounded rectangle around a centre point.</summary>
    public void CenterRoundedRectangle(Expr centerX, Expr centerY, Expr width, Expr height, Expr radius) =>
        RoundedRectangle(centerX - width / 2, centerY - height / 2, width, height, radius);

    /// <summary>Stadium (slot) between two centre points, any orientation.</summary>
    public void Slot(Expr x1, Expr y1, Expr x2, Expr y2, Expr width)
    {
        var r = width / 2;
        var angle = new Expr($"atan2({(y2 - y1).Text}, {(x2 - x1).Text})");
        // Offset from the centre line to the right side of the slot.
        var dx = r * new Expr($"sin({angle.Text})");
        var dy = -r * new Expr($"cos({angle.Text})");
        Line(x1 + dx, y1 + dy, x2 + dx, y2 + dy);
        Arc(x2, y2, r, angle - 90, angle + 90);
        Line(x2 - dx, y2 - dy, x1 - dx, y1 - dy);
        Arc(x1, y1, r, angle + 90, angle + 270);
    }

    /// <summary>Closed polygon through the given points.</summary>
    public void Polygon(params (Expr X, Expr Y)[] points)
    {
        if (points.Length < 3)
        {
            throw new ArgumentException("A polygon needs at least 3 points.", nameof(points));
        }
        for (var i = 0; i < points.Length; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Length]);
            Line(a.X, a.Y, b.X, b.Y);
        }
    }

    private SketchCurveRef Add(SketchEntity entity)
    {
        Feature.Entities.Add(entity);
        return new SketchCurveRef(this, entity.Id);
    }
}

/// <summary>A curve in a sketch.</summary>
public sealed record SketchCurveRef(Sketch Sketch, string EntityId)
{
    /// <summary>Use a sketch line as a revolve axis.</summary>
    public static implicit operator Axis(SketchCurveRef line) => new(new SketchLineAxis(line.Sketch.Id, line.EntityId));
}

public sealed record SketchRectangle(SketchCurveRef Bottom, SketchCurveRef Right, SketchCurveRef Top, SketchCurveRef Left);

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
