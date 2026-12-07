using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CheeseCAD.Model.Features;
using CheeseCAD.Scripting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;

namespace CheeseCAD.App;

/// <summary>A compiler message for the editor.</summary>
public sealed record ScriptDiagnostic(int Start, int Length, int Line, bool IsError, string Message);

/// <summary>
/// Roslyn services for the script editor: completion (with documentation) and
/// diagnostics, for a script compiled the way <see cref="RoslynScriptHost"/> runs it.
/// Use from one thread at a time.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "A process-lifetime singleton (Instance): nothing owns it, so nothing could dispose it.")]
public sealed class ScriptServices
{
    private static readonly Lazy<ScriptServices> Instance = new(() => new ScriptServices());

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly AdhocWorkspace _workspace;
    private readonly DocumentId _documentId;

    public static ScriptServices Shared => Instance.Value;

    private ScriptServices()
    {
        _workspace = new AdhocWorkspace(MefHostServices.Create(MefHostServices.DefaultAssemblies));
        var projectId = ProjectId.CreateNewId();
        var project = ProjectInfo.Create(projectId, VersionStamp.Create(), "Script", "Script", LanguageNames.CSharp,
                isSubmission: true, hostObjectType: typeof(ScriptGlobals))
            .WithMetadataReferences(References())
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, usings: RoslynScriptHost.Imports))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script));
        _workspace.AddProject(project);
        _documentId = DocumentId.CreateNewId(projectId);
        _workspace.AddDocument(DocumentInfo.Create(_documentId, "script.csx", sourceCodeKind: SourceCodeKind.Script,
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(""), VersionStamp.Create()))));
    }

    /// <summary>The framework plus CheeseCAD's assemblies, with their XML docs where present.</summary>
    private static IEnumerable<MetadataReference> References()
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => Path.GetFileName(p) is var n && (n.StartsWith("System.", StringComparison.Ordinal) || n is "netstandard.dll" or "mscorlib.dll"));
        var own = RoslynScriptHost.Assemblies.Select(a => a.Location).Where(l => l.Length > 0);
        foreach (var path in platform.Concat(own).Distinct())
        {
            var xml = Path.ChangeExtension(path, ".xml");
            yield return File.Exists(xml)
                ? MetadataReference.CreateFromFile(path, documentation: XmlDocumentationProvider.CreateFromFile(xml))
                : MetadataReference.CreateFromFile(path);
        }
    }

    private Document Update(string code)
    {
        var solution = _workspace.CurrentSolution.WithDocumentText(_documentId, SourceText.From(code));
        _workspace.TryApplyChanges(solution);
        return _workspace.CurrentSolution.GetDocument(_documentId)!;
    }

    /// <summary>Completion items at a position, and the span of text they replace.</summary>
    public async Task<(IReadOnlyList<CompletionItem> Items, TextSpan Span)> CompleteAsync(string code, int position, char? typed)
    {
        await _gate.WaitAsync();
        try
        {
            var document = Update(code);
            var service = CompletionService.GetService(document);
            if (service is null)
            {
                return ([], default);
            }
            var trigger = typed is { } c ? CompletionTrigger.CreateInsertionTrigger(c) : CompletionTrigger.Invoke;
            if (typed is not null && !service.ShouldTriggerCompletion(SourceText.From(code), position, trigger))
            {
                return ([], default);
            }
            var list = await service.GetCompletionsAsync(document, position, trigger);
            return ([.. list.ItemsList], list.Span);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string> DescribeAsync(string code, CompletionItem item)
    {
        await _gate.WaitAsync();
        try
        {
            var document = Update(code);
            var service = CompletionService.GetService(document);
            var description = service is null ? null : await service.GetDescriptionAsync(document, item);
            return description?.Text ?? "";
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The text a completion item inserts (some items insert more than their name).</summary>
    public async Task<string> ChangeTextAsync(string code, CompletionItem item)
    {
        await _gate.WaitAsync();
        try
        {
            var document = Update(code);
            var service = CompletionService.GetService(document);
            if (service is null)
            {
                return item.DisplayText;
            }
            var change = await service.GetChangeAsync(document, item);
            return change.TextChange.NewText ?? item.DisplayText;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Errors and warnings of the code.</summary>
    public async Task<IReadOnlyList<ScriptDiagnostic>> DiagnoseAsync(string code)
    {
        await _gate.WaitAsync();
        try
        {
            var document = Update(code);
            var model = await document.GetSemanticModelAsync();
            if (model is null)
            {
                return [];
            }
            return
            [
                .. model.GetDiagnostics()
                    .Where(d => d.Severity >= DiagnosticSeverity.Warning && d.Location.IsInSource)
                    .OrderBy(d => d.Location.SourceSpan.Start)
                    .Select(d => new ScriptDiagnostic(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length,
                        d.Location.GetLineSpan().StartLinePosition.Line + 1, d.Severity == DiagnosticSeverity.Error, d.GetMessage())),
            ];
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Loads Roslyn in the background so the first completion is quick.</summary>
    public static void Warm() => Task.Run(async () =>
    {
        try
        {
            await Shared.CompleteAsync("Shape.", 6, null);
        }
        catch (Exception)
        {
            // Only a warm-up.
        }
    });
}
