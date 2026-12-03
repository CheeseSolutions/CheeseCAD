using Avalonia.Controls;
using Avalonia.Layout;
using CheeseCAD.Kernel;

namespace CheeseCAD.App;

/// <summary>M0 spike window: a viewport showing a demo part built with the kernel.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "CheeseCAD";
        Width = 1280;
        Height = 800;

        var status = new TextBlock { Margin = new(8, 4), VerticalAlignment = VerticalAlignment.Center };
        var viewport = new Viewport();

        var started = DateTime.UtcNow;
        var mesh = BuildDemoPart(out var stats);
        status.Text = $"{stats} · tessellated {mesh.TriangleCount:N0} triangles in {(DateTime.UtcNow - started).TotalMilliseconds:N0} ms";
        viewport.ShowMesh(mesh);
        var meshInfo = status.Text;
        viewport.GlReady += gl => status.Text = $"{meshInfo} · {gl}";

        var root = new DockPanel();
        var statusBar = new Border { Child = status };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(statusBar);
        root.Children.Add(viewport);
        Content = root;
    }

    /// <summary>A small PCB-standoff-like plate: box, four holes, a pocket, rounded edges.</summary>
    private static Mesh BuildDemoPart(out string stats)
    {
        using var plate = Shape.Box(Vec3.Zero, 60, 40, 8);
        var part = plate.Cut(Shape.Cylinder(new Vec3(6, 6, -1), Vec3.UnitZ, 1.6, 10));
        foreach (var (x, y) in new[] { (54.0, 6.0), (6.0, 34.0), (54.0, 34.0) })
        {
            using var hole = Shape.Cylinder(new Vec3(x, y, -1), Vec3.UnitZ, 1.6, 10);
            var next = part.Cut(hole);
            part.Dispose();
            part = next;
        }
        using (part)
        using (var pocket = Shape.Box(new Vec3(15, 10, 3), 30, 20, 10))
        using (var pocketed = part.Cut(pocket))
        using (var rounded = pocketed.FilletAllEdges(0.8))
        {
            stats = $"faces {rounded.Count(TopologyKind.Face)}, volume {rounded.Volume:N1} mm³";
            return rounded.Tessellate(linearDeflection: 0.02);
        }
    }
}
