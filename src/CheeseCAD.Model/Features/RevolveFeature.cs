using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Features;

/// <summary>Revolves sketch profiles around an axis. Face names as for <see cref="ExtrudeFeature"/>.</summary>
public sealed class RevolveFeature : Feature, IBodyOperation
{
    public override string DisplayType => "Revolve";

    public required ProfileRef Profile { get; set; }
    public required AxisRef Axis { get; set; }
    public Expr Angle { get; set; } = "360 deg";
    public bool Symmetric { get; set; }
    public bool Flip { get; set; }
    public FeatureOperation Operation { get; set; } = FeatureOperation.NewBody;
    public List<string> Participants { get; set; } = [];

    /// <inheritdoc/>
    public List<string>? ExcludedBodies { get; set; }

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var (sketch, regions) = Profile.Resolve(state, context.Parameters);
        var profile = Shape.FuseFaces([.. regions.Select(r => r.Face)]);
        var entities = sketch.EntityOfEdges(profile);
        var (origin, direction) = Axis.Resolve(state);
        direction = direction.Normalized();
        CheckAxis(sketch.Plane, profile, origin, direction);
        if (Flip)
        {
            direction = -direction;
        }

        var angle = context.Angle(Angle);
        if (Math.Abs(angle) < 1e-9)
        {
            throw new ModelException("Revolve angle must not be zero.");
        }
        angle = Math.Clamp(angle, -2 * Math.PI, 2 * Math.PI);
        if (Symmetric && Math.Abs(angle) < 2 * Math.PI)
        {
            profile = profile.Transformed(Transform3.Rotation(origin, direction, -angle / 2));
        }

        var result = profile.Revolve(origin, direction, angle);
        ProfileSweep.Check(this, result.Shape);
        var names = ProfileSweep.Names(context, result, entities, angle < 0);
        return SolidOperation.Apply(context, state, result.Shape, names, this);
    }

    /// <summary>
    /// Refuses axes that can't give a solid. The kernel doesn't: it returns a flat or self-intersecting "solid", and
    /// later booleans with it can run until the memory is gone.
    /// </summary>
    private static void CheckAxis(Plane3 plane, Shape profile, Vec3 origin, Vec3 direction)
    {
        if (Math.Abs(Vec3.Dot(direction, plane.Normal)) > 1 - 1e-9)
        {
            throw new ModelException("Revolve: the axis is perpendicular to the sketch, so the profile would only turn in its own plane. Pick an axis in the sketch plane.");
        }
        if (Math.Abs(Vec3.Dot(direction, plane.Normal)) > 1e-9)
        {
            return;
        }
        var across = Vec3.Cross(plane.Normal, direction);
        var (min, max) = (double.MaxValue, double.MinValue);
        var points = profile.EdgePolylines().Points;
        for (var i = 0; i + 2 < points.Length; i += 3)
        {
            var side = Vec3.Dot(new Vec3(points[i], points[i + 1], points[i + 2]) - origin, across);
            (min, max) = (Math.Min(min, side), Math.Max(max, side));
        }
        if (min < -Tolerance && max > Tolerance)
        {
            throw new ModelException("Revolve: the axis goes through the profile. The profile must be on one side of it.");
        }
    }

    private const double Tolerance = 1e-4;
}
