using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using CheeseCAD.Kernel;
using CheeseCAD.Model;

namespace CheeseCAD.App;

/// <summary>
/// Main window. Until the full UI exists (M3), it shows a document given on the
/// command line and reloads it whenever the file changes, which gives a live
/// "edit script, see result" loop.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly TextBlock _status = new() { Margin = new(8, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _timeline = new() { Margin = new(8), FontFamily = "monospace", FontSize = 12 };
    private readonly Viewport _viewport = new();
    private readonly string? _path;
    private FileSystemWatcher? _watcher;
    private string _glInfo = "";
    private bool _firstLoad = true;

    public MainWindow(string? path)
    {
        _path = path is null ? null : Path.GetFullPath(path);
        Title = _path is null ? "CheeseCAD" : $"{Path.GetFileName(_path)} — CheeseCAD";
        Width = 1280;
        Height = 800;

        _viewport.GlReady += gl =>
        {
            _glInfo = gl;
            Dispatcher.UIThread.Post(UpdateStatus);
        };

        var root = new DockPanel();
        var statusBar = new Border { Child = _status };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(statusBar);
        var side = new ScrollViewer { Content = _timeline, Width = 280 };
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(_viewport);
        Content = root;

        if (_path is null)
        {
            ShowDemo();
        }
        else
        {
            Load();
            Watch();
        }
    }

    private string _modelInfo = "";

    private void UpdateStatus() => _status.Text = string.Join(" · ", new[] { _modelInfo, _glInfo }.Where(s => s.Length > 0));

    private void Load()
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var document = Document.Load(_path!);
            var result = document.Regenerate();
            var bodies = result.State.Bodies;
            var mesh = Merge(bodies.Select(b => b.Shape.Tessellate(0.02)).ToList());
            _viewport.ShowMesh(mesh, keepCamera: !_firstLoad);
            _firstLoad = false;

            _timeline.Text = "Parameters\n" +
                string.Concat(document.Parameters.Select(p => $"  {p.Name} = {p.Expression}\n")) +
                "\nTimeline\n" +
                string.Concat(result.Features.Select(f => $"  {(f.State switch { Model.Regeneration.FeatureState.Ok => " ", Model.Regeneration.FeatureState.Warning => "~", _ => "!" })} {f.Name}{(f.Message is null ? "" : $"\n      {f.Message}")}\n")) +
                "\nBodies\n" +
                string.Concat(bodies.Select(b => $"  {b.Name}: {b.Shape.Volume:F0} mm³\n"));
            var errors = result.Errors.Count();
            _modelInfo = $"{bodies.Count} bodies, {mesh.TriangleCount:N0} triangles, rebuilt in {watch.ElapsedMilliseconds} ms" +
                (errors > 0 ? $" · {errors} failing feature(s)" : "");
        }
        catch (Exception e) when (e is IOException or FormatException or ModelException or KernelException or System.Text.Json.JsonException or Model.Expressions.ExpressionException)
        {
            _modelInfo = $"Could not load {Path.GetFileName(_path)}: {e.Message}";
        }
        UpdateStatus();
    }

    private void Watch()
    {
        var directory = Path.GetDirectoryName(_path)!;
        _watcher = new FileSystemWatcher(directory, Path.GetFileName(_path!))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        // Saves usually arrive as rename-over-temp; debounce bursts.
        IDisposable? debounce = null;
        void Changed(object? sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
        {
            debounce?.Dispose();
            debounce = DispatcherTimer.RunOnce(Load, TimeSpan.FromMilliseconds(150));
        });
        _watcher.Changed += Changed;
        _watcher.Created += Changed;
        _watcher.Renamed += (s, e) => Changed(s, e);
    }

    private void ShowDemo()
    {
        using var plate = Shape.Box(Vec3.Zero, 60, 40, 8);
        using var pocket = Shape.Box(new Vec3(15, 10, 3), 30, 20, 10);
        using var part = plate.Cut(pocket);
        using var rounded = part.FilletAllEdges(0.8);
        _viewport.ShowMesh(rounded.Tessellate(0.02));
        _modelInfo = "Demo part · open a design with: CheeseCAD.App path/to/design.cheese";
        UpdateStatus();
    }

    private static Mesh Merge(IReadOnlyList<Mesh> meshes)
    {
        if (meshes.Count == 1)
        {
            return meshes[0];
        }
        var positions = meshes.SelectMany(m => m.Positions).ToArray();
        var normals = meshes.SelectMany(m => m.Normals).ToArray();
        var indices = new List<uint>();
        var faces = new List<int>();
        uint offset = 0;
        foreach (var m in meshes)
        {
            indices.AddRange(m.Indices.Select(i => i + offset));
            faces.AddRange(m.TriangleFaces);
            offset += (uint)m.VertexCount;
        }
        return new Mesh(positions, normals, [.. indices], [.. faces]);
    }

    protected override void OnClosed(EventArgs e)
    {
        _watcher?.Dispose();
        base.OnClosed(e);
    }
}
