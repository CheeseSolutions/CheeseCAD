using System.Text.Json.Serialization;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Model;

/// <summary>
/// A component: its own feature timeline and the bodies it produces. A document has
/// a root component; assemblies (later) add child components and occurrences.
/// </summary>
public sealed class Component
{
    public string Id { get; set; } = "root";
    public string Name { get; set; } = "Root";

    /// <summary>Names the user gave bodies (body id → name); others keep their default "BodyN".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? BodyNames { get; set; }

    /// <summary>The timeline, in order.</summary>
    public List<Feature> Features { get; set; } = [];

    /// <summary>
    /// The roll-back marker: features from this index on aren't built, and new ones are
    /// inserted here. Null means the end of the timeline.
    /// </summary>
    public int? Marker { get; set; }

    /// <summary>Number of features that are built (those before the marker).</summary>
    [JsonIgnore]
    public int ActiveCount => Math.Clamp(Marker ?? Features.Count, 0, Features.Count);

    /// <summary>Adds a feature at the marker (the end unless rolled back), assigning its id and default name.</summary>
    public T Add<T>(T feature) where T : Feature
    {
        feature.Id = NewFeatureId();
        if (string.IsNullOrEmpty(feature.Name))
        {
            var number = Features.Count(f => f.DisplayType == feature.DisplayType) + 1;
            feature.Name = $"{feature.DisplayType}{number}";
        }
        if (Marker is { } marker && marker < Features.Count)
        {
            Features.Insert(Math.Max(marker, 0), feature);
            Marker = marker + 1;
        }
        else
        {
            Features.Add(feature);
        }
        return feature;
    }

    private static readonly string ExcludedBodiesKey = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(nameof(IBodyOperation.ExcludedBodies));

    /// <summary>Ids of the other features a feature refers to (its sketches, bodies, faces, planes, ...).</summary>
    public IReadOnlySet<string> References(Feature feature)
    {
        var ids = Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        void Walk(System.Text.Json.Nodes.JsonNode? node)
        {
            switch (node)
            {
                case System.Text.Json.Nodes.JsonObject o:
                    foreach (var (key, child) in o)
                    {
                        // Leaving a body out doesn't need it to exist.
                        if (key != ExcludedBodiesKey)
                        {
                            Walk(child);
                        }
                    }
                    break;
                case System.Text.Json.Nodes.JsonArray a:
                    foreach (var child in a)
                    {
                        Walk(child);
                    }
                    break;
                case System.Text.Json.Nodes.JsonValue v when v.TryGetValue<string>(out var text):
                    // "f3", "f3/side/e2" (face names), "f5.f2.1" (pattern copies).
                    var end = text.IndexOfAny(['/', '.']);
                    var head = end < 0 ? text : text[..end];
                    if (head != feature.Id && ids.Contains(head))
                    {
                        found.Add(head);
                    }
                    break;
            }
        }
        Walk(System.Text.Json.JsonSerializer.SerializeToNode(feature, Serialization.DocumentJson.Options));
        return found;
    }

    /// <summary>
    /// Moves a feature to another timeline position. Refused if it would come before a
    /// feature it uses, or after one that uses it.
    /// </summary>
    public void Move(string id, int index)
    {
        var from = Features.FindIndex(f => f.Id == id);
        if (from < 0)
        {
            throw new ModelException($"No feature '{id}'.");
        }
        index = Math.Clamp(index, 0, Features.Count - 1);
        if (index == from)
        {
            return;
        }
        var feature = Features[from];
        var uses = References(feature);
        var (lo, hi) = index < from ? (index, from - 1) : (from + 1, index);
        for (var i = lo; i <= hi; i++)
        {
            var other = Features[i];
            if (index < from && uses.Contains(other.Id))
            {
                throw new ModelException($"{feature.Name} uses {other.Name}, so it can't move before it.");
            }
            if (index > from && References(other).Contains(id))
            {
                throw new ModelException($"{other.Name} uses {feature.Name}, so {feature.Name} can't move after it.");
            }
        }
        var active = ActiveCount;
        Features.RemoveAt(from);
        Features.Insert(index, feature);
        // Keep the marker after the same features.
        if (Marker is not null)
        {
            if (from < active && index >= active)
            {
                Marker = active - 1;
            }
            else if (from >= active && index < active)
            {
                Marker = active + 1;
            }
        }
    }

    public Feature? Find(string id) => Features.FirstOrDefault(f => f.Id == id);

    /// <summary>Ids are never reused, even after deleting features, so references can't silently retarget.</summary>
    [JsonInclude]
    internal int NextFeatureNumber { get; set; } = 1;

    private string NewFeatureId()
    {
        string id;
        do
        {
            id = $"f{NextFeatureNumber++}";
        }
        while (Features.Any(f => f.Id == id));
        return id;
    }
}
