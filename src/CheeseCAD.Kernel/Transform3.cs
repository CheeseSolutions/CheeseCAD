namespace CheeseCAD.Kernel;

/// <summary>A rigid (or affine) transform: 3x3 linear part plus translation.</summary>
public readonly record struct Transform3(
    double M11, double M12, double M13, double Tx,
    double M21, double M22, double M23, double Ty,
    double M31, double M32, double M33, double Tz)
{
    public static Transform3 Identity => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0);

    public static Transform3 Translation(Vec3 offset) => new(1, 0, 0, offset.X, 0, 1, 0, offset.Y, 0, 0, 1, offset.Z);

    /// <summary>Rotation by <paramref name="angle"/> radians around the axis through <paramref name="origin"/>.</summary>
    public static Transform3 Rotation(Vec3 origin, Vec3 axis, double angle)
    {
        var a = axis.Normalized();
        var (c, s) = (Math.Cos(angle), Math.Sin(angle));
        var t = 1 - c;
        var r = new Transform3(
            t * a.X * a.X + c, t * a.X * a.Y - s * a.Z, t * a.X * a.Z + s * a.Y, 0,
            t * a.X * a.Y + s * a.Z, t * a.Y * a.Y + c, t * a.Y * a.Z - s * a.X, 0,
            t * a.X * a.Z - s * a.Y, t * a.Y * a.Z + s * a.X, t * a.Z * a.Z + c, 0);
        // p' = R (p - o) + o
        var moved = origin - r.ApplyToVector(origin);
        return r with { Tx = moved.X, Ty = moved.Y, Tz = moved.Z };
    }

    public Vec3 Apply(Vec3 p) => ApplyToVector(p) + new Vec3(Tx, Ty, Tz);

    public Vec3 ApplyToVector(Vec3 v) => new(
        M11 * v.X + M12 * v.Y + M13 * v.Z,
        M21 * v.X + M22 * v.Y + M23 * v.Z,
        M31 * v.X + M32 * v.Y + M33 * v.Z);

    /// <summary>The transform that applies <paramref name="first"/>, then this.</summary>
    public Transform3 After(Transform3 first)
    {
        var c0 = ApplyToVector(new Vec3(first.M11, first.M21, first.M31));
        var c1 = ApplyToVector(new Vec3(first.M12, first.M22, first.M32));
        var c2 = ApplyToVector(new Vec3(first.M13, first.M23, first.M33));
        var t = Apply(new Vec3(first.Tx, first.Ty, first.Tz));
        return new Transform3(c0.X, c1.X, c2.X, t.X, c0.Y, c1.Y, c2.Y, t.Y, c0.Z, c1.Z, c2.Z, t.Z);
    }

    internal unsafe void CopyTo(double* m)
    {
        m[0] = M11; m[1] = M12; m[2] = M13; m[3] = Tx;
        m[4] = M21; m[5] = M22; m[6] = M23; m[7] = Ty;
        m[8] = M31; m[9] = M32; m[10] = M33; m[11] = Tz;
    }
}
