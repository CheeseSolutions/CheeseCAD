using CheeseCAD.Kernel;

namespace CheeseCAD.Kernel.Tests;

public sealed class ShapeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheesecad-kernel-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Box_has_expected_volume_and_topology()
    {
        using var box = Shape.Box(Vec3.Zero, 10, 20, 30);

        Assert.Equal(6000, box.Volume, 1e-6);
        Assert.Equal(2 * (10 * 20 + 20 * 30 + 10 * 30), box.Area, 1e-6);
        Assert.Equal(1, box.Count(TopologyKind.Solid));
        Assert.Equal(6, box.Count(TopologyKind.Face));
        Assert.Equal(12, box.Count(TopologyKind.Edge));
        Assert.Equal(8, box.Count(TopologyKind.Vertex));
        Assert.True(box.IsValid);
        Assert.Equal(new Vec3(10, 20, 30), box.Bounds.Size);
    }

    [Fact]
    public void Box_minus_cylinder_removes_the_hole_volume()
    {
        using var box = Shape.Box(Vec3.Zero, 40, 40, 10);
        using var hole = Shape.Cylinder(new Vec3(20, 20, -1), Vec3.UnitZ, 5, 12);
        using var part = box.Cut(hole);

        Assert.Equal(40 * 40 * 10 - Math.PI * 5 * 5 * 10, part.Volume, 1e-6);
        Assert.Equal(7, part.Count(TopologyKind.Face));
        Assert.True(part.IsValid);
    }

    [Fact]
    public void Fillet_all_edges_reduces_volume_and_stays_valid()
    {
        using var box = Shape.Box(Vec3.Zero, 40, 40, 10);
        using var hole = Shape.Cylinder(new Vec3(20, 20, -1), Vec3.UnitZ, 5, 12);
        using var part = box.Cut(hole);
        using var rounded = part.FilletAllEdges(1.5);

        Assert.True(rounded.IsValid);
        Assert.True(rounded.Volume < part.Volume);
        Assert.True(rounded.Volume > part.Volume * 0.9);
        Assert.True(rounded.Count(TopologyKind.Face) > part.Count(TopologyKind.Face));
    }

    [Fact]
    public void Invalid_arguments_throw_kernel_exception()
    {
        var error = Assert.Throws<KernelException>(() => Shape.Box(Vec3.Zero, -1, 1, 1));
        Assert.Contains("dx > 0", error.Message);
    }

    [Fact]
    public void Step_round_trip_preserves_geometry()
    {
        using var box = Shape.Box(Vec3.Zero, 40, 40, 10);
        using var hole = Shape.Cylinder(new Vec3(20, 20, -1), Vec3.UnitZ, 5, 12);
        using var part = box.Cut(hole).FilletAllEdges(1);
        var path = Path.Combine(_dir, "part.step");

        part.WriteStep(path);
        using var loaded = Shape.ReadStep(path);

        Assert.Equal(part.Count(TopologyKind.Face), loaded.Count(TopologyKind.Face));
        Assert.Equal(part.Volume, loaded.Volume, 1e-3);
    }

    [Fact]
    public void Brep_round_trip_preserves_geometry()
    {
        using var part = Shape.Box(Vec3.Zero, 5, 6, 7);
        var path = Path.Combine(_dir, "part.brep");

        part.WriteBrep(path);
        using var loaded = Shape.ReadBrep(path);

        Assert.Equal(part.Volume, loaded.Volume, 1e-9);
    }

    [Fact]
    public void Binary_stl_has_consistent_triangle_count()
    {
        using var part = Shape.Box(Vec3.Zero, 10, 10, 10).Cut(Shape.Cylinder(new Vec3(5, 5, -1), Vec3.UnitZ, 2, 12));
        var path = Path.Combine(_dir, "part.stl");

        part.WriteStl(path);

        // Binary STL: 80-byte header, uint32 triangle count, 50 bytes per triangle.
        var bytes = File.ReadAllBytes(path);
        var triangles = BitConverter.ToUInt32(bytes, 80);
        Assert.True(triangles > 12);
        Assert.Equal(84 + 50 * triangles, (uint)bytes.Length);
    }

    [Fact]
    public void Tessellation_is_closed_and_matches_volume()
    {
        using var part = Shape.Box(Vec3.Zero, 40, 40, 10).Cut(Shape.Cylinder(new Vec3(20, 20, -1), Vec3.UnitZ, 5, 12));

        var mesh = part.Tessellate(linearDeflection: 0.01);

        Assert.Equal(mesh.TriangleCount, mesh.TriangleFaces.Length);
        Assert.All(mesh.TriangleFaces, f => Assert.InRange(f, 0, part.Count(TopologyKind.Face) - 1));
        // Divergence theorem: volume enclosed by a closed, outward-oriented mesh.
        Assert.Equal(part.Volume, MeshVolume(mesh), part.Volume * 1e-3);
    }

    private static double MeshVolume(Mesh mesh)
    {
        double volume = 0;
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var a = Vertex(mesh, mesh.Indices[3 * t]);
            var b = Vertex(mesh, mesh.Indices[3 * t + 1]);
            var c = Vertex(mesh, mesh.Indices[3 * t + 2]);
            volume += (a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X)) / 6.0;
        }
        return volume;
    }

    private static Vec3 Vertex(Mesh mesh, uint i) =>
        new(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]);

    [Fact]
    public void Display_edges_and_vertices_follow_topology_order()
    {
        using var box = Shape.Box(Vec3.Zero, 10, 20, 30);
        using var cylinder = Shape.Cylinder(Vec3.Zero, Vec3.UnitZ, 5, 10);

        var lines = box.EdgePolylines();
        var round = cylinder.EdgePolylines();

        Assert.Equal(12, lines.EdgeCount);
        Assert.All(Enumerable.Range(0, 12), i => Assert.Equal(2, lines.Starts[i + 1] - lines.Starts[i]));
        Assert.Equal(8, box.Vertices().Length);
        Assert.Contains(new Vec3(10, 20, 30), box.Vertices());
        // Circles are sampled finely; the seam is a straight 2-point line.
        Assert.True(round.Starts.Zip(round.Starts.Skip(1), (a, b) => b - a).Max() > 10);
    }
}
