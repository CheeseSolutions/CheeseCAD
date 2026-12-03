using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Api;

/// <summary>How a new solid combines with existing bodies.</summary>
public enum Operation
{
    /// <summary>Create a separate body.</summary>
    NewBody,
    /// <summary>Add material to the bodies it touches.</summary>
    Join,
    /// <summary>Remove material from the bodies it touches.</summary>
    Cut,
    /// <summary>Keep only the overlap with the bodies it touches.</summary>
    Intersect,
}

/// <summary>World directions for face/edge filters.</summary>
public static class Direction
{
    public static Vec3 X => Vec3.UnitX;
    public static Vec3 Y => Vec3.UnitY;
    public static Vec3 Z => Vec3.UnitZ;
    public static Vec3 NegX => -Vec3.UnitX;
    public static Vec3 NegY => -Vec3.UnitY;
    public static Vec3 NegZ => -Vec3.UnitZ;
}

internal static class OperationExtensions
{
    public static FeatureOperation ToModel(this Operation operation) => operation switch
    {
        Operation.Join => FeatureOperation.Join,
        Operation.Cut => FeatureOperation.Cut,
        Operation.Intersect => FeatureOperation.Intersect,
        _ => FeatureOperation.NewBody,
    };
}
