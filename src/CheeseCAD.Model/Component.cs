using System.Text.Json.Serialization;

namespace CheeseCAD.Model;

/// <summary>
/// A component: its own feature timeline and the bodies it produces. A document has
/// a root component; assemblies (later) add child components and occurrences.
/// </summary>
public sealed class Component
{
    public string Id { get; set; } = "root";
    public string Name { get; set; } = "Root";

    /// <summary>The timeline, in order.</summary>
    public List<Feature> Features { get; set; } = [];

    /// <summary>Adds a feature at the end of the timeline, assigning its id and default name.</summary>
    public T Add<T>(T feature) where T : Feature
    {
        feature.Id = NewFeatureId();
        if (string.IsNullOrEmpty(feature.Name))
        {
            var number = Features.Count(f => f.DisplayType == feature.DisplayType) + 1;
            feature.Name = $"{feature.DisplayType}{number}";
        }
        Features.Add(feature);
        return feature;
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
