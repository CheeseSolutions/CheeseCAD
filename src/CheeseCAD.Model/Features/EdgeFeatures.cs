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
            var result = Apply(context, body.Shape, indices);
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

    protected override OperationResult Apply(FeatureContext context, Shape shape, IReadOnlyCollection<int> edges) =>
        shape.Fillet(edges, context.Length(Radius));
}

/// <summary>Bevels edges with an equal distance. New faces are named <c>{id}/chamfer</c>.</summary>
public sealed class ChamferFeature : EdgeFeature
{
    public override string DisplayType => "Chamfer";
    protected override string Role => "chamfer";

    public Expr Distance { get; set; } = 1;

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
        var result = body.Shape.Shell([.. faces.Select(f => f.Index).Distinct()], context.Length(Thickness));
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
        return state.WithBody(target.With(shape, names));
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
