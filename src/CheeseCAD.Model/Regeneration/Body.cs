using System.Collections.Immutable;
using CheeseCAD.Kernel;

namespace CheeseCAD.Model.Regeneration;

/// <summary>
/// A solid body as it exists after some feature. Every face carries a set of names
/// such as <c>f3/end</c> or <c>f3/side/e2</c>, assigned by the feature that created it
/// and carried through later operations via the kernel's face history. References
/// (fillet edges, shell faces, sketch planes) resolve against these names, not
/// against face indices, so they survive edits upstream.
/// </summary>
public sealed class Body
{
    private IReadOnlyList<FaceInfo>? _faces;
    private IReadOnlyList<EdgeInfo>? _edges;

    public Body(string id, string name, Shape shape, ImmutableArray<ImmutableHashSet<string>> faceNames)
    {
        Id = id;
        Name = name;
        Shape = shape;
        FaceNames = faceNames;
    }

    /// <summary>Stable id: the id of the feature that created the body.</summary>
    public string Id { get; }
    public string Name { get; }
    public Shape Shape { get; }

    /// <summary>Names per face index.</summary>
    public ImmutableArray<ImmutableHashSet<string>> FaceNames { get; }

    public IReadOnlyList<FaceInfo> Faces => _faces ??= Shape.Faces();
    public IReadOnlyList<EdgeInfo> Edges => _edges ??= Shape.Edges();

    public Body With(Shape shape, ImmutableArray<ImmutableHashSet<string>> faceNames) => new(Id, Name, shape, faceNames);

    /// <summary>The same body under another name.</summary>
    public Body Renamed(string name) => new(Id, name, Shape, FaceNames) { _faces = _faces, _edges = _edges };

    /// <summary>
    /// Names for the faces of an operation's result: each result face inherits the
    /// names of every argument face that became it, plus names the feature assigns
    /// (<paramref name="extra"/>). Faces left without any name get <c>{featureId}/new</c>.
    /// </summary>
    /// <param name="result">The operation result.</param>
    /// <param name="argumentNames">Face names of each history argument (null for unnamed arguments such as raw profiles).</param>
    /// <param name="featureId">The feature performing the operation.</param>
    /// <param name="extra">Additional names per result face index.</param>
    public static ImmutableArray<ImmutableHashSet<string>> NameFaces(
        OperationResult result,
        IReadOnlyList<ImmutableArray<ImmutableHashSet<string>>?> argumentNames,
        string featureId,
        IReadOnlyDictionary<int, IEnumerable<string>>? extra = null,
        string fallbackRole = "new")
    {
        var count = result.Shape.Count(TopologyKind.Face);
        var names = new HashSet<string>[count];
        for (var i = 0; i < count; i++)
        {
            names[i] = new HashSet<string>(StringComparer.Ordinal);
        }

        var history = result.History;
        for (var argument = 0; argument < argumentNames.Count && argument < history.ArgumentCount; argument++)
        {
            if (argumentNames[argument] is not { } sourceNames)
            {
                continue;
            }
            for (var face = 0; face < history.FaceCount(argument) && face < sourceNames.Length; face++)
            {
                foreach (var image in history.FaceImages(argument, face))
                {
                    names[image].UnionWith(sourceNames[face]);
                }
            }
        }
        if (extra is not null)
        {
            foreach (var (face, faceNames) in extra)
            {
                names[face].UnionWith(faceNames);
            }
        }
        for (var i = 0; i < count; i++)
        {
            if (names[i].Count == 0)
            {
                names[i].Add($"{featureId}/{fallbackRole}");
            }
        }
        return [.. names.Select(n => n.ToImmutableHashSet(StringComparer.Ordinal))];
    }

    public override string ToString() => $"{Name} ({Id})";
}
