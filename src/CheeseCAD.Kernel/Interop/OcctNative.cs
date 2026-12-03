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

    [LibraryImport(Library, EntryPoint = "cc_boolean_fuse")]
    public static partial int BooleanFuse(ShapeHandle a, ShapeHandle b, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_boolean_cut")]
    public static partial int BooleanCut(ShapeHandle a, ShapeHandle b, out ShapeHandle result);

    [LibraryImport(Library, EntryPoint = "cc_boolean_common")]
    public static partial int BooleanCommon(ShapeHandle a, ShapeHandle b, out ShapeHandle result);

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
