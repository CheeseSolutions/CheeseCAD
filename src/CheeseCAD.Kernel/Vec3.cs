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
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
}

/// <summary>An axis-aligned bounding box.</summary>
public readonly record struct Box3(Vec3 Min, Vec3 Max)
{
    public Vec3 Size => Max - Min;
    public Vec3 Center => (Min + Max) * 0.5;
}
