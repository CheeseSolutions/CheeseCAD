using System.Collections.Immutable;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Features;

/// <summary>How a feature's new solid combines with existing bodies (as in Fusion).</summary>
public enum FeatureOperation
{
    NewBody,
    Join,
    Cut,
    Intersect,
}

internal static class SolidOperation
{
    /// <summary>
    /// Applies a feature's tool solid to the model. Participants default to every
    /// body whose bounding box overlaps the tool.
    /// </summary>
    public static ModelState Apply(FeatureContext context, ModelState state, Shape tool,
        ImmutableArray<ImmutableHashSet<string>> toolNames, FeatureOperation operation, IReadOnlyList<string>? participants)
    {
        if (operation == FeatureOperation.NewBody)
        {
            return state.AddBody(context.FeatureId, tool, toolNames);
        }

        var targets = participants is { Count: > 0 }
            ? participants.Select(state.GetBody).ToList()
            : state.Bodies.Where(b => Overlaps(b.Shape.Bounds, tool.Bounds)).ToList();

        if (targets.Count == 0)
        {
            if (operation == FeatureOperation.Join)
            {
                return state.AddBody(context.FeatureId, tool, toolNames);
            }
            throw new ModelException($"{operation} doesn't touch any body.");
        }

        switch (operation)
        {
            case FeatureOperation.Join:
                {
                    var first = targets[0];
                    var (shape, names) = Combine(context, BooleanOp.Fuse, first.Shape, first.FaceNames, tool, toolNames);
                    foreach (var other in targets.Skip(1))
                    {
                        (shape, names) = Combine(context, BooleanOp.Fuse, shape, names, other.Shape, other.FaceNames);
                        state = state.WithoutBody(other.Id);
                    }
                    return state.WithBody(first.With(shape, names));
                }
            case FeatureOperation.Cut:
            case FeatureOperation.Intersect:
                {
                    var op = operation == FeatureOperation.Cut ? BooleanOp.Cut : BooleanOp.Common;
                    foreach (var target in targets)
                    {
                        var (shape, names) = Combine(context, op, target.Shape, target.FaceNames, tool, toolNames);
                        state = shape.Count(TopologyKind.Solid) == 0
                            ? state.WithoutBody(target.Id)
                            : state.WithBody(target.With(shape, names));
                    }
                    return state;
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    public static (Shape Shape, ImmutableArray<ImmutableHashSet<string>> Names) Combine(FeatureContext context, BooleanOp op,
        Shape a, ImmutableArray<ImmutableHashSet<string>> aNames, Shape b, ImmutableArray<ImmutableHashSet<string>> bNames)
    {
        var result = a.Boolean(op, b);
        return (result.Shape, Body.NameFaces(result, [aNames, bNames], context.FeatureId));
    }

    private static bool Overlaps(Box3 a, Box3 b)
    {
        const double tolerance = 1e-6;
        return a.Min.X <= b.Max.X + tolerance && b.Min.X <= a.Max.X + tolerance &&
               a.Min.Y <= b.Max.Y + tolerance && b.Min.Y <= a.Max.Y + tolerance &&
               a.Min.Z <= b.Max.Z + tolerance && b.Min.Z <= a.Max.Z + tolerance;
    }
}
