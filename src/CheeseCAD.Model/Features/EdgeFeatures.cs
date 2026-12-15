using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Features;

/// <summary>Base for features that modify selected edges body by body.</summary>
public abstract class EdgeFeature : Feature
{
    public required EdgeQuery Edges { get; set; }

    /// <summary>Role name of the faces the feature creates, e.g. "fillet".</summary>
    protected abstract string Role { get; }

    /// <summary>The radius or distance.</summary>
    protected abstract double Size(FeatureContext context);

    protected abstract OperationResult Apply(FeatureContext context, Shape shape, IReadOnlyCollection<int> edges);

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var edges = Edges.Resolve(state).ToList();
        if (edges.Count == 0)
        {
            throw new ModelException($"{DisplayType}: the edge selection is empty.");
        }
        foreach (var group in edges.GroupBy(e => e.Body.Id))
        {
            var body = state.GetBody(group.Key);
            var indices = group.Select(e => e.Index).Distinct().ToList();
            OperationResult result;
            try
            {
                result = Apply(context, body.Shape, indices);
            }
            catch (KernelException e) when (e.Message.StartsWith("Standard_", StringComparison.Ordinal))
            {
                // The kernel's own words ("ChFi3d_Builder:only 2 faces") mean nothing to a user.
                throw new ModelException($"{DisplayType} can't be made on these edges: try a smaller size, or fewer edges at once.");
            }
            // Where the size doesn't fit, the kernel may "succeed" and lose or add whole parts of the body. Broken
            // geometry alone is only a warning (see Regenerator): the body is often still usable.
            var size = Size(context);
            var limit = 10 * size * size * group.Sum(e => e.Info.Length) + 1;
            if (Math.Abs(result.Shape.Volume - body.Shape.Volume) > limit && !result.Shape.IsValid)
            {
                throw new ModelException($"{DisplayType} doesn't fit on these edges: try a smaller size.");
            }
            var extra = new Dictionary<int, IEnumerable<string>>();
            foreach (var edge in indices)
            {
                foreach (var face in result.History.GeneratedFromEdge(0, edge))
                {
                    extra[face] = [context.FaceName(Role)];
                }
            }
            var names = Body.NameFaces(result, [body.FaceNames], context.FeatureId, extra, fallbackRole: Role);
            state = state.WithBody(body.With(result.Shape, names));
        }
        return state;
    }
}

/// <summary>Rounds edges with a constant radius. New faces are named <c>{id}/fillet</c>.</summary>
public sealed class FilletFeature : EdgeFeature
{
    public override string DisplayType => "Fillet";
    protected override string Role => "fillet";

    public Expr Radius { get; set; } = 1;

    protected override double Size(FeatureContext context) => context.Length(Radius);

    protected override OperationResult Apply(FeatureContext context, Shape shape, IReadOnlyCollection<int> edges) =>
        shape.Fillet(edges, context.Length(Radius));
}

/// <summary>Bevels edges with an equal distance. New faces are named <c>{id}/chamfer</c>.</summary>
public sealed class ChamferFeature : EdgeFeature
{
    public override string DisplayType => "Chamfer";
    protected override string Role => "chamfer";

    public Expr Distance { get; set; } = 1;

    protected override double Size(FeatureContext context) => context.Length(Distance);

    protected override OperationResult Apply(FeatureContext context, Shape shape, IReadOnlyCollection<int> edges) =>
        shape.Chamfer(edges, context.Length(Distance));
}

/// <summary>Hollows a body, opening the selected faces. Inner faces are named <c>{id}/inner</c>.</summary>
public sealed class ShellFeature : Feature
{
    public override string DisplayType => "Shell";

    /// <summary>Faces to remove (all on one body).</summary>
    public required FaceQuery OpenFaces { get; set; }
    /// <summary>Wall thickness, measured inwards.</summary>
    public Expr Thickness { get; set; } = 2;

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var faces = OpenFaces.Resolve(state).ToList();
        if (faces.Count == 0)
        {
            throw new ModelException("Shell: select at least one face to open.");
        }
        var bodies = faces.Select(f => f.Body.Id).Distinct().ToList();
        if (bodies.Count != 1)
        {
            throw new ModelException("Shell: the open faces must all be on one body.");
        }
        var body = state.GetBody(bodies[0]);
        OperationResult result;
        try
        {
            result = body.Shape.Shell([.. faces.Select(f => f.Index).Distinct()], context.Length(Thickness));
        }
        catch (KernelException e) when (e.Message.StartsWith("Standard_", StringComparison.Ordinal))
        {
            throw new ModelException("Shell can't be made here: try a thinner wall, or other faces to open.");
        }
        var names = Body.NameFaces(result, [body.FaceNames], context.FeatureId, fallbackRole: "inner");
        return state.WithBody(body.With(result.Shape, names));
    }
}

/// <summary>Combines bodies: joins, cuts or intersects the target with tool bodies.</summary>
public sealed class CombineFeature : Feature
{
    public override string DisplayType => "Combine";

    public required string Target { get; set; }
    public required List<string> Tools { get; set; }
    public FeatureOperation Operation { get; set; } = FeatureOperation.Join;
    public bool KeepTools { get; set; }

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        if (Operation == FeatureOperation.NewBody)
        {
            throw new ModelException("Combine needs Join, Cut or Intersect.");
        }
        var target = state.GetBody(Target);
        if (Tools.Contains(Target))
        {
            throw new ModelException($"Combine: {target.Name} can't be both the target and a tool.");
        }
        var op = Operation switch
        {
            FeatureOperation.Join => BooleanOp.Fuse,
            FeatureOperation.Cut => BooleanOp.Cut,
            _ => BooleanOp.Common,
        };
        var (shape, names) = (target.Shape, target.FaceNames);
        foreach (var toolId in Tools)
        {
            var tool = state.GetBody(toolId);
            (shape, names) = SolidOperation.Combine(context, op, shape, names, tool.Shape, tool.FaceNames);
            if (!KeepTools)
            {
                state = state.WithoutBody(toolId);
            }
        }
        return shape.Count(TopologyKind.Solid) == 0
            ? throw new ModelException($"Combine: nothing of {target.Name} would be left.")
            : state.WithBody(target.With(shape, names));
    }
}

/// <summary>A construction plane offset from another plane.</summary>
public sealed class OffsetPlaneFeature : Feature
{
    public override string DisplayType => "Plane";

    public required PlaneRef Base { get; set; }
    public Expr Offset { get; set; } = 10;

    public override ModelState Execute(FeatureContext context, ModelState state) =>
        state with { Planes = state.Planes.SetItem(context.FeatureId, Base.Resolve(state).Offset(context.Length(Offset))) };
}
