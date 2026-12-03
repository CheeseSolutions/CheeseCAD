using CheeseCAD.Kernel.Interop;

namespace CheeseCAD.Kernel;

/// <summary>
/// How the faces and edges of an operation's arguments map onto faces of its result.
/// This is the raw material for topological naming.
/// </summary>
public sealed class ShapeHistory
{
    private readonly int[][][] _faces;
    private readonly int[][][] _edgeGenerated;

    private ShapeHistory(int[][][] faces, int[][][] edgeGenerated, int[] startCaps, int[] endCaps)
    {
        _faces = faces;
        _edgeGenerated = edgeGenerated;
        StartCaps = startCaps;
        EndCaps = endCaps;
    }

    public int ArgumentCount => _faces.Length;

    /// <summary>Result faces that face <paramref name="face"/> of argument <paramref name="argument"/> became (itself if unchanged, empty if removed).</summary>
    public IReadOnlyList<int> FaceImages(int argument, int face) => _faces[argument][face];

    public int FaceCount(int argument) => _faces[argument].Length;

    /// <summary>Result faces generated from edge <paramref name="edge"/> of argument <paramref name="argument"/>, e.g. extrusion side faces.</summary>
    public IReadOnlyList<int> GeneratedFromEdge(int argument, int edge) => _edgeGenerated[argument][edge];

    public int EdgeCount(int argument) => _edgeGenerated[argument].Length;

    /// <summary>Start cap faces of a prism or revolution, as result face indices.</summary>
    public IReadOnlyList<int> StartCaps { get; }

    /// <summary>End cap faces of a prism or revolution, as result face indices.</summary>
    public IReadOnlyList<int> EndCaps { get; }

    internal static unsafe ShapeHistory Read(HistoryHandle handle)
    {
        var faces = new List<int[][]>();
        var edges = new List<int[][]>();
        for (var argument = 0; ; argument++)
        {
            if (OcctNative.HistoryMap(handle, argument, 0, null, 0, null, 0, out _, out _) != OcctNative.Ok)
            {
                break;
            }
            faces.Add(ReadMap(handle, argument, 0));
            edges.Add(ReadMap(handle, argument, 1));
        }
        return new ShapeHistory([.. faces], [.. edges], ReadCaps(handle, 0), ReadCaps(handle, 1));
    }

    private static unsafe int[][] ReadMap(HistoryHandle handle, int argument, int kind)
    {
        OcctNative.Check(OcctNative.HistoryMap(handle, argument, kind, null, 0, null, 0, out var sourceCount, out var targetCount));
        var offsets = new int[sourceCount + 1];
        var targets = new int[Math.Max(targetCount, 1)];
        fixed (int* o = offsets)
        fixed (int* t = targets)
        {
            OcctNative.Check(OcctNative.HistoryMap(handle, argument, kind, o, offsets.Length, t, targets.Length, out _, out _));
        }
        var map = new int[sourceCount][];
        for (var i = 0; i < sourceCount; i++)
        {
            map[i] = targets[offsets[i]..offsets[i + 1]];
        }
        return map;
    }

    private static unsafe int[] ReadCaps(HistoryHandle handle, int which)
    {
        OcctNative.Check(OcctNative.HistoryCaps(handle, which, null, 0, out var count));
        var caps = new int[count];
        fixed (int* c = caps)
        {
            OcctNative.Check(OcctNative.HistoryCaps(handle, which, c, count, out _));
        }
        return caps;
    }
}

/// <summary>A shape produced by an operation, with the operation's history.</summary>
public sealed record OperationResult(Shape Shape, ShapeHistory History);
