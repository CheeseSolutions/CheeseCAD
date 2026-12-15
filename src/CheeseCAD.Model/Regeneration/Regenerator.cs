using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Serialization;

namespace CheeseCAD.Model.Regeneration;

public enum FeatureState
{
    Ok,
    /// <summary>Ran, but with a problem worth showing (see the message).</summary>
    Warning,
    Error,
    Suppressed,
}

/// <summary>Outcome of one feature in a regeneration.</summary>
public sealed record FeatureStatus(string FeatureId, string Name, FeatureState State, string? Message, TimeSpan Duration, bool FromCache);

/// <summary>Outcome of regenerating a component.</summary>
public sealed record RegenResult(ModelState State, IReadOnlyList<FeatureStatus> Features)
{
    public IEnumerable<FeatureStatus> Errors => Features.Where(f => f.State == FeatureState.Error);
    public bool HasErrors => Errors.Any();

    /// <summary>The model state after the feature with id the feature.</summary>
    internal IReadOnlyDictionary<string, ModelState> StatesAfter { get; init; } = new Dictionary<string, ModelState>();

    public ModelState StateAfter(string featureId) =>
        StatesAfter.TryGetValue(featureId, out var s) ? s : throw new ArgumentException($"No feature '{featureId}'.", nameof(featureId));
}

/// <summary>
/// Runs a component's timeline. Each feature's result is cached under a key made of
/// the previous feature's key, the feature's serialized definition and the values of
/// the parameters it reads, so an edit re-runs only the features from the first
/// affected one onwards. A failing feature is reported and skipped (the model passes
/// through unchanged), like a red feature in Fusion's timeline.
/// </summary>
public sealed class Regenerator
{
    private sealed record CacheEntry(string Key, ModelState After, FeatureStatus Status);

    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    public RegenResult Run(Component component, ParameterValues parameters, int? stopBefore = null, AttachmentStore? attachments = null)
    {
        var state = ModelState.Empty;
        var key = "root";
        var statuses = new List<FeatureStatus>();
        var after = new Dictionary<string, ModelState>(StringComparer.Ordinal);
        var live = new HashSet<string>(StringComparer.Ordinal);
        var features = component.Features;
        var end = Math.Min(stopBefore ?? features.Count, features.Count);

        for (var i = 0; i < end; i++)
        {
            var feature = features[i];
            live.Add(feature.Id);
            key = CacheKey(key, feature, parameters);

            if (_cache.TryGetValue(feature.Id, out var cached) && cached.Key == key)
            {
                state = cached.After;
                statuses.Add(cached.Status with { FromCache = true, Duration = TimeSpan.Zero });
                after[feature.Id] = state;
                continue;
            }

            FeatureStatus status;
            var watch = Stopwatch.StartNew();
            if (feature.Suppressed)
            {
                status = new FeatureStatus(feature.Id, feature.Name, FeatureState.Suppressed, null, TimeSpan.Zero, false);
            }
            else
            {
                try
                {
                    var context = new FeatureContext(feature.Id, parameters, attachments);
                    var result = feature.Execute(context, state);
                    CheckBodies(context, feature, state, result);
                    state = result;
                    status = context.Warnings.Count == 0
                        ? new FeatureStatus(feature.Id, feature.Name, FeatureState.Ok, null, watch.Elapsed, false)
                        : new FeatureStatus(feature.Id, feature.Name, FeatureState.Warning, string.Join(" ", context.Warnings), watch.Elapsed, false);
                }
                catch (Exception e) when (e is ModelException or KernelException or Expressions.ExpressionException or Sketch.SolverException)
                {
                    status = new FeatureStatus(feature.Id, feature.Name, FeatureState.Error, Describe(feature, e), watch.Elapsed, false);
                }
            }
            _cache[feature.Id] = new CacheEntry(key, state, status);
            statuses.Add(status);
            after[feature.Id] = state;
        }

        // Forget features that were deleted.
        foreach (var stale in _cache.Keys.Where(id => !live.Contains(id) && component.Find(id) is null).ToList())
        {
            _cache.Remove(stale);
        }
        // Names the user gave bodies (not part of any feature, so renaming never rebuilds).
        if (component.BodyNames is { Count: > 0 } names)
        {
            state = state with { Bodies = [.. state.Bodies.Select(b => names.TryGetValue(b.Id, out var name) ? b.Renamed(name) : b)] };
        }
        return new RegenResult(state, statuses) { StatesAfter = after };
    }

    /// <summary>
    /// The kernel can report success and still return a broken solid. One without a sensible volume fails the feature;
    /// one with bad geometry is kept (it often still works) but reported.
    /// </summary>
    private static void CheckBodies(FeatureContext context, Feature feature, ModelState before, ModelState after)
    {
        foreach (var body in after.Bodies)
        {
            var old = before.FindBody(body.Id)?.Shape;
            if (ReferenceEquals(old, body.Shape))
            {
                continue;
            }
            // An imported body may be an open surface to begin with; that isn't the feature's doing.
            if (!HasVolume(body.Shape) && feature is not ImportFeature && (old is null || HasVolume(old)))
            {
                throw new ModelException($"{feature.DisplayType} doesn't give a solid body here. Try a different size or selection.");
            }
            if (!body.Shape.IsValid && old?.IsValid != false)
            {
                context.Warn($"{feature.DisplayType} left broken geometry on {body.Name}: later features or an export may fail. Try a different size or selection.");
            }
        }
    }

    // Raw kernel errors ("Standard_Failure: Courbes non jointives") mean nothing to a user.
    private static string Describe(Feature feature, Exception e) => e is KernelException && e.Message.StartsWith("Standard_", StringComparison.Ordinal)
        ? $"{feature.DisplayType} can't be made here. Try a different size or selection."
        : e.Message;

    private static bool HasVolume(Shape shape)
    {
        var (volume, size) = (shape.Volume, shape.Bounds.Size);
        // An inside-out solid fills all of space: the kernel's "infinite" is 1e100.
        return size.Length < 1e7 && volume > 1e-9 && volume <= size.X * size.Y * size.Z * 1.001;
    }

    private static string CacheKey(string previous, Feature feature, ParameterValues parameters)
    {
        var text = new StringBuilder(previous).Append('\n');
        text.Append(feature.CacheJson()).Append('\n');
        text.Append(feature.CacheContext).Append('\n');
        foreach (var name in FeatureRegistry.Dependencies(feature).Order(StringComparer.Ordinal))
        {
            var value = parameters.All.TryGetValue(name, out var q) ? q.ToString() + q.Value.ToString("R", CultureInfo.InvariantCulture) : "?";
            text.Append(name).Append('=').Append(value).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
