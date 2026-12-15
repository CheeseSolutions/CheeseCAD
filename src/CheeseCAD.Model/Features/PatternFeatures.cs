using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Features;

public enum PatternKind
{
    /// <summary>Copies along a direction, <see cref="PatternFeature.Spacing"/> apart.</summary>
    Linear,
    /// <summary>Copies around an axis, spread evenly over <see cref="PatternFeature.Angle"/>.</summary>
    Circular,
}

internal static class BodyCopies
{
    /// <summary>
    /// Adds transformed copies of bodies: joined into their source body, or as new bodies.
    /// Copies keep their source's face names (so references select every copy) plus
    /// <c>{id}/copy</c> and <c>{id}/copy{n}</c>.
    /// </summary>
    public static ModelState Add(FeatureContext context, ModelState state, IReadOnlyList<string> bodies, bool join,
        IReadOnlyList<Func<Shape, Shape>> copies)
    {
        if (bodies.Count == 0)
        {
            throw new ModelException("Select at least one body.");
        }
        foreach (var bodyId in bodies)
        {
            var body = state.GetBody(bodyId);
            var (shape, names) = (body.Shape, body.FaceNames);
            for (var n = 0; n < copies.Count; n++)
            {
                var copy = copies[n](body.Shape);
                var copyNames = body.FaceNames
                    .Select(set => set.Union([context.FaceName("copy"), context.FaceName($"copy{n + 1}")]))
                    .ToImmutableArray();
                if (copy.Faces().Count != copyNames.Length)
                {
                    copyNames = [.. copy.Faces().Select(_ => ImmutableHashSet.Create(StringComparer.Ordinal, context.FaceName("copy"), context.FaceName($"copy{n + 1}")))];
                }
                if (join)
                {
                    (shape, names) = SolidOperation.Combine(context, BooleanOp.Fuse, shape, names, copy, copyNames);
                }
                else
                {
                    state = state.AddBody($"{context.FeatureId}.{bodyId}.{n + 1}", copy, copyNames);
                }
            }
            if (join)
            {
                state = state.WithBody(body.With(shape, names));
            }
        }
        return state;
    }
}

/// <summary>Repeats bodies along a direction or around an axis.</summary>
public sealed class PatternFeature : Feature
{
    public override string DisplayType => "Pattern";

    public required List<string> Bodies { get; set; }
    public PatternKind Kind { get; set; } = PatternKind.Linear;

    /// <summary>Direction (linear) or rotation axis (circular).</summary>
    public AxisRef Axis { get; set; } = AxisRef.X;

    /// <summary>Number of instances, the original included.</summary>
    public Expr Count { get; set; } = 3;
    public Expr Spacing { get; set; } = 10;
    public Expr Angle { get; set; } = "360 deg";
    public bool Flip { get; set; }

    /// <summary>Fuse the copies into the original body (else each copy is a new body).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] // "false" isn't the default here: leaving it out would read back as true
    public bool Join { get; set; } = true;

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var count = (int)Math.Round(context.Scalar(Count));
        if (count < 2 || count > 1000)
        {
            throw new ModelException("Pattern count must be between 2 and 1000.");
        }
        var (origin, direction) = Axis.Resolve(state);
        direction = direction.Normalized() * (Flip ? -1 : 1);
        var copies = new List<Func<Shape, Shape>>();
        if (Kind == PatternKind.Linear)
        {
            var spacing = context.Length(Spacing);
            for (var i = 1; i < count; i++)
            {
                var offset = direction * (spacing * i);
                copies.Add(s => s.Transformed(Transform3.Translation(offset)));
            }
        }
        else
        {
            var total = context.Angle(Angle);
            // A full turn spreads count instances evenly; less than that includes both ends.
            var step = Math.Abs(Math.Abs(total) - 2 * Math.PI) < 1e-9 ? total / count : total / (count - 1);
            for (var i = 1; i < count; i++)
            {
                var angle = step * i;
                copies.Add(s => s.Transformed(Transform3.Rotation(origin, direction, angle)));
            }
        }
        return BodyCopies.Add(context, state, Bodies, Join, copies);
    }
}

/// <summary>Mirrors bodies across a plane.</summary>
public sealed class MirrorFeature : Feature
{
    public override string DisplayType => "Mirror";

    public required List<string> Bodies { get; set; }
    public PlaneRef Plane { get; set; } = PlaneRef.YZ;

    /// <summary>Fuse the mirror image into the original body (else it's a new body).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] // "false" isn't the default here: leaving it out would read back as true
    public bool Join { get; set; } = true;

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var plane = Plane.Resolve(state);
        return BodyCopies.Add(context, state, Bodies, Join, [s => s.Mirrored(plane.Origin, plane.Normal)]);
    }
}
