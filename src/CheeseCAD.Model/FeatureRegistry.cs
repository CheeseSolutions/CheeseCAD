using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using CheeseCAD.Model.Features;

namespace CheeseCAD.Model;

/// <summary>
/// Maps feature types to their stable document type ids (e.g. <c>cheese.extrude</c>).
/// Built-in features register here the same way plugin features will.
/// </summary>
public static class FeatureRegistry
{
    private static readonly Dictionary<string, Type> ById = new(StringComparer.Ordinal);
    private static readonly Dictionary<Type, string> ByType = [];
    private static readonly Lock Gate = new();

    static FeatureRegistry()
    {
        Register<SketchFeature>("cheese.sketch");
        Register<ExtrudeFeature>("cheese.extrude");
        Register<RevolveFeature>("cheese.revolve");
        Register<FilletFeature>("cheese.fillet");
        Register<ChamferFeature>("cheese.chamfer");
        Register<ShellFeature>("cheese.shell");
        Register<CombineFeature>("cheese.combine");
        Register<OffsetPlaneFeature>("cheese.offsetPlane");
        Register<HoleFeature>("cheese.hole");
        Register<PatternFeature>("cheese.pattern");
        Register<MirrorFeature>("cheese.mirror");
        Register<ImportFeature>("cheese.import");
        Register<ScriptFeature>("cheese.script");
    }

    public static void Register<T>(string typeId) where T : Feature
    {
        lock (Gate)
        {
            if (ById.TryGetValue(typeId, out var existing) && existing != typeof(T))
            {
                throw new InvalidOperationException($"Feature type id '{typeId}' is already used by {existing.Name}.");
            }
            ById[typeId] = typeof(T);
            ByType[typeof(T)] = typeId;
            Serialization.DocumentJson.Invalidate();
        }
    }

    public static string TypeIdOf(Feature feature) =>
        ByType.TryGetValue(feature.GetType(), out var id) ? id : throw new InvalidOperationException($"Feature type {feature.GetType().Name} is not registered.");

    internal static void Configure(JsonTypeInfo info)
    {
        if (info.Type != typeof(Feature))
        {
            return;
        }
        lock (Gate)
        {
            info.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = "type" };
            foreach (var (id, type) in ById)
            {
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(type, id));
            }
        }
    }

    /// <summary>All parameter names a feature's expressions read (found by walking its properties).</summary>
    internal static IReadOnlySet<string> Dependencies(Feature feature)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Walk(feature, names, seen, depth: 0);
        return names;
    }

    private static void Walk(object? value, HashSet<string> names, HashSet<object> seen, int depth)
    {
        switch (value)
        {
            case null:
            case string:
                return;
            case Expressions.Expr e:
                names.UnionWith(e.Dependencies);
                return;
            case Expressions.Expr2 p:
                names.UnionWith(p.Dependencies);
                return;
        }
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || depth > 32 || (!type.IsValueType && !seen.Add(value)))
        {
            return;
        }
        if (value is System.Collections.IEnumerable items)
        {
            foreach (var item in items)
            {
                Walk(item, names, seen, depth + 1);
            }
            return;
        }
        if (type.Namespace?.StartsWith("CheeseCAD", StringComparison.Ordinal) != true)
        {
            return;
        }
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length == 0 && property.CanRead)
            {
                Walk(property.GetValue(value), names, seen, depth + 1);
            }
        }
    }
}
