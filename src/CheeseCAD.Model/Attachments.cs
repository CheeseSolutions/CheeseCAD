using System.Collections.Concurrent;
using System.Security.Cryptography;
using CheeseCAD.Kernel;

namespace CheeseCAD.Model;

/// <summary>
/// Binary content a document carries besides its JSON (imported geometry, ...), stored
/// under content-derived names (<c>{sha256}.brep</c>) so features can refer to it by
/// name, undo never has to copy it, and identical imports are stored once. Saved as
/// <c>attachments/{name}</c> entries of the <c>.cheesecad</c> zip. Thread-safe.
/// </summary>
public sealed class AttachmentStore
{
    private readonly ConcurrentDictionary<string, byte[]> _content = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Shape> _shapes = new(StringComparer.Ordinal);

    public IEnumerable<string> Names => _content.Keys;

    public bool Contains(string name) => _content.ContainsKey(name);

    public byte[] Get(string name) =>
        _content.TryGetValue(name, out var bytes) ? bytes : throw new ModelException($"The document is missing its attachment '{name}'.");

    /// <summary>Adds content and returns its name.</summary>
    public string Add(byte[] content, string extension)
    {
        var name = $"{Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()}{extension}";
        _content.TryAdd(name, content);
        return name;
    }

    internal void Set(string name, byte[] content) => _content[name] = content;

    /// <summary>Adds a shape (as BREP) and returns its name.</summary>
    public string AddShape(Shape shape)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"cheesecad-{Guid.NewGuid():N}.brep");
        try
        {
            shape.WriteBrep(temp);
            var name = Add(File.ReadAllBytes(temp), ".brep");
            return name;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>A BREP attachment as a shape (parsed once, then shared; don't dispose it).</summary>
    public Shape Shape(string name) => _shapes.GetOrAdd(name, n =>
    {
        var temp = Path.Combine(Path.GetTempPath(), $"cheesecad-{Guid.NewGuid():N}.brep");
        try
        {
            File.WriteAllBytes(temp, Get(n));
            return Kernel.Shape.ReadBrep(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    });
}
