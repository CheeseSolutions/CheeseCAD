namespace CheeseCAD.Kernel;

/// <summary>
/// A placed plane: origin plus orthonormal X and Y directions; the normal is X × Y.
/// Sketches live in plane coordinates.
/// </summary>
public readonly record struct Plane3
{
    public Plane3(Vec3 origin, Vec3 normal, Vec3 xDirection)
    {
        var n = normal.Normalized();
        // Make X exactly perpendicular to the normal.
        var x = (xDirection - n * Vec3.Dot(xDirection, n)).Normalized();
        if (x.Length < 0.5)
        {
            throw new ArgumentException("X direction must not be parallel to the normal.", nameof(xDirection));
        }
        Origin = origin;
        Normal = n;
        XDirection = x;
    }

    public Vec3 Origin { get; }
    public Vec3 Normal { get; }
    public Vec3 XDirection { get; }
    public Vec3 YDirection => Vec3.Cross(Normal, XDirection);

    public static Plane3 XY => new(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX);
    /// <summary>Front plane: X to the right, Z up, normal towards -Y.</summary>
    public static Plane3 XZ => new(Vec3.Zero, -Vec3.UnitY, Vec3.UnitX);
    /// <summary>Right plane: Y to the right, Z up, normal towards +X.</summary>
    public static Plane3 YZ => new(Vec3.Zero, Vec3.UnitX, Vec3.UnitY);

    public Vec3 ToWorld(Vec2 p) => Origin + XDirection * p.X + YDirection * p.Y;

    public Vec3 ToWorldDirection(Vec2 v) => XDirection * v.X + YDirection * v.Y;

    public Vec2 ToLocal(Vec3 p)
    {
        var d = p - Origin;
        return new Vec2(Vec3.Dot(d, XDirection), Vec3.Dot(d, YDirection));
    }

    public Plane3 Offset(double distance) => new(Origin + Normal * distance, Normal, XDirection);

    public Plane3 Flipped() => new(Origin, -Normal, XDirection);

    internal unsafe void CopyTo(double* destination)
    {
        Origin.CopyTo(destination);
        Normal.CopyTo(destination + 3);
        XDirection.CopyTo(destination + 6);
    }
}
