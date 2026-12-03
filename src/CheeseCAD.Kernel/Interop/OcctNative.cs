using System.Runtime.InteropServices;

namespace CheeseCAD.Kernel.Interop;

/// <summary>P/Invoke declarations for native/cheese_occt/cheese_occt.h.</summary>
internal static partial class OcctNative
{
    private const string Library = "cheese_occt";

    public const int Ok = 0;

    public const int KindSolid = 0;
    public const int KindShell = 1;
    public const int KindFace = 2;
    public const int KindWire = 3;
    public const int KindEdge = 4;
    public const int KindVertex = 5;

    [LibraryImport(Library, EntryPoint = "cc_last_error")]
    private static partial IntPtr LastErrorPtr();

    public static string LastError() => Marshal.PtrToStringUTF8(LastErrorPtr()) ?? string.Empty;

    [LibraryImport(Library, EntryPoint = "cc_shape_free")]
    public static partial void ShapeFree(IntPtr shape);

    [LibraryImport(Library, EntryPoint = "cc_make_box")]
    public static partial int MakeBox(double x, double y, double z, double dx, double dy, double dz, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_make_cylinder")]
    public static partial int MakeCylinder(
        double x, double y, double z, double nx, double ny, double nz, double radius, double height, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_boolean")]
    public static partial int Boolean(int op, ShapeHandle a, ShapeHandle b, out ShapeHandle result, out HistoryHandle history);

    [LibraryImport(Library, EntryPoint = "cc_fillet_all_edges")]
    public static partial int FilletAllEdges(ShapeHandle shape, double radius, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_shape_is_valid")]
    public static partial int ShapeIsValid(ShapeHandle shape, out int valid);

    [LibraryImport(Library, EntryPoint = "cc_shape_count")]
    public static partial int ShapeCount(ShapeHandle shape, int kind, out int count);

    [LibraryImport(Library, EntryPoint = "cc_shape_volume")]
    public static partial int ShapeVolume(ShapeHandle shape, out double volume);

    [LibraryImport(Library, EntryPoint = "cc_shape_area")]
    public static partial int ShapeArea(ShapeHandle shape, out double area);

    [LibraryImport(Library, EntryPoint = "cc_shape_bounds")]
    public static unsafe partial int ShapeBounds(ShapeHandle shape, double* box);

    [LibraryImport(Library, EntryPoint = "cc_write_step", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int WriteStep(ShapeHandle shape, string path);

    [LibraryImport(Library, EntryPoint = "cc_read_step", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ReadStep(string path, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_write_brep", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int WriteBrep(ShapeHandle shape, string path);

    [LibraryImport(Library, EntryPoint = "cc_read_brep", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ReadBrep(string path, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_write_stl", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int WriteStl(ShapeHandle shape, string path, double linearDeflection, double angularDeflection, int binary);

    [LibraryImport(Library, EntryPoint = "cc_mesh_create")]
    public static partial int MeshCreate(ShapeHandle shape, double linearDeflection, double angularDeflection, out MeshHandle mesh);

    [LibraryImport(Library, EntryPoint = "cc_mesh_free")]
    public static partial void MeshFree(IntPtr mesh);

    [LibraryImport(Library, EntryPoint = "cc_mesh_counts")]
    public static partial int MeshCounts(MeshHandle mesh, out int vertexCount, out int triangleCount);

    [LibraryImport(Library, EntryPoint = "cc_mesh_copy")]
    public static unsafe partial int MeshCopy(MeshHandle mesh, float* positions, float* normals, uint* indices, int* triangleFaces);

    // ---------------------------------------------------------------- lists

    [LibraryImport(Library, EntryPoint = "cc_list_free")]
    public static partial void ListFree(IntPtr list);

    [LibraryImport(Library, EntryPoint = "cc_list_count")]
    public static partial int ListCount(ListHandle list, out int count);

    [LibraryImport(Library, EntryPoint = "cc_list_get")]
    public static partial int ListGet(ListHandle list, int index, out ShapeHandle shape);

    // ---------------------------------------------------------------- construction

    [LibraryImport(Library, EntryPoint = "cc_make_segment")]
    public static unsafe partial int MakeSegment(double* a, double* b, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_make_circle")]
    public static unsafe partial int MakeCircle(double* center, double* normal, double radius, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_make_arc")]
    public static unsafe partial int MakeArc(double* center, double* normal, double* start, double* end, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_make_compound")]
    public static unsafe partial int MakeCompound(IntPtr* shapes, int count, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_shape_solids")]
    public static partial int ShapeSolids(ShapeHandle shape, out ListHandle list);

    [LibraryImport(Library, EntryPoint = "cc_mirror")]
    public static partial int Mirror(ShapeHandle shape, double ox, double oy, double oz, double nx, double ny, double nz, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_make_cone")]
    public static partial int MakeCone(double x, double y, double z, double nx, double ny, double nz, double r1, double r2, double height, out ShapeHandle shape);

    [LibraryImport(Library, EntryPoint = "cc_sub_shape")]
    public static partial int SubShape(ShapeHandle shape, int kind, int index, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_distance")]
    public static unsafe partial int Distance(ShapeHandle a, ShapeHandle b, out double distance, double* pa, double* pb);

    [LibraryImport(Library, EntryPoint = "cc_transform")]
    public static unsafe partial int Transform(ShapeHandle shape, double* matrix, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_planar_regions")]
    public static unsafe partial int PlanarRegions(IntPtr* edges, int count, double* plane, out ListHandle regions);

    [LibraryImport(Library, EntryPoint = "cc_face_contains")]
    public static unsafe partial int FaceContains(ShapeHandle face, double* point, out int inside);

    [LibraryImport(Library, EntryPoint = "cc_fuse_faces")]
    public static unsafe partial int FuseFaces(IntPtr* faces, int count, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_edge_sources")]
    public static unsafe partial int EdgeSources(ShapeHandle shape, IntPtr* edges, int count, int* sources, int capacity);

    // ---------------------------------------------------------------- operations with history

    [LibraryImport(Library, EntryPoint = "cc_prism")]
    public static unsafe partial int Prism(ShapeHandle profile, double* direction, out ShapeHandle result, out HistoryHandle history);

    [LibraryImport(Library, EntryPoint = "cc_revol")]
    public static unsafe partial int Revol(ShapeHandle profile, double* origin, double* axis, double angle, out ShapeHandle result, out HistoryHandle history);

    [LibraryImport(Library, EntryPoint = "cc_fillet")]
    public static unsafe partial int Fillet(ShapeHandle shape, int* edges, int count, double radius, out ShapeHandle result, out HistoryHandle history);

    [LibraryImport(Library, EntryPoint = "cc_chamfer")]
    public static unsafe partial int Chamfer(ShapeHandle shape, int* edges, int count, double distance, out ShapeHandle result, out HistoryHandle history);

    [LibraryImport(Library, EntryPoint = "cc_shell")]
    public static unsafe partial int Shell(ShapeHandle shape, int* faces, int count, double thickness, out ShapeHandle result, out HistoryHandle history);

    [LibraryImport(Library, EntryPoint = "cc_history_free")]
    public static partial void HistoryFree(IntPtr history);

    [LibraryImport(Library, EntryPoint = "cc_history_map")]
    public static unsafe partial int HistoryMap(HistoryHandle history, int argument, int kind, int* offsets, int offsetsCapacity,
        int* targets, int targetsCapacity, out int sourceCount, out int targetCount);

    [LibraryImport(Library, EntryPoint = "cc_history_caps")]
    public static unsafe partial int HistoryCaps(HistoryHandle history, int which, int* faces, int capacity, out int count);

    // ---------------------------------------------------------------- topology

    [LibraryImport(Library, EntryPoint = "cc_shape_faces_info")]
    public static unsafe partial int FacesInfo(ShapeHandle shape, NativeFaceInfo* infos, int capacity, out int count);

    [LibraryImport(Library, EntryPoint = "cc_shape_edges_info")]
    public static unsafe partial int EdgesInfo(ShapeHandle shape, NativeEdgeInfo* infos, int capacity, out int count);

    [LibraryImport(Library, EntryPoint = "cc_edge_polylines")]
    public static unsafe partial int EdgePolylines(ShapeHandle shape, double linearDeflection, double angularDeflection,
        float* points, int pointCapacity, out int pointCount, int* starts, int edgeCapacity, out int edgeCount);

    [LibraryImport(Library, EntryPoint = "cc_shape_vertices")]
    public static unsafe partial int Vertices(ShapeHandle shape, double* xyz, int capacity, out int count);

    /// <summary>Throws a <see cref="KernelException"/> if <paramref name="status"/> is an error.</summary>
    public static void Check(int status)
    {
        if (status != Ok)
        {
            throw new KernelException(status, LastError());
        }
    }
}

internal sealed class ShapeHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
{
    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        OcctNative.ShapeFree(handle);
        return true;
    }
}

internal sealed class MeshHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
{
    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        OcctNative.MeshFree(handle);
        return true;
    }
}

internal sealed class ListHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
{
    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        OcctNative.ListFree(handle);
        return true;
    }
}

internal sealed class HistoryHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
{
    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        OcctNative.HistoryFree(handle);
        return true;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeFaceInfo
{
    public int Type;
    public int Reserved;
    public double Area;
    public fixed double Center[3];
    public fixed double Normal[3];
    public fixed double Axis[3];
    public fixed double Origin[3];
    public double Radius;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeEdgeInfo
{
    public int Type;
    public int Face1;
    public int Face2;
    public int Degenerated;
    public double Length;
    public fixed double Middle[3];
    public fixed double Start[3];
    public fixed double End[3];
    public fixed double Direction[3];
    public fixed double Center[3];
    public double Radius;
}
