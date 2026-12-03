using System.Collections.Immutable;
using CheeseCAD.Kernel;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Features;

/// <summary>A 2D sketch on a plane. Its closed regions are profiles for extrude/revolve.</summary>
public sealed class SketchFeature : Feature
{
    public override string DisplayType => "Sketch";

    public PlaneRef Plane { get; set; } = PlaneRef.XY;

    public List<SketchEntity> Entities { get; set; } = [];

    public int NextEntityNumber { get; set; } = 1;

    /// <summary>A fresh entity id (<c>e1</c>, <c>e2</c>, ...); ids are never reused.</summary>
    public string NewEntityId() => $"e{NextEntityNumber++}";

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var plane = Plane.Resolve(state);
        var curves = ImmutableDictionary.CreateBuilder<string, SketchCurve>(StringComparer.Ordinal);
        var ids = ImmutableArray.CreateBuilder<string>();
        var edges = ImmutableArray.CreateBuilder<Shape>();
        foreach (var entity in Entities)
        {
            SketchCurve curve;
            try
            {
                curve = entity.Evaluate(context.Parameters);
            }
            catch (Expressions.ExpressionException e)
            {
                throw new ModelException($"Sketch entity {entity.Id}: {e.Message}");
            }
            if (!curves.TryAdd(entity.Id, curve))
            {
                throw new ModelException($"Sketch entity id '{entity.Id}' is used twice.");
            }
            if (!entity.Construction)
            {
                ids.Add(entity.Id);
                edges.Add(curve.ToEdge(plane));
            }
        }
        var result = new SketchResult(context.FeatureId, plane, curves.ToImmutable(), ids.ToImmutable(), edges.ToImmutable());
        return state with { Sketches = state.Sketches.SetItem(context.FeatureId, result) };
    }
}
