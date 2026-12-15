// SPDX-License-Identifier: GPL-3.0-or-later
using CheeseCAD.Model;

namespace CheeseCAD.App;

/// <summary>Which bodies and sketches the user hid or showed, by id. Not saved with the design.</summary>
public sealed class Visibility
{
    private readonly HashSet<string> _hiddenBodies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _sketches = new(StringComparer.Ordinal);
    private Document? _document;

    public IReadOnlySet<string> HiddenBodies => _hiddenBodies;

    public void ShowBody(string id, bool shown)
    {
        if (shown)
        {
            _hiddenBodies.Remove(id);
        }
        else
        {
            _hiddenBodies.Add(id);
        }
    }

    /// <summary>Whether the user showed (true) or hid (false) the sketch; null if neither.</summary>
    public bool? Sketch(string id) => _sketches.TryGetValue(id, out var shown) ? shown : null;

    public void ShowSketch(string id, bool shown) => _sketches[id] = shown;

    /// <summary>
    /// Call when the design changed. Forgets features that are gone: after an undo, the next new feature gets the same
    /// id and its body would start out hidden. Another document's ids mean other bodies, so that forgets everything.
    /// Suppressed and failing features keep theirs.
    /// </summary>
    public void Follow(Document document)
    {
        // A copy's id starts with the feature that made it: f14.f2.1.
        var other = document != _document;
        bool Gone(string id) => other || document.Root.Find(id.Split('.')[0]) is null;
        _document = document;
        _hiddenBodies.RemoveWhere(Gone);
        foreach (var id in _sketches.Keys.Where(Gone).ToList())
        {
            _sketches.Remove(id);
        }
    }
}
