using System.Globalization;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Export;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Features;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Cli;

/// <summary>
/// The <c>cheesecad</c> command: opens the app, or, given a verb, works headless
/// (inspect, re-parameterise and export .cheesecad designs).
/// </summary>
internal static class Program
{
    private const string Usage = """
        CheeseCAD

        Usage:
          cheesecad [design.cheesecad]   Open the app (and the design)
          cheesecad info   <design.cheesecad> [-p name=value]...
          cheesecad export <design.cheesecad> -o <out.step|.stl|.3mf|.brep>... [-p name=value]... [--quality draft|normal|fine]
          cheesecad set    <design.cheesecad> name=value...

        Options:
          -p, --param name=value   Override a parameter for this run (e.g. -p wall=3mm -p "w=pcb_w + 10")
          -o, --output path        Output file; the extension selects the format. Repeatable.
          --quality q              Mesh quality for STL/3MF (default: normal)
          --trust-scripts          Run the design's script features (C# code: only for designs you trust)

        Scripts: write a C# file with `#:project path/to/CheeseCAD.Api.csproj` and run it
        with `dotnet run script.cs` (see examples/).
        """;

    /// <summary>The app's executable, published next to this one.</summary>
    private static readonly string AppPath =
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "CheeseCAD.App.exe" : "CheeseCAD.App");

    public static int Main(string[] args)
    {
        // No verb: open the app. A first argument that is not a verb or an option is a design to open.
        if (args is [] || (args[0] is not ("info" or "export" or "set" or "help") && !args[0].StartsWith('-')))
        {
            return OpenApp(args);
        }
        Scripting.RoslynScriptHost.Install();
        try
        {
            return args switch
            {
                ["info", var path, .. var rest] => Info(path, ParseOptions(rest)),
                ["export", var path, .. var rest] => Export(path, ParseOptions(rest)),
                ["set", var path, .. var rest] when rest.Length > 0 => Set(path, rest),
                ["help" or "--help" or "-h"] => Help(0),
                _ => Help(2),
            };
        }
        catch (Exception e) when (e is IOException or FormatException or ModelException or KernelException
                                      or ExpressionException or ArgumentException or System.Text.Json.JsonException
                                      or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {e.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Runs the app with <paramref name="args"/> and returns its exit code. The app is a separate
    /// executable because a Windows GUI program cannot write to the console it was started from.
    /// This command waits for it: a Flatpak sandbox ends, and an AppImage is unmounted, when the
    /// first process exits.
    /// </summary>
    private static int OpenApp(string[] args)
    {
        if (!File.Exists(AppPath))
        {
            Console.Error.WriteLine($"error: the CheeseCAD app is not installed next to this command ({AppPath}).");
            return 1;
        }
        var start = new System.Diagnostics.ProcessStartInfo(AppPath) { UseShellExecute = false };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var app = System.Diagnostics.Process.Start(start)!;
        app.WaitForExit();
        return app.ExitCode;
    }

    private static int Help(int code)
    {
        (code == 0 ? Console.Out : Console.Error).WriteLine(Usage);
        return code;
    }

    private sealed record Options(Dictionary<string, Expr> Parameters, List<string> Outputs, MeshQuality Quality, bool TrustScripts = false);

    private static Options ParseOptions(string[] args)
    {
        var options = new Options([], [], MeshQuality.Default);
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "-p" or "--param":
                    var (name, value) = SplitAssignment(Next());
                    options.Parameters[name] = value;
                    break;
                case "-o" or "--output":
                    options.Outputs.Add(Next());
                    break;
                case "--trust-scripts":
                    options = options with { TrustScripts = true };
                    break;
                case "--quality":
                    options = options with { Quality = MeshQuality.Named(Next()) };
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{args[i]}'. Run 'cheesecad help'.");
            }
        }
        return options;
    }

    private static (string Name, Expr Value) SplitAssignment(string text)
    {
        var eq = text.IndexOf('=');
        if (eq <= 0)
        {
            throw new ArgumentException($"Expected name=value, got '{text}'.");
        }
        return (text[..eq].Trim(), new Expr(text[(eq + 1)..].Trim()));
    }

    private static RegenResult Regenerate(Document document, Options options, out ParameterValues values)
    {
        values = document.EvaluateParameters(options.Parameters);
        var untrusted = ScriptRuntime.Untrusted(document);
        if (options.TrustScripts)
        {
            foreach (var script in untrusted)
            {
                ScriptRuntime.Trust(script.Code);
            }
        }
        else if (untrusted.Count > 0)
        {
            Console.Error.WriteLine($"note: {untrusted.Count} script feature(s) not run; pass --trust-scripts if you trust this design.");
        }
        return document.Regenerate(options.Parameters);
    }

    private static int Info(string path, Options options)
    {
        var document = Document.Load(path);
        var result = Regenerate(document, options, out var values);

        Console.WriteLine("Parameters");
        foreach (var p in document.Parameters)
        {
            var expr = options.Parameters.TryGetValue(p.Name, out var o) ? $"{o} (override)" : p.Expression.Text;
            var shown = values[p.Name].ToString();
            Console.WriteLine($"  {p.Name,-14} = {expr,-28} {(shown == expr ? "" : "→ " + shown)}{(p.Comment is null ? "" : "   # " + p.Comment)}");
        }

        Console.WriteLine();
        Console.WriteLine("Timeline");
        foreach (var f in result.Features)
        {
            var mark = f.State switch { FeatureState.Ok => "ok", FeatureState.Warning => "w ", FeatureState.Suppressed => "--", _ => "!!" };
            Console.WriteLine($"  [{mark}] {f.Name,-14} {f.FeatureId,-5} {f.Duration.TotalMilliseconds,7:F1} ms  {f.Message}");
        }

        var sketches = document.Root.Features
            .Select(f => result.State.Sketches.GetValueOrDefault(f.Id))
            .Where(k => k?.Solution?.DegreesOfFreedom is not null)
            .Select(k => k!)
            .ToList();
        if (sketches.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Sketches");
            foreach (var sketch in sketches)
            {
                var name = document.Root.Find(sketch.FeatureId)?.Name ?? sketch.FeatureId;
                var dof = sketch.Solution!.DegreesOfFreedom!.Value;
                var redundant = sketch.Solution.Redundant.Count > 0 ? $", redundant: {SketchConstraint.Describe((document.Root.Find(sketch.FeatureId) as SketchFeature)?.Constraints ?? [], sketch.Solution.Redundant)}" : "";
                Console.WriteLine($"  {name,-14} {(dof == 0 ? "fully constrained" : $"{dof} degrees of freedom")}{redundant}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("Bodies");
        foreach (var b in result.State.Bodies)
        {
            var size = b.Shape.Bounds.Size;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  {b.Name,-8} {b.Shape.Volume,12:F2} mm³  {size.X:F2} × {size.Y:F2} × {size.Z:F2} mm  {b.Faces.Count} faces"));
        }
        return result.HasErrors ? 3 : 0;
    }

    private static int Export(string path, Options options)
    {
        if (options.Outputs.Count == 0)
        {
            throw new ArgumentException("Give at least one output with -o.");
        }
        var document = Document.Load(path);
        var result = Regenerate(document, options, out _);
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine($"error: {error.Name} ({error.FeatureId}): {error.Message}");
        }
        if (result.HasErrors)
        {
            return 3;
        }
        foreach (var output in options.Outputs)
        {
            foreach (var file in Exporter.Export(result.State, output, options.Quality))
            {
                var mesh = file.Triangles > 0 ? $" ({file.Triangles:N0} triangles{(file.Watertight ? "" : $", {file.OpenEdges} open edges: not watertight")})" : "";
                Console.WriteLine($"wrote {file.Path}{mesh}");
            }
        }
        return 0;
    }

    private static int Set(string path, string[] assignments)
    {
        var document = Document.Load(path);
        foreach (var assignment in assignments)
        {
            var (name, value) = SplitAssignment(assignment);
            if (document.Parameters.All(p => p.Name != name))
            {
                throw new ArgumentException($"No parameter '{name}' in {path}.");
            }
            document.SetParameter(name, value);
        }
        // Validate before writing.
        document.EvaluateParameters();
        document.Save(path);
        Console.WriteLine($"updated {path}");
        return 0;
    }
}
