using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Rendering;

namespace CheeseCAD.App;

/// <summary>A body of the current build with its display geometry.</summary>
public sealed record SessionBody(Body Body, BodyGeometry Geometry);

/// <summary>
/// The open document and its latest build. Edits go through <see cref="Edit"/> (undoable,
/// marks the document dirty); rebuilding — regeneration and tessellation — runs on a
/// worker thread, and edits made meanwhile are queued until it finishes. All members
/// are used from the UI thread.
/// </summary>
public sealed class DesignSession
{
    private static readonly ConditionalWeakTable<Shape, BodyGeometry> GeometryCache = new();

    private readonly Queue<(string Name, Action<Document> Change)> _queued = new();
    private bool _busy;
    private bool _rebuildAgain;

    public DesignSession(Document document, string? path)
    {
        Document = document;
        Path = path;
    }

    public Document Document { get; private set; }
    public string? Path { get; private set; }
    public bool Dirty { get; private set; }

    public RegenResult? Result { get; private set; }
    public IReadOnlyList<SessionBody> Bodies { get; private set; } = [];
    public TimeSpan LastBuildTime { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>Raised on the UI thread after each build (or failed build).</summary>
    public event Action? Rebuilt;

    /// <summary>Raised when <see cref="Dirty"/> or <see cref="Path"/> change.</summary>
    public event Action? StateChanged;

    public static DesignSession Open(string path) => new(Document.Load(path), System.IO.Path.GetFullPath(path));

    /// <summary>Applies an undoable change and rebuilds.</summary>
    public void Edit(string name, Action<Document> change)
    {
        if (_busy)
        {
            _queued.Enqueue((name, change));
            return;
        }
        Apply(name, change);
        _ = RebuildAsync();
    }

    private void Apply(string name, Action<Document> change)
    {
        Document.Transact(name, () => change(Document));
        SetDirty(true);
    }

    public void Undo()
    {
        if (!_busy && Document.CanUndo)
        {
            Document.Undo();
            SetDirty(true);
            _ = RebuildAsync();
        }
    }

    public void Redo()
    {
        if (!_busy && Document.CanRedo)
        {
            Document.Redo();
            SetDirty(true);
            _ = RebuildAsync();
        }
    }

    public void Save(string? path = null)
    {
        path ??= Path ?? throw new InvalidOperationException("The document has no file yet.");
        Document.Save(path);
        Path = System.IO.Path.GetFullPath(path);
        SetDirty(false);
    }

    /// <summary>Replaces the document with the file's current content (e.g. after a script rewrote it).</summary>
    public void Reload()
    {
        if (Path is null)
        {
            return;
        }
        Document = Document.Load(Path);
        SetDirty(false);
        _ = RebuildAsync();
    }

    private void SetDirty(bool dirty)
    {
        Dirty = dirty;
        StateChanged?.Invoke();
    }

    public async Task RebuildAsync()
    {
        if (_busy)
        {
            _rebuildAgain = true;
            return;
        }
        _busy = true;
        try
        {
            do
            {
                _rebuildAgain = false;
                var document = Document;
                var watch = Stopwatch.StartNew();
                try
                {
                    var (result, bodies) = await Task.Run(() => Build(document));
                    Result = result;
                    Bodies = bodies;
                    LastError = null;
                }
                catch (Exception e) when (e is ModelException or KernelException or Model.Expressions.ExpressionException or IOException)
                {
                    LastError = e.Message;
                }
                LastBuildTime = watch.Elapsed;
                Rebuilt?.Invoke();

                while (_queued.TryDequeue(out var edit))
                {
                    Apply(edit.Name, edit.Change);
                    _rebuildAgain = true;
                }
            }
            while (_rebuildAgain);
        }
        finally
        {
            _busy = false;
        }
    }

    private static (RegenResult, IReadOnlyList<SessionBody>) Build(Document document)
    {
        var result = document.Regenerate();
        var bodies = result.State.Bodies
            .AsParallel().AsOrdered()
            .Select(b => new SessionBody(b, GeometryFor(b.Shape)))
            .ToList();
        return (result, bodies);
    }

    /// <summary>Display geometry, cached per shape so unchanged bodies aren't re-tessellated.</summary>
    private static BodyGeometry GeometryFor(Shape shape) =>
        GeometryCache.GetValue(shape, s =>
        {
            var size = s.Bounds.Size;
            var diagonal = Math.Sqrt(size.X * size.X + size.Y * size.Y + size.Z * size.Z);
            return BodyGeometry.Build(s, Math.Clamp(diagonal * 3e-4, 0.002, 0.5), 0.2);
        });

    /// <summary>The display name of a feature id (e.g. "Extrude1" for "f2").</summary>
    public string FeatureName(string featureId) => Document.Root.Find(featureId)?.Name ?? featureId;

    public static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}
