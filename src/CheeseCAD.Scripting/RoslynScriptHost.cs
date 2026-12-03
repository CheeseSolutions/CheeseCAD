using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using CheeseCAD.Kernel;
using CheeseCAD.Model;
using CheeseCAD.Model.Features;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;

namespace CheeseCAD.Scripting;

/// <summary>
/// Runs script features with Roslyn C# scripting. Each distinct piece of code is
/// compiled once and reused (rebuilds with other inputs don't recompile).
/// </summary>
public sealed class RoslynScriptHost : IScriptHost
{
    /// <summary>Namespaces every script can use without <c>using</c> lines.</summary>
    public static IReadOnlyList<string> Imports { get; } =
        ["System", "System.Linq", "System.Collections.Generic", "CheeseCAD.Kernel", "System.Math"];

    /// <summary>Assemblies scripts compile against.</summary>
    public static IReadOnlyList<Assembly> Assemblies { get; } =
        [typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(Shape).Assembly, typeof(ScriptGlobals).Assembly];

    public static ScriptOptions Options { get; } = ScriptOptions.Default
        .WithReferences(Assemblies)
        .WithImports(Imports) // a type name imports its static members (Sqrt, PI, ...)
        .WithEmitDebugInformation(true)
        .WithFilePath("script.csx")
        .WithFileEncoding(System.Text.Encoding.UTF8);

    private readonly ConcurrentDictionary<string, Lazy<ScriptRunner<object>>> _compiled = new(StringComparer.Ordinal);

    /// <summary>Makes script features runnable in this process.</summary>
    public static void Install() => ScriptRuntime.Host ??= new RoslynScriptHost();

    /// <summary>Compiles the code and returns its errors and warnings (empty when it compiles cleanly).</summary>
    public static IReadOnlyList<Diagnostic> Check(string code) =>
        [.. CSharpScript.Create(code, Options, typeof(ScriptGlobals)).Compile().Where(d => d.Severity >= DiagnosticSeverity.Warning)];

    public void Run(string code, ScriptGlobals globals)
    {
        var runner = _compiled.GetOrAdd(ScriptRuntime.Hash(code), _ => new Lazy<ScriptRunner<object>>(() => Compile(code))).Value;
        try
        {
            runner(globals).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is not ModelException)
        {
            var line = new StackTrace(e, fNeedFileInfo: true).GetFrames()
                .FirstOrDefault(f => f.GetFileName()?.EndsWith("script.csx", StringComparison.Ordinal) == true)?.GetFileLineNumber();
            var where = line is > 0 ? $" (line {line})" : "";
            throw new ModelException($"Script failed{where}: {e.Message}");
        }
    }

    private static ScriptRunner<object> Compile(string code)
    {
        var script = CSharpScript.Create(code, Options, typeof(ScriptGlobals));
        var errors = script.Compile().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            var first = errors[0];
            var line = first.Location.GetLineSpan().StartLinePosition.Line + 1;
            var more = errors.Count > 1 ? $" (and {errors.Count - 1} more)" : "";
            throw new ModelException($"Script doesn't compile: line {line}: {first.GetMessage()}{more}");
        }
        return script.CreateDelegate();
    }
}
