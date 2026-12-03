using CheeseCAD.Kernel;
using CheeseCAD.Model.References;

namespace CheeseCAD.Api;

/// <summary>
/// A selection of faces, stored in the document as a query and re-evaluated on every
/// rebuild (so it follows the model when parameters change). Combine with
/// <c>|</c> (union) and <c>-</c> (difference); narrow with the filter members.
/// </summary>
public sealed class Faces
{
    internal Faces(FaceQuery query) => Query = query;

    public FaceQuery Query { get; }

    /// <summary>Every face of the model at that point of the timeline.</summary>
    public static Faces All => new(new AllFaces());

    /// <summary>Faces created by a feature, optionally with a role ("end", "side", "fillet", ...).</summary>
    public static Faces Named(string name) => new(new NamedFaces(name));

    public Faces Where(FaceFilter filter) => new(Query.Where(filter));

    /// <summary>Planar faces whose outward normal points along <paramref name="direction"/>.</summary>
    public Faces Facing(Vec3 direction) => Where(new NormalFilter(direction));

    public Faces FacingUp => Facing(Vec3.UnitZ);
    public Faces FacingDown => Facing(-Vec3.UnitZ);

    /// <summary>The faces furthest along <paramref name="direction"/>.</summary>
    public Faces Extreme(Vec3 direction) => Where(new ExtremeFaceFilter(direction));

    public Faces Top => Extreme(Vec3.UnitZ);
    public Faces Bottom => Extreme(-Vec3.UnitZ);

    public Faces Planar => Where(new SurfaceFilter(SurfaceType.Plane));
    public Faces Cylindrical => Where(new SurfaceFilter(SurfaceType.Cylinder));

    /// <summary>All edges bounding these faces.</summary>
    public Edges Edges => new(new FaceEdges(Query));

    /// <summary>Edges where these faces meet <paramref name="other"/>.</summary>
    public Edges EdgesWith(Faces other) => new(new EdgesBetween(Query, other.Query));

    public static Faces operator |(Faces a, Faces b) => new(a.Query.Union(b.Query));
    public static Faces operator -(Faces a, Faces b) => new(a.Query.Except(b.Query));

    /// <summary>Use a single planar face as a sketch plane.</summary>
    public static implicit operator Plane(Faces face) => new(new FacePlane(face.Query));
}

/// <summary>A selection of edges, stored as a query (see <see cref="Faces"/>).</summary>
public sealed class Edges
{
    internal Edges(EdgeQuery query) => Query = query;

    public EdgeQuery Query { get; }

    public static Edges All => new(new AllEdges());

    public Edges Where(EdgeFilter filter) => new(Query.Where(filter));

    /// <summary>Straight edges parallel to <paramref name="direction"/>.</summary>
    public Edges Parallel(Vec3 direction) => Where(new DirectionFilter(direction));

    /// <summary>Straight edges parallel to Z.</summary>
    public Edges Vertical => Parallel(Vec3.UnitZ);

    public Edges Lines => Where(new CurveFilter(CurveType.Line));
    public Edges Circles => Where(new CurveFilter(CurveType.Circle));

    /// <summary>The edges furthest along <paramref name="direction"/>.</summary>
    public Edges Extreme(Vec3 direction) => Where(new ExtremeEdgeFilter(direction));

    public Edges Top => Extreme(Vec3.UnitZ);
    public Edges Bottom => Extreme(-Vec3.UnitZ);

    public static Edges operator |(Edges a, Edges b) => new(a.Query.Union(b.Query));
    public static Edges operator -(Edges a, Edges b) => new(a.Query.Except(b.Query));
}

/// <summary>A plane to sketch on or offset from.</summary>
public sealed class Plane
{
    internal Plane(PlaneRef reference) => Reference = reference;

    public PlaneRef Reference { get; }

    public static Plane XY { get; } = new(PlaneRef.XY);
    /// <summary>Front plane (X right, Z up); its normal points to -Y.</summary>
    public static Plane XZ { get; } = new(PlaneRef.XZ);
    /// <summary>Right plane (Y right, Z up); its normal points to +X.</summary>
    public static Plane YZ { get; } = new(PlaneRef.YZ);
}

/// <summary>An axis to revolve around.</summary>
public sealed class Axis
{
    internal Axis(AxisRef reference) => Reference = reference;

    public AxisRef Reference { get; }

    public static Axis X { get; } = new(AxisRef.X);
    public static Axis Y { get; } = new(AxisRef.Y);
    public static Axis Z { get; } = new(AxisRef.Z);

    /// <summary>A single straight edge.</summary>
    public static Axis Along(Edges edge) => new(new EdgeAxis(edge.Query));
}
