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

    /// <summary>A cone frustum: radius <paramref name="baseRadius"/> at <paramref name="baseCenter"/>, <paramref name="topRadius"/> at <paramref name="height"/> along <paramref name="axis"/>.</summary>
    public static Shape Cone(Vec3 baseCenter, Vec3 axis, double baseRadius, double topRadius, double height) =>
        From(OcctNative.MakeCone(baseCenter.X, baseCenter.Y, baseCenter.Z, axis.X, axis.Y, axis.Z, baseRadius, topRadius, height, out var h), h);

    // ---------------------------------------------------------------- operations

    /// <summary>The mirror image across a plane (through <paramref name="origin"/>, with <paramref name="normal"/>).</summary>
    public Shape Mirrored(Vec3 origin, Vec3 normal) =>
        From(OcctNative.Mirror(_handle, origin.X, origin.Y, origin.Z, normal.X, normal.Y, normal.Z, out var h), h);

    /// <summary>One face, edge or vertex of this shape as a shape of its own (index as in <see cref="Faces"/>/<see cref="Edges"/>/<see cref="Vertices"/>).</summary>
    public Shape SubShape(TopologyKind kind, int index) => From(OcctNative.SubShape(_handle, (int)kind, index, out var h), h);

    /// <summary>The minimum distance to another shape, with the closest point on each.</summary>
    public unsafe (double Distance, Vec3 OnThis, Vec3 OnOther) DistanceTo(Shape other)
    {
        var a = stackalloc double[3];
        var b = stackalloc double[3];
        OcctNative.Check(OcctNative.Distance(_handle, other._handle, out var distance, a, b));
        return (distance, new Vec3(a[0], a[1], a[2]), new Vec3(b[0], b[1], b[2]));
    }

    public Shape Fuse(Shape other) => Boolean(BooleanOp.Fuse, other).Shape;

    public Shape Cut(Shape tool) => Boolean(BooleanOp.Cut, tool).Shape;

    public Shape Common(Shape other) => Boolean(BooleanOp.Common, other).Shape;

    /// <summary>Boolean of this (history argument 0) and <paramref name="tool"/> (argument 1). Coplanar faces are merged.</summary>
    public OperationResult Boolean(BooleanOp op, Shape tool) =>
        WithHistory(OcctNative.Boolean((int)op, _handle, tool._handle, out var h, out var history), h, history);

    /// <summary>Sweeps this profile (planar face or faces) along <paramref name="direction"/>; its length is the distance.</summary>
    public unsafe OperationResult Prism(Vec3 direction)
    {
        var d = stackalloc double[3];
        direction.CopyTo(d);
        return WithHistory(OcctNative.Prism(_handle, d, out var h, out var history), h, history);
    }

    /// <summary>Revolves this profile around an axis by <paramref name="angle"/> radians.</summary>
    public unsafe OperationResult Revolve(Vec3 axisOrigin, Vec3 axisDirection, double angle)
    {
        var o = stackalloc double[3];
        var a = stackalloc double[3];
        axisOrigin.CopyTo(o);
        axisDirection.CopyTo(a);
        return WithHistory(OcctNative.Revol(_handle, o, a, angle, out var h, out var history), h, history);
    }

    /// <summary>Rounds the given edges (indices as in <see cref="Edges"/>).</summary>
    public unsafe OperationResult Fillet(IReadOnlyCollection<int> edges, double radius)
    {
        var indices = edges.ToArray();
        fixed (int* e = indices)
        {
            return WithHistory(OcctNative.Fillet(_handle, e, indices.Length, radius, out var h, out var history), h, history);
        }
    }

    /// <summary>Bevels the given edges with an equal distance.</summary>
    public unsafe OperationResult Chamfer(IReadOnlyCollection<int> edges, double distance)
    {
        var indices = edges.ToArray();
        fixed (int* e = indices)
        {
            return WithHistory(OcctNative.Chamfer(_handle, e, indices.Length, distance, out var h, out var history), h, history);
        }
    }

    /// <summary>Hollows the solid, opening the given faces. Positive thickness keeps the outside and grows inwards.</summary>
    public unsafe OperationResult Shell(IReadOnlyCollection<int> openFaces, double thickness)
    {
        var indices = openFaces.ToArray();
        fixed (int* f = indices)
        {
            // OCCT: negative offset goes inwards.
            return WithHistory(OcctNative.Shell(_handle, f, indices.Length, -thickness, out var h, out var history), h, history);
        }
    }

    public unsafe Shape Transformed(Transform3 transform)
    {
        var m = stackalloc double[12];
        transform.CopyTo(m);
        return From(OcctNative.Transform(_handle, m, out var h), h);
    }

    /// <summary>The solids of this shape.</summary>
    public IReadOnlyList<Shape> Solids()
    {
        OcctNative.Check(OcctNative.ShapeSolids(_handle, out var list));
        using (list)
        {
            return ReadList(list);
        }
    }

    // ---------------------------------------------------------------- construction

    public static unsafe Shape Segment(Vec3 a, Vec3 b)
    {
        var pa = stackalloc double[3];
        var pb = stackalloc double[3];
        a.CopyTo(pa);
        b.CopyTo(pb);
        return From(OcctNative.MakeSegment(pa, pb, out var h), h);
    }

    public static unsafe Shape Circle(Vec3 center, Vec3 normal, double radius)
    {
        var c = stackalloc double[3];
        var n = stackalloc double[3];
        center.CopyTo(c);
        normal.CopyTo(n);
        return From(OcctNative.MakeCircle(c, n, radius, out var h), h);
    }

    /// <summary>Arc around <paramref name="center"/>, counter-clockwise about <paramref name="normal"/>, from <paramref name="start"/> to <paramref name="end"/>.</summary>
    public static unsafe Shape Arc(Vec3 center, Vec3 normal, Vec3 start, Vec3 end)
    {
        var c = stackalloc double[3];
        var n = stackalloc double[3];
        var s = stackalloc double[3];
        var e = stackalloc double[3];
        center.CopyTo(c);
        normal.CopyTo(n);
        start.CopyTo(s);
        end.CopyTo(e);
        return From(OcctNative.MakeArc(c, n, s, e, out var h), h);
    }

    public static unsafe Shape Compound(IReadOnlyList<Shape> shapes) =>
        WithHandles(shapes, (p, n) => From(OcctNative.MakeCompound(p, n, out var h), h));

    /// <summary>All closed regions the <paramref name="edges"/> divide <paramref name="plane"/> into, as faces (holes included).</summary>
    public static unsafe IReadOnlyList<Shape> PlanarRegions(IReadOnlyList<Shape> edges, Plane3 plane) =>
        WithHandles(edges, (p, n) =>
        {
            var pl = stackalloc double[9];
            plane.CopyTo(pl);
            OcctNative.Check(OcctNative.PlanarRegions(p, n, pl, out var list));
            using (list)
            {
                return ReadList(list);
            }
        });

    /// <summary>True if this face strictly contains <paramref name="point"/> (which should lie on its surface).</summary>
    public unsafe bool Contains(Vec3 point)
    {
        var p = stackalloc double[3];
        point.CopyTo(p);
        OcctNative.Check(OcctNative.FaceContains(_handle, p, out var inside));
        return inside != 0;
    }

    /// <summary>Unites planar faces, removing edges they share.</summary>
    public static unsafe Shape FuseFaces(IReadOnlyList<Shape> faces) =>
        WithHandles(faces, (p, n) => From(OcctNative.FuseFaces(p, n, out var h), h));

    /// <summary>For each edge of this shape, the index into <paramref name="edges"/> of the edge containing it, or -1.</summary>
    public unsafe int[] EdgeSources(IReadOnlyList<Shape> edges)
    {
        var sources = new int[Count(TopologyKind.Edge)];
        return WithHandles(edges, (p, n) =>
        {
            fixed (int* s = sources)
            {
                OcctNative.Check(OcctNative.EdgeSources(_handle, p, n, s, sources.Length));
            }
            return sources;
        });
    }

    // ---------------------------------------------------------------- topology

    /// <summary>All faces with their geometry, in index order.</summary>
    public unsafe IReadOnlyList<FaceInfo> Faces()
    {
        OcctNative.Check(OcctNative.FacesInfo(_handle, null, 0, out var count));
        var native = new NativeFaceInfo[count];
        fixed (NativeFaceInfo* p = native)
        {
            OcctNative.Check(OcctNative.FacesInfo(_handle, p, count, out _));
            var result = new FaceInfo[count];
            for (var i = 0; i < count; i++)
            {
                var f = &p[i];
                result[i] = new FaceInfo(i, (SurfaceType)f->Type, f->Area, Vec3.From(f->Center), Vec3.From(f->Normal),
                    Vec3.From(f->Axis), Vec3.From(f->Origin), f->Radius);
            }
            return result;
        }
    }

    /// <summary>All edges with their geometry and adjacent faces, in index order.</summary>
    /// <summary>
    /// Every edge as a polyline, for display and picking. Edge indices match
    /// <see cref="Edges"/>.
    /// </summary>
    public unsafe EdgePolylines EdgePolylines(double linearDeflection = 0.05, double angularDeflection = 0.3)
    {
        OcctNative.Check(OcctNative.EdgePolylines(_handle, linearDeflection, angularDeflection, null, 0, out var pointCount, null, 0, out var edgeCount));
        var points = new float[pointCount * 3];
        var starts = new int[edgeCount + 1];
        fixed (float* p = points)
        fixed (int* s = starts)
        {
            OcctNative.Check(OcctNative.EdgePolylines(_handle, linearDeflection, angularDeflection, p, pointCount, out _, s, edgeCount, out _));
        }
        return new EdgePolylines(points, starts);
    }

    /// <summary>Positions of all vertices (TopExp order).</summary>
    public unsafe Vec3[] Vertices()
    {
        OcctNative.Check(OcctNative.Vertices(_handle, null, 0, out var count));
        var xyz = new double[count * 3];
        fixed (double* p = xyz)
        {
            OcctNative.Check(OcctNative.Vertices(_handle, p, count, out _));
        }
        return [.. Enumerable.Range(0, count).Select(i => new Vec3(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2]))];
    }

    public unsafe IReadOnlyList<EdgeInfo> Edges()
    {
        OcctNative.Check(OcctNative.EdgesInfo(_handle, null, 0, out var count));
        var native = new NativeEdgeInfo[count];
        fixed (NativeEdgeInfo* p = native)
        {
            OcctNative.Check(OcctNative.EdgesInfo(_handle, p, count, out _));
            var result = new EdgeInfo[count];
            for (var i = 0; i < count; i++)
            {
                var e = &p[i];
                result[i] = new EdgeInfo(i, (CurveType)e->Type, e->Face1, e->Face2, e->Degenerated != 0, e->Length,
                    Vec3.From(e->Middle), Vec3.From(e->Start), Vec3.From(e->End), Vec3.From(e->Direction),
                    Vec3.From(e->Center), e->Radius);
            }
            return result;
        }
    }

    // ---------------------------------------------------------------- helpers

    private static OperationResult WithHistory(int status, ShapeHandle shape, HistoryHandle history)
    {
        using (history)
        {
            var result = From(status, shape);
            return new OperationResult(result, ShapeHistory.Read(history));
        }
    }

    private static IReadOnlyList<Shape> ReadList(ListHandle list)
    {
        OcctNative.Check(OcctNative.ListCount(list, out var count));
        var shapes = new Shape[count];
        for (var i = 0; i < count; i++)
        {
            shapes[i] = From(OcctNative.ListGet(list, i, out var h), h);
        }
        return shapes;
    }

    private unsafe delegate T HandlesFunc<T>(IntPtr* handles, int count);

    /// <summary>Pins the native handles of <paramref name="shapes"/> for the duration of <paramref name="body"/>.</summary>
    private static unsafe T WithHandles<T>(IReadOnlyList<Shape> shapes, HandlesFunc<T> body)
    {
        var handles = new IntPtr[shapes.Count];
        var added = 0;
        try
        {
            for (; added < shapes.Count; added++)
            {
                var success = false;
                shapes[added]._handle.DangerousAddRef(ref success);
                handles[added] = shapes[added]._handle.DangerousGetHandle();
            }
            fixed (IntPtr* p = handles)
            {
                return body(p, handles.Length);
            }
        }
        finally
        {
            for (var i = 0; i < added; i++)
            {
                shapes[i]._handle.DangerousRelease();
            }
        }
    }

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
