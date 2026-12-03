using System.Numerics;

namespace CheeseCAD.Rendering;

/// <summary>
/// Turntable camera orbiting a target point, Z up (CAD convention).
/// </summary>
public sealed class OrbitCamera
{
    public Vector3 Target { get; set; }
    public float Distance { get; set; } = 100;
    /// <summary>Rotation around world Z, radians.</summary>
    public float Yaw { get; set; } = MathF.PI / 4;
    /// <summary>Elevation above the XY plane, radians.</summary>
    public float Pitch { get; set; } = MathF.PI / 6;
    public float FieldOfView { get; set; } = MathF.PI / 4;

    public Vector3 Eye
    {
        get
        {
            var dir = new Vector3(
                MathF.Cos(Pitch) * MathF.Cos(Yaw),
                MathF.Cos(Pitch) * MathF.Sin(Yaw),
                MathF.Sin(Pitch));
            return Target + dir * Distance;
        }
    }

    public Matrix4x4 View => Matrix4x4.CreateLookAt(Eye, Target, Vector3.UnitZ);

    public Matrix4x4 Projection(float aspect) =>
        Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView, aspect, Distance * 0.01f, Distance * 100f);

    public void Orbit(float deltaYaw, float deltaPitch)
    {
        Yaw += deltaYaw;
        Pitch = Math.Clamp(Pitch + deltaPitch, -MathF.PI / 2 + 0.01f, MathF.PI / 2 - 0.01f);
    }

    /// <summary>Moves the target in the view plane; deltas are in fractions of the view height.</summary>
    public void Pan(float dx, float dy)
    {
        var forward = Vector3.Normalize(Target - Eye);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        var up = Vector3.Cross(right, forward);
        var scale = 2 * Distance * MathF.Tan(FieldOfView / 2);
        Target += (-right * dx + up * dy) * scale;
    }

    public void Zoom(float factor) => Distance = Math.Clamp(Distance * factor, 1e-3f, 1e6f);

    /// <summary>Frames a bounding sphere.</summary>
    public void Fit(Vector3 center, float radius)
    {
        Target = center;
        Distance = radius / MathF.Sin(FieldOfView / 2) * 1.1f;
    }
}
