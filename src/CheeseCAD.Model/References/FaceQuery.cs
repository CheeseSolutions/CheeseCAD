using System.Text.Json.Serialization;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.References;

/// <summary>
/// A stored, re-evaluated selection of faces. Queries are built on face names
/// (e.g. "the end cap of extrude f3") and geometric filters, so they keep selecting
/// the intended faces when the model changes.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(NamedFaces), "named")]
[JsonDerivedType(typeof(BodyFaces), "body")]
[JsonDerivedType(typeof(AllFaces), "all")]
[JsonDerivedType(typeof(FilteredFaces), "filter")]
[JsonDerivedType(typeof(FaceUnion), "union")]
[JsonDerivedType(typeof(FaceDifference), "difference")]
public abstract record FaceQuery
{
    public abstract IEnumerable<FaceRef> Resolve(ModelState state);

    public FaceQuery Where(FaceFilter filter) => new FilteredFaces(this, filter);
    public FaceQuery Union(FaceQuery other) => new FaceUnion([this, other]);
    public FaceQuery Except(FaceQuery other) => new FaceDifference(this, other);

    protected static bool MatchesName(IReadOnlySet<string> names, string name) =>
        names.Any(n => n == name || (n.Length > name.Length && n.StartsWith(name, StringComparison.Ordinal) && n[name.Length] == '/'));
}

/// <summary>
/// Faces carrying <see cref="Name"/> or a name below it: <c>f3</c> matches every face
/// made by feature f3, <c>f3/side</c> all its side faces, <c>f3/side/e2</c> the side
/// faces from sketch entity e2.
/// </summary>
public sealed record NamedFaces(string Name) : FaceQuery
{
    public override IEnumerable<FaceRef> Resolve(ModelState state) =>
        state.Bodies.SelectMany(b => Enumerable.Range(0, b.FaceNames.Length)
            .Where(i => MatchesName(b.FaceNames[i], Name))
            .Select(i => new FaceRef(b, i)));
}

public sealed record BodyFaces(string BodyId) : FaceQuery
{
    public override IEnumerable<FaceRef> Resolve(ModelState state)
    {
        var body = state.GetBody(BodyId);
        return Enumerable.Range(0, body.FaceNames.Length).Select(i => new FaceRef(body, i));
    }
}

public sealed record AllFaces : FaceQuery
{
    public override IEnumerable<FaceRef> Resolve(ModelState state) =>
        state.Bodies.SelectMany(b => Enumerable.Range(0, b.FaceNames.Length).Select(i => new FaceRef(b, i)));
}

public sealed record FilteredFaces(FaceQuery Source, FaceFilter Filter) : FaceQuery
{
    public override IEnumerable<FaceRef> Resolve(ModelState state) => Filter.Apply(Source.Resolve(state).ToList());
}

public sealed record FaceUnion(IReadOnlyList<FaceQuery> Items) : FaceQuery
{
    public override IEnumerable<FaceRef> Resolve(ModelState state) => Items.SelectMany(q => q.Resolve(state)).Distinct();
}

public sealed record FaceDifference(FaceQuery Source, FaceQuery Removed) : FaceQuery
{
    public override IEnumerable<FaceRef> Resolve(ModelState state)
    {
        var removed = Removed.Resolve(state).ToHashSet();
        return Source.Resolve(state).Where(f => !removed.Contains(f));
    }
}

// -------------------------------------------------------------------- filters

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(NormalFilter), "normal")]
[JsonDerivedType(typeof(SurfaceFilter), "surface")]
[JsonDerivedType(typeof(ExtremeFaceFilter), "extreme")]
public abstract record FaceFilter
{
    public abstract IEnumerable<FaceRef> Apply(IReadOnlyList<FaceRef> faces);
}

/// <summary>Planar faces whose outward normal points along <see cref="Direction"/>.</summary>
public sealed record NormalFilter(Vec3 Direction) : FaceFilter
{
    public override IEnumerable<FaceRef> Apply(IReadOnlyList<FaceRef> faces)
    {
        var d = Direction.Normalized();
        return faces.Where(f => f.Info.Type == SurfaceType.Plane && Vec3.Dot(f.Info.Normal, d) > 1 - 1e-6);
    }
}

public sealed record SurfaceFilter(SurfaceType Type) : FaceFilter
{
    public override IEnumerable<FaceRef> Apply(IReadOnlyList<FaceRef> faces) => faces.Where(f => f.Info.Type == Type);
}

/// <summary>The faces furthest along <see cref="Direction"/> (by centroid), e.g. "the top face".</summary>
public sealed record ExtremeFaceFilter(Vec3 Direction) : FaceFilter
{
    public override IEnumerable<FaceRef> Apply(IReadOnlyList<FaceRef> faces)
    {
        if (faces.Count == 0)
        {
            return [];
        }
        var d = Direction.Normalized();
        var max = faces.Max(f => Vec3.Dot(f.Info.Center, d));
        return faces.Where(f => Vec3.Dot(f.Info.Center, d) >= max - 1e-6);
    }
}
