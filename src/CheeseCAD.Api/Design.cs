using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Export;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.References;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;
using CheeseCAD.Scripting;

namespace CheeseCAD.Api;

/// <summary>
/// The scripting entry point: builds a parametric design as a Fusion-style timeline.
/// Every call appends a feature to the same document the CheeseCAD app edits, so a
/// script's result can be opened, tweaked and re-exported without the script.
/// </summary>
/// <example>
/// <code>
/// var d = new Design();
/// var size = d.Parameter("size", 20.Mm());
/// var sketch = d.Sketch(Plane.XY, s => s.CenterRectangle(0, 0, size, size));
/// var cube = d.Extrude(sketch, size);
/// d.Fillet(cube.EndFaces.Edges, 2);
/// d.Export("cube.3mf");
/// </code>
/// </example>
public sealed class Design
{
    public Design() : this(new Document()) { }

    public Design(Document document)
    {
        Document = document;
        RoslynScriptHost.Install();
    }

    /// <summary>Opens a saved design to inspect or extend it.</summary>
    public static Design Open(string path) => new(Document.Load(path));

    /// <summary>The underlying document (parameters, timeline).</summary>
    public Document Document { get; }

    private Component Root => Document.Root;

    // ---------------------------------------------------------------- parameters

    /// <summary>
    /// Defines (or redefines) a user parameter and returns it as an expression to use in
    /// dimensions: <c>var wall = d.Parameter("wall", 2.Mm());</c>. Parameters show up in
    /// the app's parameter table and can be overridden from the command line.
    /// </summary>
    public Expr Parameter(string name, Expr value, string? comment = null)
    {
        Document.SetParameter(name, value, comment);
        return new Expr(name);
    }

    // ---------------------------------------------------------------- sketches and planes

    /// <summary>Starts a sketch on <paramref name="plane"/> and lets <paramref name="draw"/> fill it.</summary>
    public Sketch Sketch(Plane plane, Action<Sketch>? draw = null)
    {
        var sketch = new Sketch(Root.Add(new SketchFeature { Plane = plane.Reference }));
        draw?.Invoke(sketch);
        return sketch;
    }

    /// <summary>A construction plane offset along the normal of <paramref name="basePlane"/>.</summary>
    public ConstructionPlane OffsetPlane(Plane basePlane, Expr offset) =>
        new(Root.Add(new OffsetPlaneFeature { Base = basePlane.Reference, Offset = offset }));

    // ---------------------------------------------------------------- solids

    /// <summary>Extrudes a profile along the sketch normal (a negative distance goes the other way).</summary>
    /// <param name="profile">A sketch (all its regions) or <see cref="Api.Sketch.ProfileAt"/>.</param>
    /// <param name="distance">Length; the total length when <paramref name="symmetric"/>.</param>
    /// <param name="operation">New body, or join/cut/intersect existing bodies.</param>
    /// <param name="symmetric">Extend equally to both sides of the sketch plane.</param>
    /// <param name="startOffset">Start this far from the sketch plane.</param>
    /// <param name="participants">Bodies to join/cut/intersect; default: every body it touches.</param>
    public Sweep Extrude(Profile profile, Expr distance, Operation operation = Operation.NewBody,
        bool symmetric = false, Expr? startOffset = null, params Body[] participants) =>
        new(Root.Add(new ExtrudeFeature
        {
            Profile = profile.Reference,
            Distance = distance,
            Operation = operation.ToModel(),
            Symmetric = symmetric,
            StartOffset = startOffset ?? 0,
            Participants = [.. participants.Select(b => b.Id)],
        }));

    /// <summary>Extrudes through every body (for through-holes and cutouts).</summary>
    /// <param name="profile">Profile to extrude.</param>
    /// <param name="operation">Usually <see cref="Api.Operation.Cut"/>.</param>
    /// <param name="flip">Go against the sketch normal.</param>
    /// <param name="bothSides">Go through in both directions.</param>
    public Sweep ExtrudeThroughAll(Profile profile, Operation operation = Operation.Cut, bool flip = false, bool bothSides = false) =>
        new(Root.Add(new ExtrudeFeature
        {
            Profile = profile.Reference,
            Extent = ExtentKind.ThroughAll,
            Operation = operation.ToModel(),
            Flip = flip,
            Symmetric = bothSides,
        }));

    /// <summary>Revolves a profile around an axis (default: full turn).</summary>
    public Sweep Revolve(Profile profile, Axis axis, Expr? angle = null, Operation operation = Operation.NewBody,
        bool symmetric = false) =>
        new(Root.Add(new RevolveFeature
        {
            Profile = profile.Reference,
            Axis = axis.Reference,
            Angle = angle ?? "360 deg",
            Operation = operation.ToModel(),
            Symmetric = symmetric,
        }));

    /// <summary>Rounds edges.</summary>
    public FeatureRef Fillet(Edges edges, Expr radius) =>
        new(Root.Add(new FilletFeature { Edges = edges.Query, Radius = radius }));

    /// <summary>Bevels edges.</summary>
    public FeatureRef Chamfer(Edges edges, Expr distance) =>
        new(Root.Add(new ChamferFeature { Edges = edges.Query, Distance = distance }));

    /// <summary>Hollows a body, removing <paramref name="openFaces"/>; walls are <paramref name="thickness"/> thick, measured inwards.</summary>
    public FeatureRef Shell(Faces openFaces, Expr thickness) =>
        new(Root.Add(new ShellFeature { OpenFaces = openFaces.Query, Thickness = thickness }));

    /// <summary>Joins, cuts or intersects <paramref name="target"/> with <paramref name="tools"/>.</summary>
    public FeatureRef Combine(Body target, Operation operation, params Body[] tools) =>
        new(Root.Add(new CombineFeature { Target = target.Id, Tools = [.. tools.Select(t => t.Id)], Operation = operation.ToModel() }));

    /// <summary>
    /// Drills holes at the sketch's points (all of them, or <paramref name="points"/>), into
    /// the material. <paramref name="preset"/> names a <see cref="HolePresets"/> entry,
    /// e.g. "M3 clearance", "M3 socket head counterbore", "M3 heat-set insert".
    /// </summary>
    public FeatureRef Hole(Sketch sketch, string preset, Expr? depth = null, bool throughAll = false,
        IEnumerable<SketchPointRef>? points = null, bool flip = false)
    {
        var hole = new HoleFeature
        {
            SketchId = sketch.Id,
            Points = points is null ? [] : [.. points.Select(p => p.Reference)],
            Flip = flip,
            Extent = throughAll ? ExtentKind.ThroughAll : ExtentKind.Distance,
        };
        var match = HolePresets.All.FirstOrDefault(p => string.Equals(p.Name, preset, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown hole preset '{preset}'. Known: {string.Join(", ", HolePresets.All.Select(p => p.Name))}.", nameof(preset));
        HolePresets.Apply(hole, match);
        if (depth is { } d)
        {
            hole.Depth = d;
        }
        return new(Root.Add(hole));
    }

    /// <summary>Repeats bodies <paramref name="count"/> times (original included), <paramref name="spacing"/> apart along <paramref name="direction"/>.</summary>
    public FeatureRef LinearPattern(Axis direction, Expr count, Expr spacing, bool join = true, params Body[] bodies) =>
        new(Root.Add(new PatternFeature { Bodies = [.. bodies.Select(b => b.Id)], Axis = direction.Reference, Count = count, Spacing = spacing, Join = join }));

    /// <summary>Repeats bodies around an axis: <paramref name="count"/> instances over <paramref name="angle"/> (default: evenly around a full turn).</summary>
    public FeatureRef CircularPattern(Axis axis, Expr count, Expr? angle = null, bool join = true, params Body[] bodies) =>
        new(Root.Add(new PatternFeature
        {
            Bodies = [.. bodies.Select(b => b.Id)],
            Kind = PatternKind.Circular,
            Axis = axis.Reference,
            Count = count,
            Angle = angle ?? "360 deg",
            Join = join,
        }));

    /// <summary>Mirrors bodies across a plane, joined to the original unless <paramref name="join"/> is false.</summary>
    public FeatureRef Mirror(Plane plane, bool join = true, params Body[] bodies) =>
        new(Root.Add(new MirrorFeature { Bodies = [.. bodies.Select(b => b.Id)], Plane = plane.Reference, Join = join }));

    /// <summary>
    /// Imports a STEP or BREP file. The geometry is copied into the design, so the file
    /// isn't needed afterwards. A single solid is <see cref="Imported.Body"/>; several
    /// become bodies <c>{id}.1</c>, <c>{id}.2</c>, ...
    /// </summary>
    public Imported Import(string path, Expr? x = null, Expr? y = null, Expr? z = null)
    {
        var feature = ImportFeature.FromFile(Document, path);
        feature.OffsetX = x ?? 0;
        feature.OffsetY = y ?? 0;
        feature.OffsetZ = z ?? 0;
        return new(Root.Add(feature));
    }

    /// <summary>
    /// A script feature: C# code that builds shapes and passes them to <c>Add(...)</c>.
    /// Inputs declared in the code (<c>Length("width", 20)</c>) can be set with
    /// <paramref name="inputs"/>, e.g. <c>new() { ["width"] = "pcb_w + 4 mm" }</c>, and edited
    /// later in the app. Code added here is trusted (you wrote it).
    /// </summary>
    public FeatureRef Script(string code, Operation operation = Operation.NewBody, Dictionary<string, Expr>? inputs = null)
    {
        RoslynScriptHost.Install();
        ScriptRuntime.Trust(code);
        return new(Root.Add(new ScriptFeature { Code = code, Operation = operation.ToModel(), Inputs = inputs ?? [] }));
    }

    /// <summary>
    /// Lets the scripts of an opened design run. Scripts are code with full access to your
    /// machine: only trust designs from people you trust.
    /// </summary>
    public void TrustScripts()
    {
        RoslynScriptHost.Install();
        foreach (var script in ScriptRuntime.Untrusted(Document))
        {
            ScriptRuntime.Trust(script.Code);
        }
    }

    // ---------------------------------------------------------------- results

    /// <summary>
    /// Rebuilds the timeline. Throws <see cref="DesignException"/> if a feature fails,
    /// unless <paramref name="throwOnError"/> is false.
    /// </summary>
    public BuildResult Build(bool throwOnError = true, IReadOnlyDictionary<string, Expr>? parameterOverrides = null)
    {
        var result = new BuildResult(Document.Regenerate(parameterOverrides));
        if (throwOnError && result.Regen.HasErrors)
        {
            throw new DesignException(result.Regen.Errors.ToList());
        }
        return result;
    }

    /// <summary>Builds and exports all bodies; the format follows the extension (.step, .stl, .3mf, .brep).</summary>
    public BuildResult Export(string path, MeshQuality? quality = null)
    {
        var result = Build();
        Exporter.Export(result.Regen.State, path, quality);
        return result;
    }

    /// <summary>Saves the design (timeline and parameters) as a .cheesecad file for the app and the CLI.</summary>
    public void Save(string path) => Document.Save(path);
}

/// <summary>The outcome of building a design.</summary>
public sealed class BuildResult
{
    internal BuildResult(RegenResult regen) => Regen = regen;

    public RegenResult Regen { get; }

    /// <summary>
    /// How well a sketch is constrained: <c>DegreesOfFreedom == 0</c> means fully
    /// constrained; null means the sketch has no constraints (expressions place it).
    /// </summary>
    public SketchSolution SketchStatus(Sketch sketch) =>
        Regen.State.Sketches.TryGetValue(sketch.Id, out var result) && result.Solution is { } solution
            ? solution
            : throw new ArgumentException($"Sketch {sketch.Id} didn't build.", nameof(sketch));

    public IReadOnlyList<BodyInfo> Bodies => [.. Regen.State.Bodies.Select(b => new BodyInfo(b.Id, b.Name, b.Shape.Volume, b.Shape.Bounds, b.Shape))];

    /// <summary>A one-line-per-body summary.</summary>
    public override string ToString() =>
        string.Join(Environment.NewLine, Bodies.Select(b => $"{b.Name}: {b.Volume:F1} mm³, {b.Bounds.Size.X:F1} × {b.Bounds.Size.Y:F1} × {b.Bounds.Size.Z:F1} mm"));
}

public sealed record BodyInfo(string Id, string Name, double Volume, Box3 Bounds, Shape Shape);

/// <summary>One or more features failed to build.</summary>
public sealed class DesignException(IReadOnlyList<FeatureStatus> errors)
    : Exception("Design failed to build:" + string.Concat(errors.Select(e => $"{Environment.NewLine}  {e.Name} ({e.FeatureId}): {e.Message}")))
{
    public IReadOnlyList<FeatureStatus> Errors { get; } = errors;
}
