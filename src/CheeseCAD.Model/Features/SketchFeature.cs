using System.Collections.Immutable;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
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

    /// <summary>Geometric constraints and dimensions, solved whenever the sketch regenerates.</summary>
    public List<SketchConstraint> Constraints { get; set; } = [];

    public int NextEntityNumber { get; set; } = 1;

    public int NextConstraintNumber { get; set; } = 1;

    /// <summary>A fresh entity id (<c>e1</c>, <c>e2</c>, ...); ids are never reused.</summary>
    public string NewEntityId() => $"e{NextEntityNumber++}";

    /// <summary>A fresh constraint id (<c>c1</c>, <c>c2</c>, ...).</summary>
    public string NewConstraintId() => $"c{NextConstraintNumber++}";

    /// <summary>Solves the sketch with the given parameter values (and optionally dragged points).</summary>
    // Dimension label positions don't change the geometry: moving one shouldn't rebuild anything.
    internal override string CacheJson()
    {
        var copy = (SketchFeature)MemberwiseClone();
        copy.Constraints = [.. Constraints.Select(c => c is SketchDimension { Label: not null } d ? d with { Label = null } : c)];
        return Json(copy);
    }

    public SketchSolution Solve(ParameterValues parameters, IReadOnlyDictionary<string, Vec2>? moved = null, bool pin = false) =>
        SketchSolver.Solve(Entities, Constraints, parameters, moved, pin);

    /// <summary>
    /// Stores solved geometry as the entities' new positions (plain numbers), e.g. after
    /// the user dragged something. Expressions in entity positions are replaced; dimensions
    /// keep their expressions.
    /// </summary>
    /// <param name="only">If given, only these entities take their solved geometry; the rest keep their expressions.</param>
    public void ApplySolution(SketchSolution solution, IReadOnlySet<string>? only = null)
    {
        Entities = [.. Entities.Select(e => (only is null || only.Contains(e.Id)) && solution.Curves.TryGetValue(e.Id, out var c) ? SketchEntity.FromCurve(e, c) : e)];
    }

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var plane = Plane.Resolve(state);
        var solution = Solve(context.Parameters);
        if (solution.Conflicting.Count > 0)
        {
            throw new ModelException($"Sketch is over-constrained: {SketchConstraint.Describe(Constraints, solution.Conflicting)} conflict.");
        }
        if (solution.Status != Sketch.SolveStatus.Success)
        {
            throw new ModelException($"Sketch constraints can't be satisfied ({solution.Status}).");
        }
        if (solution.Redundant.Count > 0)
        {
            context.Warn($"Redundant constraints (implied by others; delete them): {SketchConstraint.Describe(Constraints, solution.Redundant)}.");
        }

        var ids = ImmutableArray.CreateBuilder<string>();
        var edges = ImmutableArray.CreateBuilder<Shape>();
        foreach (var entity in Entities)
        {
            var curve = solution.Curves[entity.Id];
            if (!entity.Construction && curve is not PointCurve)
            {
                ids.Add(entity.Id);
                edges.Add(curve.ToEdge(plane));
            }
        }
        var curves = solution.Curves.ToImmutableDictionary(StringComparer.Ordinal);
        var result = new SketchResult(context.FeatureId, plane, curves, ids.ToImmutable(), edges.ToImmutable()) { Solution = solution };
        return state with { Sketches = state.Sketches.SetItem(context.FeatureId, result) };
    }
}
