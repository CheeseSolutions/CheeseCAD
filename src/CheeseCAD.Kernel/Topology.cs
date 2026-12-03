namespace CheeseCAD.Kernel;

public enum SurfaceType
{
    Plane = 0,
    Cylinder = 1,
    Cone = 2,
    Sphere = 3,
    Torus = 4,
    Other = 5,
}

public enum CurveType
{
    Line = 0,
    Circle = 1,
    Ellipse = 2,
    Other = 3,
}

/// <summary>Geometric description of one face of a shape.</summary>
/// <param name="Index">0-based face index within the shape.</param>
/// <param name="Normal">Outward normal at the middle of the face.</param>
/// <param name="Axis">Plane normal, or cylinder/cone/torus axis direction.</param>
/// <param name="Origin">Point on the plane or axis.</param>
public sealed record FaceInfo(int Index, SurfaceType Type, double Area, Vec3 Center, Vec3 Normal, Vec3 Axis, Vec3 Origin, double Radius);

/// <summary>Geometric description of one edge of a shape.</summary>
/// <param name="Index">0-based edge index within the shape.</param>
/// <param name="Face1">Index of an adjacent face, or -1.</param>
/// <param name="Face2">Index of the other adjacent face, or -1 (or equal to Face1 on seams).</param>
/// <param name="Direction">Line direction or circle axis.</param>
public sealed record EdgeInfo(
    int Index, CurveType Type, int Face1, int Face2, bool Degenerated, double Length,
    Vec3 Middle, Vec3 Start, Vec3 End, Vec3 Direction, Vec3 Center, double Radius)
{
    public bool IsAdjacentTo(int face) => Face1 == face || Face2 == face;
}
