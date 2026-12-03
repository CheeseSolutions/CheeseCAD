using CheeseCAD.Model;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Api;

/// <summary>A feature in the timeline.</summary>
public class FeatureRef
{
    internal FeatureRef(Feature feature) => Feature = feature;

    public Feature Feature { get; }
    public string Id => Feature.Id;

    /// <summary>Every face this feature created.</summary>
    public Faces Faces => Faces.Named(Id);

    /// <summary>Faces this feature created with the given role (e.g. "fillet").</summary>
    public Faces FacesWithRole(string role) => Faces.Named($"{Id}/{role}");

    public override string ToString() => $"{Feature.Name} ({Id})";
}

/// <summary>An extrusion or revolution: its caps and side faces can be referenced.</summary>
public sealed class Sweep : FeatureRef
{
    internal Sweep(Feature feature) : base(feature) { }

    /// <summary>The cap on the sketch side.</summary>
    public Faces StartFaces => FacesWithRole("start");

    /// <summary>The far cap.</summary>
    public Faces EndFaces => FacesWithRole("end");

    /// <summary>All side walls.</summary>
    public Faces SideFaces => FacesWithRole("side");

    /// <summary>Side walls swept from one sketch curve.</summary>
    public Faces SideFacesOf(SketchCurveRef curve) => FacesWithRole($"side/{curve.EntityId}");

    /// <summary>The body this feature created (when its operation is <see cref="Operation.NewBody"/>).</summary>
    public Body Body => new(Id);
}

/// <summary>Imported geometry.</summary>
public sealed class Imported : FeatureRef
{
    internal Imported(Feature feature) : base(feature) { }

    /// <summary>The body, when the file held one solid.</summary>
    public Body Body => new(Id);

    /// <summary>The n-th solid (from 1), when the file held several.</summary>
    public Body Solid(int n) => new($"{Id}.{n}");
}

/// <summary>A body, identified by the feature that created it.</summary>
public sealed record Body(string Id)
{
    public Faces Faces => new(new Model.References.BodyFaces(Id));
    public Edges Edges => new(new Model.References.BodyEdges(Id));
}

/// <summary>A construction plane feature, usable wherever a <see cref="Plane"/> is.</summary>
public sealed class ConstructionPlane : FeatureRef
{
    internal ConstructionPlane(Feature feature) : base(feature) { }

    public static implicit operator Plane(ConstructionPlane plane) => new(new Model.References.ConstructionPlaneRef(plane.Id));
}
