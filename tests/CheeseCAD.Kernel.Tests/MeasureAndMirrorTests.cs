namespace CheeseCAD.Kernel.Tests;

public sealed class MeasureAndMirrorTests
{
    [Fact]
    public void Distance_between_boxes_and_closest_points()
    {
        using var a = Shape.Box(Vec3.Zero, 10, 10, 10);
        using var b = Shape.Box(new Vec3(15, 0, 0), 10, 10, 10);

        var (distance, onA, onB) = a.DistanceTo(b);

        Assert.Equal(5, distance, 9);
        Assert.Equal(10, onA.X, 9);
        Assert.Equal(15, onB.X, 9);
    }

    [Fact]
    public void Sub_shapes_follow_the_info_order()
    {
        using var box = Shape.Box(Vec3.Zero, 10, 20, 30);
        var faces = box.Faces();
        for (var i = 0; i < faces.Count; i++)
        {
            using var face = box.SubShape(TopologyKind.Face, i);
            Assert.Equal(faces[i].Area, face.Area, 6);
        }
        var edges = box.Edges();
        using var edge = box.SubShape(TopologyKind.Edge, 3);
        using var point = Shape.Box(edges[3].Middle, 1e-3, 1e-3, 1e-3);
        Assert.True(edge.DistanceTo(point).Distance < 1e-6);
    }

    [Fact]
    public void Mirror_keeps_volume_and_moves_across_the_plane()
    {
        using var box = Shape.Box(new Vec3(5, 0, 0), 10, 10, 10);
        using var mirrored = box.Mirrored(Vec3.Zero, Vec3.UnitX);

        Assert.Equal(box.Volume, mirrored.Volume, 6);
        Assert.Equal(-15, mirrored.Bounds.Min.X, 6);
        Assert.Equal(-5, mirrored.Bounds.Max.X, 6);
        Assert.True(mirrored.IsValid);
    }

    [Fact]
    public void Cone_frustum_volume()
    {
        using var cone = Shape.Cone(Vec3.Zero, Vec3.UnitZ, 3, 1, 6);
        Assert.Equal(Math.PI * 6 / 3 * (9 + 3 + 1), cone.Volume, 6);
    }
}
