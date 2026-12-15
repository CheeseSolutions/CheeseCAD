using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using CheeseCAD.Model.Expressions;
using CheeseCAD.Model.Regeneration;
using CheeseCAD.Model.Serialization;

namespace CheeseCAD.Model;

/// <summary>
/// A CheeseCAD document: user parameters and a root component with its timeline.
/// Changes made through <see cref="Transact"/> can be undone. Saved as a
/// <c>.cheesecad</c> zip containing <c>document.json</c> (or as plain <c>.json</c>).
/// </summary>
public sealed class Document
{
    public const int FormatVersion = 1;

    private readonly Regenerator _regenerator = new();
    private readonly Stack<(string Name, string Json)> _undo = new();
    private readonly Stack<(string Name, string Json)> _redo = new();

    // Sections written by newer versions or other workspaces; kept untouched on save.
    private Dictionary<string, JsonNode?> _extraSections = new(StringComparer.Ordinal);

    public List<Parameter> Parameters { get; private set; } = [];

    public Component Root { get; private set; } = new();

    /// <summary>Binary content (imported geometry). Not part of undo: entries are immutable and named by content.</summary>
    public AttachmentStore Attachments { get; private set; } = new();

    /// <summary>Raised after any transaction, undo or redo.</summary>
    public event Action? Changed;

    // ---------------------------------------------------------------- parameters

    /// <summary>Adds or replaces a user parameter.</summary>
    public Parameter SetParameter(string name, Expr expression, string? comment = null)
    {
        if (!ParameterEvaluator.IsValidName(name))
        {
            throw new ExpressionException($"'{name}' is not a valid parameter name.");
        }
        var existing = Parameters.Find(p => p.Name == name);
        if (existing is not null)
        {
            existing.Expression = expression;
            existing.Comment = comment ?? existing.Comment;
            return existing;
        }
        var parameter = new Parameter { Name = name, Expression = expression, Comment = comment };
        Parameters.Add(parameter);
        return parameter;
    }

    /// <summary>
    /// Renames a parameter and every reference to it: in other parameters, features, sketch
    /// dimensions and script inputs. Scripted designs and command lines that set it by name
    /// aren't part of the document and keep the old name.
    /// </summary>
    public void RenameParameter(string name, string newName)
    {
        var parameter = Parameters.Find(p => p.Name == name) ?? throw new ModelException($"There is no parameter '{name}'.");
        if (newName == name)
        {
            return;
        }
        if (!ParameterEvaluator.IsValidName(newName))
        {
            throw new ModelException($"'{newName}' isn't a valid parameter name.");
        }
        if (Parameters.Any(p => p.Name == newName))
        {
            throw new ModelException($"There already is a parameter '{newName}'.");
        }
        parameter.Name = newName;
        foreach (var p in Parameters)
        {
            p.Expression = p.Expression.RenameReference(name, newName);
        }
        var options = VisitingOptions(e => e.RenameReference(name, newName));
        Root = JsonSerializer.SerializeToNode(Root, options).Deserialize<Component>(DocumentJson.Options) ?? new Component();
    }

    /// <summary>What uses a parameter directly: other parameters and features, by name.</summary>
    public IReadOnlyList<string> ParameterUsers(string name)
    {
        var users = Parameters.Where(p => p.Name != name && p.Expression.Dependencies.Contains(name)).Select(p => p.Name).ToList();
        var used = false;
        var options = VisitingOptions(e =>
        {
            used |= e.Dependencies.Contains(name);
            return e;
        });
        foreach (var feature in Root.Features)
        {
            used = false;
            JsonSerializer.SerializeToNode(feature, options);
            if (used)
            {
                users.Add(feature.Name);
            }
        }
        return users;
    }

    /// <summary>Removes a parameter nothing uses (<see cref="ParameterUsers"/>).</summary>
    public void RemoveParameter(string name)
    {
        var parameter = Parameters.Find(p => p.Name == name) ?? throw new ModelException($"There is no parameter '{name}'.");
        if (ParameterUsers(name) is { Count: > 0 } users)
        {
            throw new ModelException($"{name} is used by {string.Join(", ", users)}.");
        }
        Parameters.Remove(parameter);
    }

    /// <summary>Moves a parameter to <paramref name="index"/> in the list. The order is only for reading: expressions may refer to later ones.</summary>
    public void MoveParameter(string name, int index)
    {
        var parameter = Parameters.Find(p => p.Name == name) ?? throw new ModelException($"There is no parameter '{name}'.");
        Parameters.Remove(parameter);
        Parameters.Insert(Math.Clamp(index, 0, Parameters.Count), parameter);
    }

    /// <summary>Parameters that <paramref name="name"/>'s expression can refer to: all but itself and those that depend on it.</summary>
    public IReadOnlyList<string> ReferableParameters(string name)
    {
        var dependent = new HashSet<string>(StringComparer.Ordinal) { name };
        while (Parameters.Where(p => !dependent.Contains(p.Name) && p.Expression.Dependencies.Overlaps(dependent)).ToList() is { Count: > 0 } more)
        {
            dependent.UnionWith(more.Select(p => p.Name));
        }
        return [.. Parameters.Select(p => p.Name).Where(n => !dependent.Contains(n))];
    }

    private static JsonSerializerOptions VisitingOptions(Func<Expr, Expr> visit)
    {
        // A converter in the options wins over the one named on the Expr type.
        var options = new JsonSerializerOptions(DocumentJson.Options);
        options.Converters.Insert(0, new ExprVisitingConverter(visit));
        return options;
    }

    public ParameterValues EvaluateParameters(IReadOnlyDictionary<string, Expr>? overrides = null) =>
        ParameterEvaluator.Evaluate(Parameters, overrides);

    // ---------------------------------------------------------------- regeneration

    /// <summary>Regenerates the root component, reusing cached feature results where nothing changed.</summary>
    public RegenResult Regenerate(IReadOnlyDictionary<string, Expr>? parameterOverrides = null) =>
        _regenerator.Run(Root, EvaluateParameters(parameterOverrides), Root.ActiveCount, Attachments);

    /// <summary>
    /// Captures the document as it is now and returns a regeneration of that snapshot,
    /// safe to run on another thread while the document keeps being edited (feature
    /// results are still cached across runs; don't run two at once).
    /// </summary>
    public Func<RegenResult> SnapshotForRegenerate()
    {
        var options = DocumentJson.Options;
        var root = JsonSerializer.Deserialize<Component>(JsonSerializer.SerializeToNode(Root, options), options) ?? new Component();
        var parameters = EvaluateParameters();
        var attachments = Attachments;
        return () => _regenerator.Run(root, parameters, root.ActiveCount, attachments);
    }

    // ---------------------------------------------------------------- undo

    /// <summary>Runs <paramref name="change"/> as one undoable step.</summary>
    public void Transact(string name, Action change)
    {
        var before = ToJson();
        try
        {
            change();
        }
        catch
        {
            Restore(before);
            throw;
        }
        _undo.Push((name, before));
        _redo.Clear();
        Changed?.Invoke();
    }

    /// <summary>The document as it is now, for <see cref="Revert"/> or <see cref="CommitSince"/>.</summary>
    public string Snapshot() => ToJson();

    /// <summary>Goes back to a snapshot without an undo step (e.g. a cancelled dialog).</summary>
    public void Revert(string snapshot)
    {
        Restore(snapshot);
        Changed?.Invoke();
    }

    /// <summary>
    /// Records everything changed since <paramref name="snapshot"/> as one undoable step
    /// (e.g. a feature dialog whose edits were applied live).
    /// </summary>
    public void CommitSince(string name, string snapshot)
    {
        if (snapshot == ToJson())
        {
            return;
        }
        _undo.Push((name, snapshot));
        _redo.Clear();
        Changed?.Invoke();
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoName => _undo.TryPeek(out var top) ? top.Name : null;
    public string? RedoName => _redo.TryPeek(out var top) ? top.Name : null;

    public void Undo()
    {
        if (_undo.TryPop(out var step))
        {
            _redo.Push((step.Name, ToJson()));
            Restore(step.Json);
            Changed?.Invoke();
        }
    }

    public void Redo()
    {
        if (_redo.TryPop(out var step))
        {
            _undo.Push((step.Name, ToJson()));
            Restore(step.Json);
            Changed?.Invoke();
        }
    }

    private void Restore(string json)
    {
        var restored = FromJson(json);
        Parameters = restored.Parameters;
        Root = restored.Root;
        _extraSections = restored._extraSections;
    }

    // ---------------------------------------------------------------- persistence

    public string ToJson()
    {
        var options = DocumentJson.Options;
        var root = new JsonObject
        {
            ["format"] = "cheesecad",
            ["version"] = FormatVersion,
            ["parameters"] = JsonSerializer.SerializeToNode(Parameters, options),
            ["design"] = new JsonObject { ["root"] = JsonSerializer.SerializeToNode(Root, options) },
        };
        foreach (var (name, node) in _extraSections)
        {
            root[name] = node?.DeepClone();
        }
        return root.ToJsonString(options);
    }

    public static Document FromJson(string json)
    {
        var options = DocumentJson.Options;
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new FormatException("Document is empty.");
        if ((string?)root["format"] != "cheesecad")
        {
            throw new FormatException("Not a CheeseCAD document.");
        }
        var version = (int?)root["version"] ?? 0;
        if (version > FormatVersion)
        {
            throw new FormatException($"Document format {version} is newer than this CheeseCAD supports ({FormatVersion}).");
        }

        var document = new Document
        {
            Parameters = root["parameters"]?.Deserialize<List<Parameter>>(options) ?? [],
            Root = root["design"]?["root"]?.Deserialize<Component>(options) ?? new Component(),
        };
        foreach (var (name, node) in root)
        {
            if (name == "attachments" && node is JsonObject embedded)
            {
                // Plain .json documents carry their attachments inline, base64-encoded.
                foreach (var (key, value) in embedded)
                {
                    document.Attachments.Set(key, Convert.FromBase64String((string?)value ?? ""));
                }
            }
            else if (name is not ("format" or "version" or "parameters" or "design"))
            {
                document._extraSections[name] = node?.DeepClone();
            }
        }
        // Repair id counters of documents written by hand.
        var maxId = document.Root.Features.Select(f => int.TryParse(f.Id.AsSpan(1), out var n) ? n : 0).DefaultIfEmpty(0).Max();
        document.Root.NextFeatureNumber = Math.Max(document.Root.NextFeatureNumber, maxId + 1);
        return document;
    }

    /// <summary>Saves as a <c>.cheesecad</c> archive, or as plain JSON if the path ends in <c>.json</c>.</summary>
    public void Save(string path)
    {
        var json = ToJson();
        var temp = path + ".tmp";
        // Only attachments still referenced (an undone import leaves its geometry behind).
        var attachments = Attachments.Names.Where(n => json.Contains($"\"{n}\"", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            if (attachments.Count > 0)
            {
                var node = JsonNode.Parse(json)!.AsObject();
                var embedded = new JsonObject();
                foreach (var name in attachments)
                {
                    embedded[name] = Convert.ToBase64String(Attachments.Get(name));
                }
                node["attachments"] = embedded;
                json = node.ToJsonString(DocumentJson.Options);
            }
            File.WriteAllText(temp, json);
        }
        else
        {
            using var stream = File.Create(temp);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(zip.CreateEntry("document.json", CompressionLevel.Optimal).Open()))
            {
                writer.Write(json);
            }
            foreach (var name in attachments)
            {
                using var entry = zip.CreateEntry($"attachments/{name}", CompressionLevel.Optimal).Open();
                entry.Write(Attachments.Get(name));
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    public static Document Load(string path)
    {
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return FromJson(File.ReadAllText(path));
        }
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("document.json") ?? throw new FormatException($"{path} has no document.json.");
        using var reader = new StreamReader(entry.Open());
        var document = FromJson(reader.ReadToEnd());
        foreach (var attachment in zip.Entries.Where(e => e.FullName.StartsWith("attachments/", StringComparison.Ordinal) && e.Name.Length > 0))
        {
            using var content = attachment.Open();
            using var buffer = new MemoryStream();
            content.CopyTo(buffer);
            document.Attachments.Set(attachment.Name, buffer.ToArray());
        }
        return document;
    }
}
