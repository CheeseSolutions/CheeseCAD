using System.Text.Json.Serialization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.References;

/// <summary>A reference to a plane: an origin plane, a construction plane, or a planar face.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OriginPlane), "origin")]
[JsonDerivedType(typeof(ConstructionPlaneRef), "construction")]
[JsonDerivedType(typeof(FacePlane), "face")]
public abstract record PlaneRef
{
    public abstract Plane3 Resolve(ModelState state);

    public static PlaneRef XY => new OriginPlane("XY");
    public static PlaneRef XZ => new OriginPlane("XZ");
    public static PlaneRef YZ => new OriginPlane("YZ");
}

public sealed record OriginPlane(string Name) : PlaneRef
{
    public override Plane3 Resolve(ModelState state) => Name switch
    {
        "XY" => Plane3.XY,
        "XZ" => Plane3.XZ,
        "YZ" => Plane3.YZ,
        _ => throw new ModelException($"Unknown origin plane '{Name}'."),
    };
}

public sealed record ConstructionPlaneRef(string FeatureId) : PlaneRef
{
    public override Plane3 Resolve(ModelState state) =>
        state.Planes.TryGetValue(FeatureId, out var plane)
            ? plane
            : throw new ModelException($"Construction plane '{FeatureId}' doesn't exist at this point of the timeline.");
}

/// <summary>
/// The plane of a single planar face. Like Fusion, the sketch origin is the world
/// origin projected onto the face's plane and the X axis is world X projected onto it
/// (world Y if the face is perpendicular to X), so coordinates don't jump when the
/// face changes size.
/// </summary>
public sealed record FacePlane(FaceQuery Face) : PlaneRef
{
    public override Plane3 Resolve(ModelState state)
    {
        var faces = Face.Resolve(state).ToList();
        if (faces.Count != 1)
        {
            throw new ModelException($"Sketch plane must be exactly one face, the reference selects {faces.Count}.");
        }
        var info = faces[0].Info;
        if (info.Type != SurfaceType.Plane)
        {
            throw new ModelException("Sketch plane face is not planar.");
        }
        var x = Vec3.AreParallel(info.Normal, Vec3.UnitX, 1e-3) ? Vec3.UnitY : Vec3.UnitX;
        var origin = info.Normal * Vec3.Dot(info.Center, info.Normal);
        return new Plane3(origin, info.Normal, x);
    }
}

/// <summary>A reference to an axis (point + direction).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OriginAxis), "origin")]
[JsonDerivedType(typeof(SketchLineAxis), "sketchLine")]
[JsonDerivedType(typeof(EdgeAxis), "edge")]
public abstract record AxisRef
{
    public abstract (Vec3 Origin, Vec3 Direction) Resolve(ModelState state);

    public static AxisRef X => new OriginAxis("X");
    public static AxisRef Y => new OriginAxis("Y");
    public static AxisRef Z => new OriginAxis("Z");
}

public sealed record OriginAxis(string Name) : AxisRef
{
    public override (Vec3 Origin, Vec3 Direction) Resolve(ModelState state) => Name switch
    {
        "X" => (Vec3.Zero, Vec3.UnitX),
        "Y" => (Vec3.Zero, Vec3.UnitY),
        "Z" => (Vec3.Zero, Vec3.UnitZ),
        _ => throw new ModelException($"Unknown origin axis '{Name}'."),
    };
}

/// <summary>A line of a sketch (usually construction geometry), from its start to its end.</summary>
public sealed record SketchLineAxis(string SketchId, string EntityId) : AxisRef
{
    public override (Vec3 Origin, Vec3 Direction) Resolve(ModelState state)
    {
        if (!state.Sketches.TryGetValue(SketchId, out var sketch))
        {
            throw new ModelException($"Sketch '{SketchId}' doesn't exist at this point of the timeline.");
        }
        if (!sketch.Curves.TryGetValue(EntityId, out var curve) || curve is not LineCurve line)
        {
            throw new ModelException($"Sketch '{SketchId}' has no line '{EntityId}'.");
        }
        var a = sketch.Plane.ToWorld(line.Start);
        return (a, (sketch.Plane.ToWorld(line.End) - a).Normalized());
    }
}

public sealed record EdgeAxis(EdgeQuery Edge) : AxisRef
{
    public override (Vec3 Origin, Vec3 Direction) Resolve(ModelState state)
    {
        var edges = Edge.Resolve(state).ToList();
        if (edges.Count != 1 || edges[0].Info.Type != CurveType.Line)
        {
            throw new ModelException($"Axis must be exactly one straight edge, the reference selects {edges.Count} edge(s).");
        }
        var info = edges[0].Info;
        return (info.Start, info.Direction.Normalized());
    }
}

/// <summary>
/// Sketch regions to use as a profile: all of them, or those containing the given
/// points (sketch coordinates).
/// </summary>
public sealed record ProfileRef
{
    public required string SketchId { get; init; }

    /// <summary>Points inside the wanted regions; empty selects every region.</summary>
    public IReadOnlyList<Expr2> Points { get; init; } = [];

    public (SketchResult Sketch, IReadOnlyList<SketchRegion> Regions) Resolve(ModelState state, ParameterValues values)
    {
        if (SketchId.Length == 0)
        {
            throw new ModelException("No profile picked yet: click a sketch profile.");
        }
        if (!state.Sketches.TryGetValue(SketchId, out var sketch))
        {
            throw new ModelException($"Sketch '{SketchId}' doesn't exist at this point of the timeline.");
        }
        var regions = sketch.Regions;
        if (regions.Count == 0)
        {
            throw new ModelException($"Sketch '{SketchId}' has no closed profiles.");
        }
        if (Points.Count == 0)
        {
            return (sketch, regions);
        }
        var selected = new List<SketchRegion>();
        foreach (var p in Points)
        {
            var point = values.Point(p);
            var world = sketch.Plane.ToWorld(point);
            var region = regions.FirstOrDefault(r => r.Face.Contains(world))
                ?? throw new ModelException($"No profile of sketch '{SketchId}' contains the point {point}.");
            if (!selected.Contains(region))
            {
                selected.Add(region);
            }
        }
        return (sketch, selected);
    }
}
