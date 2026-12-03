using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.References;

/// <summary>
/// Turns a picked face or edge into a reference that selects exactly it, by topological
/// names (which survive upstream edits) rather than by index. Returns null when no
/// unambiguous reference can be built.
/// </summary>
public static class PickQueries
{
    private static readonly Vec3[] Directions =
        [Vec3.UnitX, -Vec3.UnitX, Vec3.UnitY, -Vec3.UnitY, Vec3.UnitZ, -Vec3.UnitZ];

    public static FaceQuery? Face(ModelState state, string bodyId, int index)
    {
        var body = state.GetBody(bodyId);
        if (index < 0 || index >= body.Faces.Count)
        {
            return null;
        }
        bool Exactly(FaceQuery query) =>
            query.Resolve(state).ToList() is [var only] && only.Body.Id == bodyId && only.Index == index;

        var names = body.FaceNames[index].OrderByDescending(n => n.Length).ThenBy(n => n, StringComparer.Ordinal).ToList();
        foreach (var name in names)
        {
            if (Exactly(new NamedFaces(name)))
            {
                return new NamedFaces(name);
            }
        }
        // Several faces share the name (e.g. pattern copies): narrow down by position.
        var face = body.Faces[index];
        Vec3[] directions = face.Type == SurfaceType.Plane ? [face.Normal, .. Directions] : Directions;
        foreach (var name in names)
        {
            foreach (var direction in directions)
            {
                var query = new FilteredFaces(new NamedFaces(name), new ExtremeFaceFilter(direction));
                if (Exactly(query))
                {
                    return query;
                }
            }
        }
        return null;
    }

    public static EdgeQuery? Edge(ModelState state, string bodyId, int index)
    {
        var body = state.GetBody(bodyId);
        if (index < 0 || index >= body.Edges.Count)
        {
            return null;
        }
        bool Exactly(EdgeQuery query) =>
            query.Resolve(state).ToList() is [var only] && only.Body.Id == bodyId && only.Index == index;

        var edge = body.Edges[index];
        var a = Face(state, bodyId, edge.Face1);
        var b = edge.Face2 >= 0 ? Face(state, bodyId, edge.Face2) : null;
        EdgeQuery? source = a is not null && b is not null ? new EdgesBetween(a, b)
            : a is not null ? new FaceEdges(a)
            : b is not null ? new FaceEdges(b)
            : null;
        if (source is null)
        {
            return null;
        }
        if (Exactly(source))
        {
            return source;
        }
        foreach (var direction in Directions)
        {
            var query = new FilteredEdges(source, new ExtremeEdgeFilter(direction));
            if (Exactly(query))
            {
                return query;
            }
        }
        return null;
    }

    /// <summary>Several picks as one query (a single pick stays as it is).</summary>
    public static FaceQuery? Faces(IReadOnlyList<FaceQuery> items) => items.Count switch
    {
        0 => null,
        1 => items[0],
        _ => new FaceUnion(items),
    };

    public static EdgeQuery? Edges(IReadOnlyList<EdgeQuery> items) => items.Count switch
    {
        0 => null,
        1 => items[0],
        _ => new EdgeUnion(items),
    };
}
