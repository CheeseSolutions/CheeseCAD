using CheeseCAD.Kernel.Interop;

namespace CheeseCAD.Kernel;

/// <summary>
/// An immutable B-rep shape (solid, shell, compound, ...). Operations return new
/// shapes. Dispose shapes you no longer need to release native memory early; the
/// finalizer releases them otherwise.
/// </summary>
public sealed class Shape : IDisposable
{
    private readonly ShapeHandle _handle;

    private Shape(ShapeHandle handle) => _handle = handle;

    private static Shape From(int status, ShapeHandle handle)
    {
        if (status != OcctNative.Ok)
        {
            var error = new KernelException(status, OcctNative.LastError());
            handle.Dispose();
            throw error;
        }
        return new Shape(handle);
    }

    // ---------------------------------------------------------------- primitives

    /// <summary>An axis-aligned box with one corner at <paramref name="corner"/>.</summary>
    public static Shape Box(Vec3 corner, double dx, double dy, double dz) =>
        From(OcctNative.MakeBox(corner.X, corner.Y, corner.Z, dx, dy, dz, out var h), h);

    /// <summary>A cylinder whose base circle is centred at <paramref name="baseCenter"/>, extruded along <paramref name="axis"/>.</summary>
    public static Shape Cylinder(Vec3 baseCenter, Vec3 axis, double radius, double height) =>
        From(OcctNative.MakeCylinder(baseCenter.X, baseCenter.Y, baseCenter.Z, axis.X, axis.Y, axis.Z, radius, height, out var h), h);

    // ---------------------------------------------------------------- operations

    public Shape Fuse(Shape other) => From(OcctNative.BooleanFuse(_handle, other._handle, out var h), h);

    public Shape Cut(Shape tool) => From(OcctNative.BooleanCut(_handle, tool._handle, out var h), h);

    public Shape Common(Shape other) => From(OcctNative.BooleanCommon(_handle, other._handle, out var h), h);

    /// <summary>Rounds every edge with the same radius.</summary>
    public Shape FilletAllEdges(double radius) => From(OcctNative.FilletAllEdges(_handle, radius, out var h), h);

    // ---------------------------------------------------------------- queries

    public bool IsValid
    {
        get
        {
            OcctNative.Check(OcctNative.ShapeIsValid(_handle, out var valid));
            return valid != 0;
        }
    }

    public int Count(TopologyKind kind)
    {
        OcctNative.Check(OcctNative.ShapeCount(_handle, (int)kind, out var count));
        return count;
    }

    public double Volume
    {
        get
        {
            OcctNative.Check(OcctNative.ShapeVolume(_handle, out var volume));
            return volume;
        }
    }

    public double Area
    {
        get
        {
            OcctNative.Check(OcctNative.ShapeArea(_handle, out var area));
            return area;
        }
    }

    public unsafe Box3 Bounds
    {
        get
        {
            var b = stackalloc double[6];
            OcctNative.Check(OcctNative.ShapeBounds(_handle, b));
            return new Box3(new Vec3(b[0], b[1], b[2]), new Vec3(b[3], b[4], b[5]));
        }
    }

    // ---------------------------------------------------------------- tessellation

    /// <summary>
    /// Tessellates the shape.
    /// </summary>
    /// <param name="linearDeflection">Maximum distance between mesh and surface, in mm.</param>
    /// <param name="angularDeflection">Maximum angle between adjacent triangle normals, in radians.</param>
    public unsafe Mesh Tessellate(double linearDeflection = 0.05, double angularDeflection = 0.3)
    {
        OcctNative.Check(OcctNative.MeshCreate(_handle, linearDeflection, angularDeflection, out var mesh));
        using (mesh)
        {
            OcctNative.Check(OcctNative.MeshCounts(mesh, out var vertexCount, out var triangleCount));
            var positions = new float[vertexCount * 3];
            var normals = new float[vertexCount * 3];
            var indices = new uint[triangleCount * 3];
            var faces = new int[triangleCount];
            fixed (float* p = positions)
            fixed (float* n = normals)
            fixed (uint* i = indices)
            fixed (int* f = faces)
            {
                OcctNative.Check(OcctNative.MeshCopy(mesh, p, n, i, f));
            }
            return new Mesh(positions, normals, indices, faces);
        }
    }

    // ---------------------------------------------------------------- exchange

    public void WriteStep(string path) => OcctNative.Check(OcctNative.WriteStep(_handle, path));

    public static Shape ReadStep(string path) => From(OcctNative.ReadStep(path, out var h), h);

    public void WriteBrep(string path) => OcctNative.Check(OcctNative.WriteBrep(_handle, path));

    public static Shape ReadBrep(string path) => From(OcctNative.ReadBrep(path, out var h), h);

    /// <summary>Writes a (by default binary) STL file.</summary>
    public void WriteStl(string path, double linearDeflection = 0.01, double angularDeflection = 0.2, bool binary = true) =>
        OcctNative.Check(OcctNative.WriteStl(_handle, path, linearDeflection, angularDeflection, binary ? 1 : 0));

    public void Dispose() => _handle.Dispose();
}
