using System.Numerics;
using CheeseCAD.Kernel;

namespace CheeseCAD.Rendering;

/// <summary>
/// Display data for one body, built on a worker thread and uploaded to the GPU later:
/// triangles tagged with their B-rep face, edges as segments tagged with their edge,
/// vertices, and candidate silhouette segments of curved faces.
/// </summary>
public sealed class BodyGeometry
{
    private BodyGeometry() { }

    /// <summary>Triangle vertices: xyz, normal xyz.</summary>
    public required float[] Positions { get; init; }
    public required float[] Normals { get; init; }
    /// <summary>B-rep face index per vertex (vertices are not shared between faces).</summary>
    public required uint[] VertexFaces { get; init; }
    public required uint[] Indices { get; init; }
    /// <summary>First index and index count of each face's triangles in <see cref="Indices"/>.</summary>
    public required (int First, int Count)[] FaceRanges { get; init; }

    /// <summary>Edge segments: p0 xyz, p1 xyz per segment.</summary>
    public required float[] Segments { get; init; }
    public required uint[] SegmentEdges { get; init; }
    /// <summary>First segment and segment count of each edge.</summary>
    public required (int First, int Count)[] EdgeRanges { get; init; }

    /// <summary>Vertex positions, xyz each.</summary>
    public required float[] Vertices { get; init; }

    /// <summary>Silhouette candidates: p0, p1, normal of one side, normal of the other (12 floats each).</summary>
    public required float[] SilhouetteCandidates { get; init; }

    public required Box3 Bounds { get; init; }

    public int TriangleCount => Indices.Length / 3;

    public static BodyGeometry Build(Shape shape, double linearDeflection, double angularDeflection = 0.3)
    {
        var mesh = shape.Tessellate(linearDeflection, angularDeflection);
        var polylines = shape.EdgePolylines(linearDeflection, angularDeflection);
        var vertices = shape.Vertices();
        var faceCount = shape.Count(TopologyKind.Face);

        // Triangles come out grouped by face; record each face's range and tag vertices.
        var vertexFaces = new uint[mesh.VertexCount];
        var ranges = new (int First, int Count)[faceCount];
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var face = mesh.TriangleFaces[t];
            if (ranges[face].Count == 0)
            {
                ranges[face].First = 3 * t;
            }
            ranges[face].Count += 3;
            for (var k = 0; k < 3; k++)
            {
                vertexFaces[mesh.Indices[3 * t + k]] = (uint)face;
            }
        }

        var segments = new List<float>();
        var segmentEdges = new List<uint>();
        var edgeRanges = new (int First, int Count)[polylines.EdgeCount];
        for (var e = 0; e < polylines.EdgeCount; e++)
        {
            edgeRanges[e].First = segmentEdges.Count;
            for (var p = polylines.Starts[e]; p + 1 < polylines.Starts[e + 1]; p++)
            {
                for (var k = 0; k < 6; k++)
                {
                    segments.Add(polylines.Points[3 * p + k]);
                }
                segmentEdges.Add((uint)e);
            }
            edgeRanges[e].Count = segmentEdges.Count - edgeRanges[e].First;
        }

        return new BodyGeometry
        {
            Positions = mesh.Positions,
            Normals = mesh.Normals,
            VertexFaces = vertexFaces,
            Indices = mesh.Indices,
            FaceRanges = ranges,
            Segments = [.. segments],
            SegmentEdges = [.. segmentEdges],
            EdgeRanges = edgeRanges,
            Vertices = [.. vertices.SelectMany(v => new[] { (float)v.X, (float)v.Y, (float)v.Z })],
            SilhouetteCandidates = SilhouetteCandidatesOf(mesh),
            Bounds = shape.Bounds,
        };
    }

    /// <summary>
    /// A flat rectangle (one face, visible from both sides, outlined by one edge):
    /// corner <paramref name="origin"/>, sides <paramref name="u"/> and <paramref name="v"/>.
    /// Used for pickable helpers such as the origin planes.
    /// </summary>
    public static BodyGeometry Quad(Vector3 origin, Vector3 u, Vector3 v)
    {
        var corners = new[] { origin, origin + u, origin + u + v, origin + v };
        var n = Vector3.Normalize(Vector3.Cross(u, v));
        var positions = new List<float>();
        var normals = new List<float>();
        foreach (var (normal, order) in new[] { (n, new[] { 0, 1, 2, 3 }), (-n, new[] { 0, 3, 2, 1 }) })
        {
            foreach (var i in order)
            {
                positions.AddRange([corners[i].X, corners[i].Y, corners[i].Z]);
                normals.AddRange([normal.X, normal.Y, normal.Z]);
            }
        }
        var segments = new List<float>();
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % 4]);
            segments.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z]);
        }
        return new BodyGeometry
        {
            Positions = [.. positions],
            Normals = [.. normals],
            VertexFaces = new uint[8],
            Indices = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7],
            FaceRanges = [(0, 12)],
            Segments = [.. segments],
            SegmentEdges = [0, 0, 0, 0],
            EdgeRanges = [(0, 4)],
            Vertices = [],
            SilhouetteCandidates = [],
            Bounds = BoundsOf(corners),
        };
    }

    /// <summary>A single straight edge from <paramref name="a"/> to <paramref name="b"/> (e.g. an origin axis), pickable as edge 0.</summary>
    public static BodyGeometry Line(Vector3 a, Vector3 b) => new()
    {
        Positions = [],
        Normals = [],
        VertexFaces = [],
        Indices = [],
        FaceRanges = [],
        Segments = [a.X, a.Y, a.Z, b.X, b.Y, b.Z],
        SegmentEdges = [0],
        EdgeRanges = [(0, 1)],
        Vertices = [],
        SilhouetteCandidates = [],
        Bounds = BoundsOf([a, b]),
    };

    private static Box3 BoundsOf(IEnumerable<Vector3> points)
    {
        var list = points.ToList();
        return new Box3(
            new Vec3(list.Min(p => p.X), list.Min(p => p.Y), list.Min(p => p.Z)),
            new Vec3(list.Max(p => p.X), list.Max(p => p.Y), list.Max(p => p.Z)));
    }

    /// <summary>
    /// Interior mesh edges whose two triangles aren't coplanar. A candidate is on the
    /// silhouette when the camera sees one of its triangles from the front and the
    /// other from the back.
    /// </summary>
    private static float[] SilhouetteCandidatesOf(Mesh mesh)
    {
        Vector3 P(uint i) => new(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]);
        var normals = new Vector3[mesh.TriangleCount];
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var (a, b, c) = (P(mesh.Indices[3 * t]), P(mesh.Indices[3 * t + 1]), P(mesh.Indices[3 * t + 2]));
            var n = Vector3.Cross(b - a, c - a);
            normals[t] = n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.Zero;
        }

        var open = new Dictionary<(uint, uint), int>();
        var result = new List<float>();
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            for (var k = 0; k < 3; k++)
            {
                var (i, j) = (mesh.Indices[3 * t + k], mesh.Indices[3 * t + (k + 1) % 3]);
                var key = i < j ? (i, j) : (j, i);
                if (!open.Remove(key, out var other))
                {
                    open[key] = t;
                    continue;
                }
                var (n1, n2) = (normals[t], normals[other]);
                if (Vector3.Dot(n1, n2) > 0.99999f)
                {
                    continue;
                }
                var (p0, p1) = (P(key.Item1), P(key.Item2));
                result.AddRange([p0.X, p0.Y, p0.Z, p1.X, p1.Y, p1.Z, n1.X, n1.Y, n1.Z, n2.X, n2.Y, n2.Z]);
            }
        }
        return [.. result];
    }

    /// <summary>Silhouette segments (p0, p1 per segment) as seen from <paramref name="eye"/>.</summary>
    public int Silhouette(Vector3 eye, bool orthographicDirection, List<float> output)
    {
        var c = SilhouetteCandidates;
        var count = 0;
        for (var i = 0; i < c.Length; i += 12)
        {
            var mid = new Vector3((c[i] + c[i + 3]) / 2, (c[i + 1] + c[i + 4]) / 2, (c[i + 2] + c[i + 5]) / 2);
            var view = orthographicDirection ? eye : eye - mid;
            var s1 = c[i + 6] * view.X + c[i + 7] * view.Y + c[i + 8] * view.Z;
            var s2 = c[i + 9] * view.X + c[i + 10] * view.Y + c[i + 11] * view.Z;
            if ((s1 > 0) != (s2 > 0))
            {
                for (var k = 0; k < 6; k++)
                {
                    output.Add(c[i + k]);
                }
                count++;
            }
        }
        return count;
    }
}
