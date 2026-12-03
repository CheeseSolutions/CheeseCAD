using System.Text.Json.Serialization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.References;

/// <summary>
/// A stored, re-evaluated selection of edges, defined through the faces they bound
/// plus geometric filters. Degenerate edges are never selected.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FaceEdges), "faces")]
[JsonDerivedType(typeof(EdgesBetween), "between")]
[JsonDerivedType(typeof(BodyEdges), "body")]
[JsonDerivedType(typeof(AllEdges), "all")]
[JsonDerivedType(typeof(FilteredEdges), "filter")]
[JsonDerivedType(typeof(EdgeUnion), "union")]
[JsonDerivedType(typeof(EdgeDifference), "difference")]
public abstract record EdgeQuery
{
    public abstract IEnumerable<EdgeRef> Resolve(ModelState state);

    public EdgeQuery Where(EdgeFilter filter) => new FilteredEdges(this, filter);
    public EdgeQuery Union(EdgeQuery other) => new EdgeUnion([this, other]);
    public EdgeQuery Except(EdgeQuery other) => new EdgeDifference(this, other);

    protected static IEnumerable<EdgeRef> EdgesOf(Body body) =>
        body.Edges.Where(e => !e.Degenerated).Select(e => new EdgeRef(body, e.Index));
}

/// <summary>Every edge bounding any of the faces.</summary>
public sealed record FaceEdges(FaceQuery Faces) : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state)
    {
        var faces = Faces.Resolve(state).ToHashSet();
        return state.Bodies.SelectMany(EdgesOf)
            .Where(e => faces.Contains(new FaceRef(e.Body, e.Info.Face1)) || faces.Contains(new FaceRef(e.Body, e.Info.Face2)));
    }
}

/// <summary>Edges where a face of <see cref="A"/> meets a face of <see cref="B"/>.</summary>
public sealed record EdgesBetween(FaceQuery A, FaceQuery B) : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state)
    {
        var a = A.Resolve(state).ToHashSet();
        var b = B.Resolve(state).ToHashSet();
        return state.Bodies.SelectMany(EdgesOf).Where(e =>
        {
            var f1 = new FaceRef(e.Body, e.Info.Face1);
            var f2 = new FaceRef(e.Body, e.Info.Face2);
            return e.Info.Face1 != e.Info.Face2 && ((a.Contains(f1) && b.Contains(f2)) || (a.Contains(f2) && b.Contains(f1)));
        });
    }
}

public sealed record BodyEdges(string BodyId) : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state) => EdgesOf(state.GetBody(BodyId));
}

public sealed record AllEdges : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state) => state.Bodies.SelectMany(EdgesOf);
}

public sealed record FilteredEdges(EdgeQuery Source, EdgeFilter Filter) : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state) => Filter.Apply(Source.Resolve(state).ToList());
}

public sealed record EdgeUnion(IReadOnlyList<EdgeQuery> Items) : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state) => Items.SelectMany(q => q.Resolve(state)).Distinct();
}

public sealed record EdgeDifference(EdgeQuery Source, EdgeQuery Removed) : EdgeQuery
{
    public override IEnumerable<EdgeRef> Resolve(ModelState state)
    {
        var removed = Removed.Resolve(state).ToHashSet();
        return Source.Resolve(state).Where(e => !removed.Contains(e));
    }
}

// -------------------------------------------------------------------- filters

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DirectionFilter), "direction")]
[JsonDerivedType(typeof(CurveFilter), "curve")]
[JsonDerivedType(typeof(ExtremeEdgeFilter), "extreme")]
public abstract record EdgeFilter
{
    public abstract IEnumerable<EdgeRef> Apply(IReadOnlyList<EdgeRef> edges);
}

/// <summary>Straight edges parallel to <see cref="Direction"/>.</summary>
public sealed record DirectionFilter(Vec3 Direction) : EdgeFilter
{
    public override IEnumerable<EdgeRef> Apply(IReadOnlyList<EdgeRef> edges) =>
        edges.Where(e => e.Info.Type == CurveType.Line && Vec3.AreParallel(e.Info.Direction, Direction));
}

public sealed record CurveFilter(CurveType Type) : EdgeFilter
{
    public override IEnumerable<EdgeRef> Apply(IReadOnlyList<EdgeRef> edges) => edges.Where(e => e.Info.Type == Type);
}

/// <summary>The edges furthest along <see cref="Direction"/> (by midpoint).</summary>
public sealed record ExtremeEdgeFilter(Vec3 Direction) : EdgeFilter
{
    public override IEnumerable<EdgeRef> Apply(IReadOnlyList<EdgeRef> edges)
    {
        if (edges.Count == 0)
        {
            return [];
        }
        var d = Direction.Normalized();
        var max = edges.Max(e => Vec3.Dot(e.Info.Middle, d));
        return edges.Where(e => Vec3.Dot(e.Info.Middle, d) >= max - 1e-6);
    }
}
