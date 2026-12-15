using System.Collections.Immutable;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Features;

public enum HoleKind
{
    Simple,
    Counterbore,
    Countersink,
}

/// <summary>
/// Holes drilled at sketch points, into the material (against the sketch normal unless
/// flipped). Faces are named <c>{id}/wall</c>, <c>{id}/counterbore</c>,
/// <c>{id}/countersink</c> and <c>{id}/floor</c>.
/// </summary>
public sealed class HoleFeature : Feature, IBodyOperation
{
    // Tools start a little above the sketch plane so they cut cleanly through a face lying on it.
    private const double Lift = 0.01;

    public override string DisplayType => "Hole";

    public required string SketchId { get; set; }

    /// <summary>Sketch point ids; empty means every point of the sketch.</summary>
    public List<string> Points { get; set; } = [];

    public HoleKind Kind { get; set; } = HoleKind.Simple;
    public Expr Diameter { get; set; } = 3.4;
    public ExtentKind Extent { get; set; } = ExtentKind.Distance;
    public Expr Depth { get; set; } = 10;
    public Expr CounterboreDiameter { get; set; } = 6.5;
    public Expr CounterboreDepth { get; set; } = 3.4;
    public Expr CountersinkDiameter { get; set; } = 6.5;
    public Expr CountersinkAngle { get; set; } = "90 deg";

    /// <summary>Drill along the sketch normal instead of against it.</summary>
    public bool Flip { get; set; }

    /// <summary>Bodies to cut; empty means every body the holes touch.</summary>
    public List<string> Participants { get; set; } = [];

    /// <inheritdoc/>
    public List<string>? ExcludedBodies { get; set; }

    FeatureOperation IBodyOperation.Operation => FeatureOperation.Cut;

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        if (SketchId.Length == 0)
        {
            throw new ModelException("No position yet: click a planar face to place a hole.");
        }
        if (!state.Sketches.TryGetValue(SketchId, out var sketch))
        {
            throw new ModelException($"Sketch '{SketchId}' doesn't exist at this point of the timeline.");
        }
        var points = sketch.Curves
            .Where(c => c.Value is PointCurve && (Points.Count == 0 || Points.Contains(c.Key)))
            .Select(c => sketch.Plane.ToWorld(((PointCurve)c.Value).Position))
            .ToList();
        if (points.Count == 0)
        {
            throw new ModelException("Hole needs sketch points (add points to the sketch).");
        }

        var radius = context.Length(Diameter) / 2;
        if (radius <= 0)
        {
            throw new ModelException("Hole diameter must be positive.");
        }
        var direction = sketch.Plane.Normal * (Flip ? 1 : -1);
        var depth = Extent == ExtentKind.ThroughAll
            ? 2 * (state.Bounds?.Size.Length ?? 0) + 1
            : context.Length(Depth);
        if (depth <= 0)
        {
            throw new ModelException("Hole depth must be positive.");
        }

        var (boreRadius, boreDepth, sinkRadius, sinkHalfAngle) = (0.0, 0.0, 0.0, 0.0);
        if (Kind == HoleKind.Counterbore)
        {
            (boreRadius, boreDepth) = (context.Length(CounterboreDiameter) / 2, context.Length(CounterboreDepth));
            if (boreRadius <= radius || boreDepth <= 0 || boreDepth >= depth)
            {
                throw new ModelException("Counterbore must be wider than the hole and shallower than it.");
            }
        }
        else if (Kind == HoleKind.Countersink)
        {
            (sinkRadius, sinkHalfAngle) = (context.Length(CountersinkDiameter) / 2, context.Angle(CountersinkAngle) / 2);
            if (sinkRadius <= radius || sinkHalfAngle <= 0 || sinkHalfAngle >= Math.PI / 2)
            {
                throw new ModelException("Countersink must be wider than the hole, with an angle between 0 and 180°.");
            }
        }

        Shape? tool = null;
        foreach (var point in points)
        {
            var top = point - direction * Lift;
            var one = Shape.Cylinder(top, direction, radius, depth + Lift);
            if (Kind == HoleKind.Counterbore)
            {
                one = one.Fuse(Shape.Cylinder(top, direction, boreRadius, boreDepth + Lift));
            }
            else if (Kind == HoleKind.Countersink)
            {
                var tan = Math.Tan(sinkHalfAngle);
                var height = (sinkRadius - radius) / tan;
                one = one.Fuse(Shape.Cone(top, direction, sinkRadius + Lift * tan, radius, height + Lift));
            }
            tool = tool is null ? one : tool.Fuse(one);
        }

        var names = tool!.Faces().Select(f => ImmutableHashSet.Create(StringComparer.Ordinal, context.FeatureId, context.FaceName(f.Type switch
        {
            SurfaceType.Cylinder when Math.Abs(f.Radius - radius) < 1e-6 => "wall",
            SurfaceType.Cylinder => "counterbore",
            SurfaceType.Cone => "countersink",
            _ => "floor",
        }))).ToImmutableArray();
        return SolidOperation.Apply(context, state, tool, names, this);
    }
}

/// <summary>Common screw holes for 3D-printed parts (ISO 273 medium clearance, ISO 4762/10642 heads).</summary>
public static class HolePresets
{
    /// <param name="Depth">For blind holes such as heat-set inserts; null keeps the current depth.</param>
    public sealed record Preset(string Name, HoleKind Kind, double Diameter, double? Depth = null,
        double CounterboreDiameter = 0, double CounterboreDepth = 0, double CountersinkDiameter = 0);

    public static IReadOnlyList<Preset> All { get; } =
    [
        new("M2 clearance", HoleKind.Simple, 2.4),
        new("M2.5 clearance", HoleKind.Simple, 2.9),
        new("M3 clearance", HoleKind.Simple, 3.4),
        new("M4 clearance", HoleKind.Simple, 4.5),
        new("M5 clearance", HoleKind.Simple, 5.5),
        new("M6 clearance", HoleKind.Simple, 6.6),
        new("M2 socket head counterbore", HoleKind.Counterbore, 2.4, CounterboreDiameter: 4.4, CounterboreDepth: 2.2),
        new("M2.5 socket head counterbore", HoleKind.Counterbore, 2.9, CounterboreDiameter: 5.5, CounterboreDepth: 2.7),
        new("M3 socket head counterbore", HoleKind.Counterbore, 3.4, CounterboreDiameter: 6.5, CounterboreDepth: 3.3),
        new("M4 socket head counterbore", HoleKind.Counterbore, 4.5, CounterboreDiameter: 8, CounterboreDepth: 4.4),
        new("M5 socket head counterbore", HoleKind.Counterbore, 5.5, CounterboreDiameter: 10, CounterboreDepth: 5.4),
        new("M6 socket head counterbore", HoleKind.Counterbore, 6.6, CounterboreDiameter: 11, CounterboreDepth: 6.4),
        new("M3 countersunk", HoleKind.Countersink, 3.4, CountersinkDiameter: 6.5),
        new("M4 countersunk", HoleKind.Countersink, 4.5, CountersinkDiameter: 9),
        new("M5 countersunk", HoleKind.Countersink, 5.5, CountersinkDiameter: 10.5),
        new("M6 countersunk", HoleKind.Countersink, 6.6, CountersinkDiameter: 12.6),
        new("M2 heat-set insert", HoleKind.Simple, 3.2, Depth: 4),
        new("M2.5 heat-set insert", HoleKind.Simple, 3.6, Depth: 5),
        new("M3 heat-set insert", HoleKind.Simple, 4.0, Depth: 6),
        new("M4 heat-set insert", HoleKind.Simple, 5.6, Depth: 8),
        new("M3 tapped (printed thread)", HoleKind.Simple, 2.5),
    ];

    /// <summary>Sets a hole's kind and sizes from a preset.</summary>
    public static void Apply(HoleFeature hole, Preset preset)
    {
        hole.Kind = preset.Kind;
        hole.Diameter = Format(preset.Diameter);
        if (preset.Depth is { } depth)
        {
            hole.Extent = ExtentKind.Distance;
            hole.Depth = Format(depth);
        }
        if (preset.Kind == HoleKind.Counterbore)
        {
            hole.CounterboreDiameter = Format(preset.CounterboreDiameter);
            hole.CounterboreDepth = Format(preset.CounterboreDepth);
        }
        if (preset.Kind == HoleKind.Countersink)
        {
            hole.CountersinkDiameter = Format(preset.CountersinkDiameter);
            hole.CountersinkAngle = "90 deg";
        }
    }

    private static Expr Format(double value) => new($"{value.ToString(System.Globalization.CultureInfo.InvariantCulture)} mm");
}
