namespace CheeseCAD.Kernel;

/// <summary>
/// A triangle mesh produced by tessellating a <see cref="Shape"/>. Vertices are not
/// shared between faces, so normals stay sharp along edges.
/// </summary>
/// <param name="Positions">xyz per vertex.</param>
/// <param name="Normals">xyz per vertex.</param>
/// <param name="Indices">Three vertex indices per triangle, counter-clockwise seen from outside.</param>
/// <param name="TriangleFaces">For each triangle, the index of the B-rep face it came from.</param>
public sealed record Mesh(float[] Positions, float[] Normals, uint[] Indices, int[] TriangleFaces)
{
    public int VertexCount => Positions.Length / 3;
    public int TriangleCount => Indices.Length / 3;
}

/// <summary>Edges of a shape as polylines.</summary>
/// <param name="Points">xyz per point.</param>
/// <param name="Starts">Edge i uses points <c>Starts[i]</c> to <c>Starts[i + 1] - 1</c>.</param>
public sealed record EdgePolylines(float[] Points, int[] Starts)
{
    public int EdgeCount => Starts.Length - 1;
}
