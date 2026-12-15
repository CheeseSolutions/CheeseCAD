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
        var names = ProfileSweep.Names(context, result, entities, angle < 0);
        return SolidOperation.Apply(context, state, result.Shape, names, this);
    }
}
