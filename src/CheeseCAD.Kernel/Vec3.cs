namespace CheeseCAD.Kernel;

/// <summary>A 3D point or vector in model units (millimetres).</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 Zero => new(0, 0, 0);
    public static Vec3 UnitX => new(1, 0, 0);
    public static Vec3 UnitY => new(0, 1, 0);
    public static Vec3 UnitZ => new(0, 0, 1);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(double s, Vec3 a) => a * s;
    public static Vec3 operator /(Vec3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public Vec3 Normalized()
    {
        var length = Length;
        return length > 0 ? this / length : this;
    }

    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vec3 Cross(Vec3 a, Vec3 b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>True if both are (anti)parallel within <paramref name="tolerance"/> (sine of the angle).</summary>
    public static bool AreParallel(Vec3 a, Vec3 b, double tolerance = 1e-6) =>
        Cross(a.Normalized(), b.Normalized()).Length <= tolerance;

    public override string ToString() => $"({X:G6}, {Y:G6}, {Z:G6})";

    internal unsafe void CopyTo(double* destination)
    {
        destination[0] = X;
        destination[1] = Y;
        destination[2] = Z;
    }

    internal static unsafe Vec3 From(double* source) => new(source[0], source[1], source[2]);
}

/// <summary>A 2D point or vector in sketch coordinates (millimetres).</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 Zero => new(0, 0);

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static Vec2 operator /(Vec2 a, double s) => new(a.X / s, a.Y / s);

    public double Length => Math.Sqrt(X * X + Y * Y);

    public override string ToString() => $"({X:G6}, {Y:G6})";
}

/// <summary>An axis-aligned bounding box.</summary>
public readonly record struct Box3(Vec3 Min, Vec3 Max)
{
    public Vec3 Size => Max - Min;
    public Vec3 Center => (Min + Max) * 0.5;

    public Box3 Union(Box3 other) =>
        new(new Vec3(Math.Min(Min.X, other.Min.X), Math.Min(Min.Y, other.Min.Y), Math.Min(Min.Z, other.Min.Z)),
            new Vec3(Math.Max(Max.X, other.Max.X), Math.Max(Max.Y, other.Max.Y), Math.Max(Max.Z, other.Max.Z)));
}
