using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Features;

public enum ExtentKind
{
    /// <summary>A given distance (negative goes the other way).</summary>
    Distance,
    /// <summary>Far enough to pass through every body.</summary>
    ThroughAll,
}

/// <summary>
/// Extrudes sketch profiles along the sketch normal. Faces it creates are named
/// <c>{id}/start</c>, <c>{id}/end</c> and <c>{id}/side/{sketch entity}</c>.
/// </summary>
public sealed class ExtrudeFeature : Feature, IBodyOperation
{
    public override string DisplayType => "Extrude";

    public required ProfileRef Profile { get; set; }
    public ExtentKind Extent { get; set; } = ExtentKind.Distance;
    public Expr Distance { get; set; } = 10;
    /// <summary>Extend equally to both sides; <see cref="Distance"/> is the total length.</summary>
    public bool Symmetric { get; set; }
    /// <summary>Extrude against the sketch normal.</summary>
    public bool Flip { get; set; }
    /// <summary>Start this far from the sketch plane (along the normal).</summary>
    public Expr StartOffset { get; set; } = 0;
    public FeatureOperation Operation { get; set; } = FeatureOperation.NewBody;
    /// <summary>Bodies to join/cut/intersect; empty means every body the extrusion touches.</summary>
    public List<string> Participants { get; set; } = [];

    /// <inheritdoc/>
    public List<string>? ExcludedBodies { get; set; }

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        var (sketch, regions) = Profile.Resolve(state, context.Parameters);
        var profile = Shape.FuseFaces([.. regions.Select(r => r.Face)]);
        var entities = sketch.EntityOfEdges(profile);
        var normal = sketch.Plane.Normal * (Flip ? -1 : 1);

        double length;
        if (Extent == ExtentKind.ThroughAll)
        {
            var bounds = state.Bounds is { } b ? b.Union(profile.Bounds) : profile.Bounds;
            length = 2 * bounds.Size.Length + 1;
        }
        else
        {
            length = context.Length(Distance);
            if (Math.Abs(length) < 1e-9)
            {
                throw new ModelException("Extrude distance must not be zero.");
            }
        }

        var start = sketch.Plane.Normal * context.Length(StartOffset);
        if (Symmetric)
        {
            start -= normal * (length / 2);
        }
        if (start.Length > 0)
        {
            profile = profile.Transformed(Transform3.Translation(start));
        }

        var result = profile.Prism(normal * length);
        ProfileSweep.Check(this, result.Shape);
        var names = ProfileSweep.Names(context, result, entities, length < 0);
        return SolidOperation.Apply(context, state, result.Shape, names, this);
    }
}

internal static class ProfileSweep
{
    /// <summary>
    /// Refuses a solid with broken geometry. It comes from a profile whose regions don't unite cleanly (curves that
    /// almost coincide), and everything built on it would be unreliable: booleans with it can even run out of memory.
    /// </summary>
    public static void Check(Feature feature, Shape solid)
    {
        if (!solid.IsValid)
        {
            throw new ModelException($"{feature.DisplayType}: the picked profiles don't form a clean area (curves that almost coincide?). Pick fewer profiles, or tidy up the sketch.");
        }
    }

    /// <summary>Face names for a swept profile: caps plus one side role per sketch entity.</summary>
    public static System.Collections.Immutable.ImmutableArray<System.Collections.Immutable.ImmutableHashSet<string>> Names(
        FeatureContext context, OperationResult result, string?[] edgeEntities, bool reversed)
    {
        var extra = new Dictionary<int, IEnumerable<string>>();
        void Add(int face, string role)
        {
            extra[face] = extra.TryGetValue(face, out var existing) ? existing.Append(context.FaceName(role)) : [context.FaceName(role)];
        }
        // With a negative distance the prism's first cap is on the far side.
        foreach (var f in result.History.StartCaps)
        {
            Add(f, reversed ? "end" : "start");
        }
        foreach (var f in result.History.EndCaps)
        {
            Add(f, reversed ? "start" : "end");
        }
        for (var edge = 0; edge < edgeEntities.Length && edge < result.History.EdgeCount(0); edge++)
        {
            foreach (var f in result.History.GeneratedFromEdge(0, edge))
            {
                Add(f, edgeEntities[edge] is { } entity ? $"side/{entity}" : "side");
            }
        }
        return Body.NameFaces(result, [null], context.FeatureId, extra, fallbackRole: "side");
    }
}
