using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;

namespace CheeseCAD.Model.Features;

/// <summary>
/// Geometry made by C# code: the script builds shapes with the kernel
/// (<c>Shape.Box</c>, <c>Shape.Cylinder</c>, <c>Fuse</c>, <c>Transformed</c>, ...) and passes
/// them to <see cref="ScriptGlobals.Add"/>. Its inputs (<c>Length("width", 20)</c>, ...)
/// show in the feature dialog, where they can be set to expressions using the
/// document's parameters.
/// </summary>
public sealed partial class ScriptFeature : Feature, IBodyOperation
{
    public override string DisplayType => "Script";

    public string Code { get; set; } = "";

    /// <summary>Values for the script's inputs (missing ones use the default in the code).</summary>
    public Dictionary<string, Expr> Inputs { get; set; } = [];

    public FeatureOperation Operation { get; set; } = FeatureOperation.NewBody;
    public List<string> Participants { get; set; } = [];

    /// <inheritdoc/>
    public List<string>? ExcludedBodies { get; set; }

    /// <summary>An input the code declares, found by reading the code (not by running it).</summary>
    public sealed record InputDeclaration(string Name, ValueKind Kind, double Default);

    [GeneratedRegex("""\b(Length|Angle|Number|Count)\(\s*"([A-Za-z_][A-Za-z0-9_ ]*)"\s*,\s*(-?[0-9]+(?:\.[0-9]+)?)""")]
    private static partial Regex InputCall();

    public IReadOnlyList<InputDeclaration> DeclaredInputs() =>
    [
        .. InputCall().Matches(Code)
            .Select(m => new InputDeclaration(m.Groups[2].Value, m.Groups[1].Value switch
            {
                "Length" => ValueKind.Length,
                "Angle" => ValueKind.Angle,
                "Count" => ValueKind.Scalar,
                _ => ValueKind.Scalar,
            }, double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)))
            .DistinctBy(d => d.Name),
    ];

    internal override string? CacheContext => $"host={ScriptRuntime.Host is not null};trusted={ScriptRuntime.IsTrusted(Code)}";

    public override ModelState Execute(FeatureContext context, ModelState state)
    {
        if (string.IsNullOrWhiteSpace(Code))
        {
            throw new ModelException("The script is empty.");
        }
        var host = ScriptRuntime.Host ?? throw new ModelException("Scripts can't run here (no script host loaded).");
        if (!ScriptRuntime.IsTrusted(Code))
        {
            throw new ModelException("Scripts in this document are not trusted, so they didn't run. Allow them to build this feature.");
        }
        var globals = new ScriptGlobals(context, state, this);
        host.Run(Code, globals);
        foreach (var warning in globals.Warnings)
        {
            context.Warn(warning);
        }
        if (globals.Output.Count == 0)
        {
            throw new ModelException("The script added no shapes (call Add(shape)).");
        }

        if (Operation == FeatureOperation.NewBody)
        {
            for (var i = 0; i < globals.Output.Count; i++)
            {
                var shape = globals.Output[i];
                state = state.AddBody(globals.Output.Count == 1 ? context.FeatureId : $"{context.FeatureId}.{i + 1}", shape, Names(context, shape, i));
            }
            return state;
        }
        var tool = globals.Output.Count == 1 ? globals.Output[0] : globals.Output.Skip(1).Aggregate(globals.Output[0], (a, b) => a.Fuse(b));
        return SolidOperation.Apply(context, state, tool, Names(context, tool, 0), this);
    }

    private static ImmutableArray<ImmutableHashSet<string>> Names(FeatureContext context, Shape shape, int output) =>
    [
        .. shape.Faces().Select((_, f) => ImmutableHashSet.Create(StringComparer.Ordinal, context.FeatureId, context.FaceName($"out{output + 1}/face{f + 1}"))),
    ];
}

/// <summary>What a script sees (its globals): inputs, the model so far, and where shapes go.</summary>
public sealed class ScriptGlobals
{
    private readonly FeatureContext _context;
    private readonly ModelState _state;
    private readonly ScriptFeature _feature;

    internal ScriptGlobals(FeatureContext context, ModelState state, ScriptFeature feature)
    {
        _context = context;
        _state = state;
        _feature = feature;
    }

    internal List<Shape> Output { get; } = [];
    internal List<string> Warnings { get; } = [];

    /// <summary>A length input in mm (shown in the feature dialog; <paramref name="defaultValue"/> until set there).</summary>
    public double Length(string name, double defaultValue) => Input(name, defaultValue, ValueKind.Length);

    /// <summary>An angle input, returned in radians (the default is in degrees).</summary>
    public double Angle(string name, double defaultDegrees) => Input(name, defaultDegrees * Math.PI / 180, ValueKind.Angle);

    /// <summary>A plain number input (counts, ratios).</summary>
    public double Number(string name, double defaultValue) => Input(name, defaultValue, ValueKind.Scalar);

    /// <summary>A whole-number input, e.g. a count.</summary>
    public int Count(string name, int defaultValue) => (int)Math.Round(Number(name, defaultValue));

    private double Input(string name, double defaultValue, ValueKind kind) =>
        _feature.Inputs.TryGetValue(name, out var expr) ? _context.Parameters.Evaluate(expr, kind) : defaultValue;

    /// <summary>Ids of the bodies built so far.</summary>
    public IReadOnlyList<string> Bodies => [.. _state.Bodies.Select(b => b.Id)];

    /// <summary>A body built by an earlier feature (e.g. to measure it, or to copy and change it).</summary>
    public Shape Body(string id) => _state.GetBody(id).Shape;

    /// <summary>Adds a shape to the result (a body, or a tool for Join/Cut/Intersect).</summary>
    public void Add(Shape shape) => Output.Add(shape);

    /// <summary>Shows a warning on the feature (yellow in the timeline).</summary>
    public void Warn(string message) => Warnings.Add(message);

    /// <summary>Degrees to radians.</summary>
    public static double Deg(double degrees) => degrees * Math.PI / 180;

    /// <summary>A point or direction.</summary>
    public static Vec3 V(double x, double y, double z) => new(x, y, z);
}

/// <summary>Compiles and runs script code (implemented with Roslyn in CheeseCAD.Scripting).</summary>
public interface IScriptHost
{
    /// <summary>Runs <paramref name="code"/> with <paramref name="globals"/>; throws <see cref="ModelException"/> on errors.</summary>
    void Run(string code, ScriptGlobals globals);
}

/// <summary>
/// The process-wide script host and trust policy. Scripts are C# with full access to the
/// machine, so code from a document only runs once trusted (see <see cref="Trust"/>).
/// </summary>
public static class ScriptRuntime
{
    private static readonly HashSet<string> TrustedCode = new(StringComparer.Ordinal);
    private static readonly Lock Gate = new();

    public static IScriptHost? Host { get; set; }

    /// <summary>Run every script without asking (code written by the program's own user, e.g. the scripting API).</summary>
    public static bool TrustAll { get; set; }

    public static string Hash(string code) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code)));

    public static bool IsTrusted(string code)
    {
        lock (Gate)
        {
            return TrustAll || TrustedCode.Contains(Hash(code));
        }
    }

    /// <summary>Allows this exact code to run.</summary>
    public static void Trust(string code)
    {
        lock (Gate)
        {
            TrustedCode.Add(Hash(code));
        }
    }

    public static void TrustHashes(IEnumerable<string> hashes)
    {
        lock (Gate)
        {
            TrustedCode.UnionWith(hashes);
        }
    }

    /// <summary>The scripts of a document that aren't trusted yet.</summary>
    public static IReadOnlyList<ScriptFeature> Untrusted(Document document) =>
        [.. document.Root.Features.OfType<ScriptFeature>().Where(s => !string.IsNullOrWhiteSpace(s.Code) && !IsTrusted(s.Code))];
}
