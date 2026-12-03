using CheeseCAD.Kernel;

namespace CheeseCAD.Kernel.Tests;

public sealed class OperationTests
{
    private static Shape[] Rectangle(double x0, double y0, double x1, double y1) =>
    [
        Shape.Segment(new(x0, y0, 0), new(x1, y0, 0)),
        Shape.Segment(new(x1, y0, 0), new(x1, y1, 0)),
        Shape.Segment(new(x1, y1, 0), new(x0, y1, 0)),
        Shape.Segment(new(x0, y1, 0), new(x0, y0, 0)),
    ];

    [Fact]
    public void Rectangle_with_circle_gives_ring_and_disc_regions()
    {
        Shape[] edges = [.. Rectangle(0, 0, 40, 30), Shape.Circle(new(20, 15, 0), Vec3.UnitZ, 5)];

        var regions = Shape.PlanarRegions(edges, Plane3.XY);

        var areas = regions.Select(r => r.Area).Order().ToArray();
        Assert.Equal(2, areas.Length);
        Assert.Equal(Math.PI * 25, areas[0], 1e-6);
        Assert.Equal(40 * 30 - Math.PI * 25, areas[1], 1e-6);
    }

    [Fact]
    public void Overlapping_rectangles_give_three_regions_and_fuse_back_to_union()
    {
        Shape[] edges = [.. Rectangle(0, 0, 20, 20), .. Rectangle(10, 10, 30, 30)];

        var regions = Shape.PlanarRegions(edges, Plane3.XY);
        using var union = Shape.FuseFaces(regions);

        Assert.Equal(3, regions.Count);
        Assert.Equal(700, union.Area, 1e-6);
        Assert.Equal(1, union.Count(TopologyKind.Face));
    }

    [Fact]
    public void Open_edges_produce_no_regions()
    {
        var regions = Shape.PlanarRegions([Shape.Segment(Vec3.Zero, new(10, 0, 0))], Plane3.XY);

        Assert.Empty(regions);
    }

    [Fact]
    public void Arc_and_lines_make_a_d_shaped_region()
    {
        Shape[] edges =
        [
            Shape.Segment(new(-10, 0, 0), new(10, 0, 0)),
            Shape.Arc(Vec3.Zero, Vec3.UnitZ, new(10, 0, 0), new(-10, 0, 0)),
        ];

        var region = Assert.Single(Shape.PlanarRegions(edges, Plane3.XY));

        Assert.Equal(Math.PI * 100 / 2, region.Area, 1e-6);
    }

    [Fact]
    public void Prism_history_names_side_faces_by_profile_edge_and_caps()
    {
        var edges = Rectangle(0, 0, 40, 30);
        var profile = Assert.Single(Shape.PlanarRegions(edges, Plane3.XY));
        var sources = profile.EdgeSources(edges);

        var (solid, history) = profile.Prism(new Vec3(0, 0, 10));

        Assert.Equal(12000, solid.Volume, 1e-6);
        Assert.Equal([0, 1, 2, 3], sources.Order());
        var faces = solid.Faces();
        Assert.Single(history.StartCaps);
        Assert.Single(history.EndCaps);
        Assert.Equal(0, faces[history.StartCaps[0]].Center.Z, 1e-9);
        Assert.Equal(10, faces[history.EndCaps[0]].Center.Z, 1e-9);
        Assert.Equal(1, faces[history.EndCaps[0]].Normal.Z, 1e-9);
        // Profile edge with source 0 is the bottom segment y = 0: its side face has normal -Y.
        var bottomEdge = Array.IndexOf(sources, 0);
        var side = Assert.Single(history.GeneratedFromEdge(0, bottomEdge));
        Assert.Equal(-1, faces[side].Normal.Y, 1e-9);
    }

    [Fact]
    public void Cut_history_tracks_object_and_tool_faces()
    {
        using var box = Shape.Box(Vec3.Zero, 40, 40, 10);
        using var tool = Shape.Cylinder(new Vec3(20, 20, -1), Vec3.UnitZ, 5, 12);

        var (part, history) = box.Boolean(BooleanOp.Cut, tool);

        Assert.Equal(2, history.ArgumentCount);
        Assert.Equal(6, history.FaceCount(0));
        // Every box face survives (top and bottom get holes).
        Assert.All(Enumerable.Range(0, 6), f => Assert.Single(history.FaceImages(0, f)));
        // Only the cylinder's lateral face ends up in the result, as the hole wall.
        var toolFaces = Enumerable.Range(0, history.FaceCount(1)).SelectMany(f => history.FaceImages(1, f)).ToList();
        var wall = Assert.Single(toolFaces);
        Assert.Equal(SurfaceType.Cylinder, part.Faces()[wall].Type);
    }

    [Fact]
    public void Fuse_merges_coplanar_faces()
    {
        using var a = Shape.Box(Vec3.Zero, 10, 10, 10);
        using var b = Shape.Box(new Vec3(10, 0, 0), 10, 10, 10);

        var (fused, history) = a.Boolean(BooleanOp.Fuse, b);

        Assert.Equal(6, fused.Count(TopologyKind.Face));
        // The top faces of both boxes became the same merged face.
        var faces = fused.Faces();
        var top = faces.Single(f => f.Normal.Z > 0.9).Index;
        Assert.Contains(Enumerable.Range(0, 6), f => history.FaceImages(0, f).Contains(top));
        Assert.Contains(Enumerable.Range(0, 6), f => history.FaceImages(1, f).Contains(top));
    }

    [Fact]
    public void Fillet_selected_edges_reports_generated_faces()
    {
        using var box = Shape.Box(Vec3.Zero, 20, 20, 10);
        var vertical = box.Edges().Where(e => Vec3.AreParallel(e.Direction, Vec3.UnitZ)).Select(e => e.Index).ToList();

        var (rounded, history) = box.Fillet(vertical, 2);

        Assert.Equal(4, vertical.Count);
        Assert.Equal(10, rounded.Count(TopologyKind.Face));
        Assert.Equal(4, rounded.Faces().Count(f => f.Type == SurfaceType.Cylinder));
        Assert.All(vertical, e => Assert.Single(history.GeneratedFromEdge(0, e)));
    }

    [Fact]
    public void Shell_opens_top_face()
    {
        using var box = Shape.Box(Vec3.Zero, 20, 20, 10);
        var top = box.Faces().Single(f => f.Normal.Z > 0.9).Index;

        var (shelled, _) = box.Shell([top], 2);

        Assert.True(shelled.IsValid);
        Assert.Equal(20 * 20 * 10 - 16 * 16 * 8, shelled.Volume, 1e-6);
    }

    [Fact]
    public void Chamfer_reduces_volume()
    {
        using var box = Shape.Box(Vec3.Zero, 20, 20, 10);
        var topEdges = box.Edges().Where(e => Math.Abs(e.Middle.Z - 10) < 1e-9).Select(e => e.Index).ToList();

        var (chamfered, _) = box.Chamfer(topEdges, 1);

        Assert.Equal(10, chamfered.Count(TopologyKind.Face));
        Assert.True(chamfered.Volume < 4000);
    }

    [Fact]
    public void Revolve_rectangle_makes_a_tube()
    {
        // Rectangle in the XZ plane, x 5..10, z 0..20.
        Shape[] edges =
        [
            Shape.Segment(new(5, 0, 0), new(10, 0, 0)),
            Shape.Segment(new(10, 0, 0), new(10, 0, 20)),
            Shape.Segment(new(10, 0, 20), new(5, 0, 20)),
            Shape.Segment(new(5, 0, 20), new(5, 0, 0)),
        ];
        var profile = Assert.Single(Shape.PlanarRegions(edges, Plane3.XZ));

        var (tube, _) = profile.Revolve(Vec3.Zero, Vec3.UnitZ, 2 * Math.PI);

        Assert.Equal(Math.PI * (100 - 25) * 20, tube.Volume, 1e-6);
    }

    [Fact]
    public void Edge_info_reports_adjacent_faces_and_geometry()
    {
        using var cylinder = Shape.Cylinder(Vec3.Zero, Vec3.UnitZ, 3, 5);

        var edges = cylinder.Edges();
        var circles = edges.Where(e => e.Type == CurveType.Circle).ToList();

        Assert.Equal(2, circles.Count);
        Assert.All(circles, c => Assert.Equal(3, c.Radius, 1e-9));
        Assert.All(circles, c => Assert.True(c.Face1 >= 0 && c.Face2 >= 0 && c.Face1 != c.Face2));
    }

    [Fact]
    public void Transform_moves_and_rotates()
    {
        using var box = Shape.Box(Vec3.Zero, 10, 20, 30);

        using var moved = box.Transformed(Transform3.Translation(new Vec3(5, 0, 0)));
        using var turned = box.Transformed(Transform3.Rotation(Vec3.Zero, Vec3.UnitZ, Math.PI / 2));

        Assert.Equal(5, moved.Bounds.Min.X, 1e-9);
        Assert.Equal(new Vec3(20, 10, 30), new Vec3(Math.Round(turned.Bounds.Size.X, 6), Math.Round(turned.Bounds.Size.Y, 6), Math.Round(turned.Bounds.Size.Z, 6)));
    }
}
