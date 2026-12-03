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
/// marks the document dirty) and apply at once; rebuilding — regeneration and
/// tessellation — runs on a worker thread from a snapshot, and edits made meanwhile
/// trigger another build when it finishes. All members are used from the UI thread.
/// </summary>
public sealed class DesignSession
{
    private static readonly ConditionalWeakTable<Shape, BodyGeometry> GeometryCache = new();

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
        Document.Transact(name, () => change(Document));
        SetDirty(true);
        _ = RebuildAsync();
    }

    /// <summary>
    /// Changes the document without an undo step and rebuilds: live preview while a
    /// dialog is open. The dialog ends with <see cref="CommitSince"/> or <see cref="Revert"/>.
    /// </summary>
    public void Preview(Action<Document> change)
    {
        change(Document);
        SetDirty(true);
        _ = RebuildAsync();
    }

    /// <summary>Records everything changed since <paramref name="snapshot"/> as one undo step.</summary>
    public void CommitSince(string name, string snapshot)
    {
        Document.CommitSince(name, snapshot);
        SetDirty(true);
        _ = RebuildAsync();
    }

    /// <summary>Drops the changes since <paramref name="snapshot"/>.</summary>
    public void Revert(string snapshot, bool wasDirty)
    {
        Document.Revert(snapshot);
        SetDirty(wasDirty);
        _ = RebuildAsync();
    }

    /// <summary>Marks the document as having unsaved changes (e.g. recovered work).</summary>
    public void MarkDirty() => SetDirty(true);

    public void Undo()
    {
        if (Document.CanUndo)
        {
            Document.Undo();
            SetDirty(true);
            _ = RebuildAsync();
        }
    }

    public void Redo()
    {
        if (Document.CanRedo)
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
                var watch = Stopwatch.StartNew();
                try
                {
                    var regenerate = Document.SnapshotForRegenerate();
                    var (result, bodies) = await Task.Run(() => Build(regenerate));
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
            }
            while (_rebuildAgain);
        }
        finally
        {
            _busy = false;
        }
    }

    private static (RegenResult, IReadOnlyList<SessionBody>) Build(Func<RegenResult> regenerate)
    {
        var result = regenerate();
        var bodies = result.State.Bodies
            .AsParallel().AsOrdered()
            .Select(b => new SessionBody(b, GeometryFor(b.Shape)))
            .ToList();
        return (result, bodies);
    }

    /// <summary>Display geometry, cached per shape so unchanged bodies aren't re-tessellated.</summary>
    internal static BodyGeometry GeometryFor(Shape shape) =>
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
