using System.Text.Json.Serialization;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model;

/// <summary>
/// One step of a component's timeline. Features are plain data (serialized to the
/// document) plus <see cref="Execute"/>, which turns the model state before the
/// feature into the state after it. New feature types register with
/// <see cref="FeatureRegistry"/>.
/// </summary>
public abstract class Feature
{
    /// <summary>Stable id within the component, e.g. <c>f4</c>. Assigned when added.</summary>
    public string Id { get; set; } = "";

    /// <summary>Display name shown in the timeline, e.g. "Extrude1".</summary>
    public string Name { get; set; } = "";

    /// <summary>Suppressed features are skipped during regeneration.</summary>
    public bool Suppressed { get; set; }

    /// <summary>Human-readable type, e.g. "Extrude".</summary>
    [JsonIgnore]
    public abstract string DisplayType { get; }

    public abstract ModelState Execute(FeatureContext context, ModelState state);

    /// <summary>Anything outside the feature's definition that changes its result (part of the cache key).</summary>
    internal virtual string? CacheContext => null;

    /// <summary>The feature's definition as the cache key sees it (presentation-only data can be left out).</summary>
    internal virtual string CacheJson() => Json(this);

    private protected static string Json(Feature feature) => System.Text.Json.JsonSerializer.Serialize(feature, Serialization.DocumentJson.Options);
}

/// <summary>What a feature gets while executing.</summary>
public sealed class FeatureContext(string featureId, ParameterValues parameters, AttachmentStore? attachments = null)
{
    /// <summary>The document's binary attachments (imported geometry, ...).</summary>
    public AttachmentStore Attachments { get; } = attachments ?? new AttachmentStore();

    private readonly List<string> _warnings = [];

    public string FeatureId { get; } = featureId;

    /// <summary>Problems that don't stop the feature (shown like a yellow feature in Fusion).</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    public void Warn(string message) => _warnings.Add(message);
    public ParameterValues Parameters { get; } = parameters;

    public double Length(Expr e) => Evaluate(e, ValueKind.Length);
    public double Angle(Expr e) => Evaluate(e, ValueKind.Angle);
    public double Scalar(Expr e) => Evaluate(e, ValueKind.Scalar);

    private double Evaluate(Expr e, ValueKind kind)
    {
        try
        {
            return Parameters.Evaluate(e, kind);
        }
        catch (ExpressionException ex)
        {
            throw new ModelException($"'{e.Text}': {ex.Message}");
        }
    }

    /// <summary>A name for faces this feature creates, e.g. <c>f4/end</c>.</summary>
    public string FaceName(string role) => $"{FeatureId}/{role}";
}
