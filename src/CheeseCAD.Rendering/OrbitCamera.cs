using System.Numerics;

namespace CheeseCAD.Rendering;

/// <summary>
/// Turntable camera orbiting a target point, Z up (CAD convention). Perspective or
/// orthographic; in orthographic mode <see cref="Distance"/> sets the zoom.
/// </summary>
public sealed class OrbitCamera
{
    public Vector3 Target { get; set; }
    public float Distance { get; set; } = 100;
    /// <summary>Rotation around world Z, radians. 0 looks from +X, -π/2 from -Y (front).</summary>
    public float Yaw { get; set; } = -MathF.PI / 3;
    /// <summary>Elevation above the XY plane, radians.</summary>
    public float Pitch { get; set; } = MathF.PI / 6;
    public float FieldOfView { get; set; } = MathF.PI / 4;
    public bool Orthographic { get; set; }

    public const float MaxPitch = MathF.PI / 2 - 1e-4f;

    /// <summary>Unit vector from the target towards the eye.</summary>
    public Vector3 Backward => new(
        MathF.Cos(Pitch) * MathF.Cos(Yaw),
        MathF.Cos(Pitch) * MathF.Sin(Yaw),
        MathF.Sin(Pitch));

    public Vector3 Eye => Target + Backward * Distance;

    /// <summary>Camera up vector; tilts toward +Y in plan views so top views aren't degenerate.</summary>
    public Vector3 Up
    {
        get
        {
            var right = Vector3.Cross(-Backward, Vector3.UnitZ);
            if (right.LengthSquared() < 1e-8f)
            {
                right = new Vector3(-MathF.Sin(Yaw), MathF.Cos(Yaw), 0);
            }
            return Vector3.Normalize(Vector3.Cross(Vector3.Normalize(right), -Backward));
        }
    }

    public Matrix4x4 View => Matrix4x4.CreateLookAt(Eye, Target, Up);

    /// <summary>Height of the visible area at the target, in model units.</summary>
    public float ViewHeight => 2 * Distance * MathF.Tan(FieldOfView / 2);

    public Matrix4x4 Projection(float aspect)
    {
        var near = Distance * 0.01f;
        var far = Distance * 100f;
        if (Orthographic)
        {
            // Pull the near plane back so geometry between eye and target isn't clipped.
            return Matrix4x4.CreateOrthographic(ViewHeight * aspect, ViewHeight, -far, far);
        }
        return Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView, aspect, near, far);
    }

    public void Orbit(float deltaYaw, float deltaPitch)
    {
        Yaw += deltaYaw;
        Pitch = Math.Clamp(Pitch + deltaPitch, -MaxPitch, MaxPitch);
    }

    /// <summary>Moves the target in the view plane; deltas are in fractions of the view height.</summary>
    public void Pan(float dx, float dy)
    {
        var up = Up;
        var right = Vector3.Normalize(Vector3.Cross(-Backward, up));
        Target += (-right * dx + up * dy) * ViewHeight;
    }

    public void Zoom(float factor) => Distance = Math.Clamp(Distance * factor, 1e-3f, 1e6f);

    /// <summary>Zooms keeping the model point under the cursor fixed (cursor in normalised -1..1 coordinates).</summary>
    public void ZoomAt(float factor, float ndcX, float ndcY, float aspect)
    {
        var before = ViewHeight;
        Zoom(factor);
        var shrink = before - ViewHeight;
        var up = Up;
        var right = Vector3.Normalize(Vector3.Cross(-Backward, up));
        Target += (right * ndcX * aspect + up * ndcY) * shrink / 2;
    }

    /// <summary>Frames a bounding sphere.</summary>
    public void Fit(Vector3 center, float radius)
    {
        Target = center;
        Distance = Math.Max(radius, 1e-3f) / MathF.Sin(FieldOfView / 2) * 1.1f;
    }

    /// <summary>A ray through a viewport point (normalised -1..1 coordinates).</summary>
    public (Vector3 Origin, Vector3 Direction) Ray(float ndcX, float ndcY, float aspect)
    {
        var up = Up;
        var right = Vector3.Normalize(Vector3.Cross(-Backward, up));
        var half = ViewHeight / 2;
        var onTargetPlane = Target + right * ndcX * half * aspect + up * ndcY * half;
        return Orthographic
            ? (onTargetPlane + Backward * Distance, -Backward)
            : (Eye, Vector3.Normalize(onTargetPlane - Eye));
    }
}
