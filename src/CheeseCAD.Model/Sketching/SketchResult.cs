using System.Collections.Immutable;
using CheeseCAD.Kernel;

namespace CheeseCAD.Model.Sketching;

/// <summary>A closed region of a sketch, usable as an extrusion/revolution profile.</summary>
public sealed record SketchRegion(Shape Face, double Area);

/// <summary>An evaluated sketch: its plane, curves, edges and (lazily) its regions.</summary>
public sealed class SketchResult
{
    private readonly Lazy<IReadOnlyList<SketchRegion>> _regions;

    public SketchResult(string featureId, Plane3 plane, ImmutableDictionary<string, SketchCurve> curves, ImmutableArray<string> profileEntityIds, ImmutableArray<Shape> profileEdges)
    {
        FeatureId = featureId;
        Plane = plane;
        Curves = curves;
        ProfileEntityIds = profileEntityIds;
        ProfileEdges = profileEdges;
        _regions = new Lazy<IReadOnlyList<SketchRegion>>(() => ProfileEdges.IsEmpty
            ? []
            : [.. Shape.PlanarRegions(ProfileEdges, Plane).Select(f => new SketchRegion(f, f.Area))]);
    }

    public string FeatureId { get; }

    /// <summary>Solver outcome: degrees of freedom, redundant constraints.</summary>
    public SketchSolution? Solution { get; init; }
    public Plane3 Plane { get; }
    public ImmutableDictionary<string, SketchCurve> Curves { get; }

    /// <summary>Entity ids of the non-construction curves, parallel to <see cref="ProfileEdges"/>.</summary>
    public ImmutableArray<string> ProfileEntityIds { get; }
    public ImmutableArray<Shape> ProfileEdges { get; }

    /// <summary>All closed regions the profile curves form (overlaps produce separate regions).</summary>
    public IReadOnlyList<SketchRegion> Regions => _regions.Value;

    /// <summary>The sketch entity each edge of <paramref name="profile"/> comes from, or null.</summary>
    public string?[] EntityOfEdges(Shape profile) =>
        [.. profile.EdgeSources(ProfileEdges).Select(i => i >= 0 ? ProfileEntityIds[i] : null)];
}
