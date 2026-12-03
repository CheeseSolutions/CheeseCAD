using System.Collections.Immutable;
using CheeseCAD.Kernel;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Regeneration;

/// <summary>
/// Everything that exists at one point of a component's timeline: bodies, solved
/// sketches and construction planes. Immutable; each feature produces a new state.
/// </summary>
public sealed record ModelState
{
    public static ModelState Empty { get; } = new();

    /// <summary>Bodies in creation order.</summary>
    public ImmutableList<Body> Bodies { get; init; } = [];

    public ImmutableDictionary<string, SketchResult> Sketches { get; init; } = ImmutableDictionary<string, SketchResult>.Empty;

    public ImmutableDictionary<string, Plane3> Planes { get; init; } = ImmutableDictionary<string, Plane3>.Empty;

    /// <summary>Number for the next new body's default name ("Body3").</summary>
    public int NextBodyNumber { get; init; } = 1;

    /// <summary>Adds a new body with a default name.</summary>
    public ModelState AddBody(string id, Shape shape, System.Collections.Immutable.ImmutableArray<ImmutableHashSet<string>> faceNames) =>
        this with
        {
            Bodies = Bodies.Add(new Body(id, $"Body{NextBodyNumber}", shape, faceNames)),
            NextBodyNumber = NextBodyNumber + 1,
        };

    public Body? FindBody(string id) => Bodies.FirstOrDefault(b => b.Id == id);

    public Body GetBody(string id) => FindBody(id) ?? throw new ModelException($"Body '{id}' doesn't exist at this point of the timeline.");

    public ModelState WithBody(Body body)
    {
        var index = Bodies.FindIndex(b => b.Id == body.Id);
        return this with { Bodies = index >= 0 ? Bodies.SetItem(index, body) : Bodies.Add(body) };
    }

    public ModelState WithoutBody(string id) => this with { Bodies = Bodies.RemoveAll(b => b.Id == id) };

    /// <summary>Bounding box of all bodies, or null when there are none.</summary>
    public Box3? Bounds => Bodies.Count == 0 ? null : Bodies.Select(b => b.Shape.Bounds).Aggregate((a, b) => a.Union(b));
}
