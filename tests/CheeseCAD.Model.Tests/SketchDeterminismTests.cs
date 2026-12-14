using CheeseCAD.Model.Features;
using CheeseCAD.Model.Sketching;

namespace CheeseCAD.Model.Tests;

public sealed class SketchDeterminismTests
{
    /// <summary>
    /// A zigzag mirrored about the Y axis (symmetric corners) with a copy offset by parameter <c>d</c>
    /// (parallel lines, point-to-line distances, joined corners), like a tree drawn and offset in the
    /// sketcher. The zigzag itself is free, and the copy is stored 6 mm away while <c>d</c> is 0.5 mm, so the
    /// solver has to move things and picks one of many solutions.
    /// </summary>
    private static (Document Doc, SketchFeature Sketch) OffsetZigzag(int segments)
    {
        var doc = new Document();
        doc.SetParameter("d", "0.5 mm");
        var sketch = doc.Root.Add(new SketchFeature());
        (double X, double Y) Corner(int i, double offset, int side) => (side * (2 + i * 3 + (i % 2 == 0 ? 0 : 4) + offset), 40 - i * 3 + offset);
        var chains = new Dictionary<(int Side, double Offset), List<string>>();
        foreach (var side in new[] { 1, -1 })
        {
            foreach (var offset in new[] { 0.0, 6.0 })
            {
                var chain = chains[(side, offset)] = [];
                for (var i = 0; i < segments; i++)
                {
                    var id = sketch.NewEntityId();
                    sketch.Entities.Add(new SketchLine { Id = id, Start = Corner(i, offset, side), End = Corner(i + 1, offset, side) });
                    chain.Add(id);
                }
            }
        }
        foreach (var ((side, offset), chain) in chains)
        {
            for (var i = 0; i < segments; i++)
            {
                if (i > 0)
                {
                    sketch.Constraints.Add(new CoincidentConstraint { Id = sketch.NewConstraintId(), A = $"{chain[i - 1]}.end", B = $"{chain[i]}.start" });
                }
                if (side == 1)
                {
                    sketch.Constraints.Add(new SymmetricConstraint { Id = sketch.NewConstraintId(), A = $"{chain[i]}.end", B = $"{chains[(-1, offset)][i]}.end", About = "y-axis" });
                }
                if (offset > 0)
                {
                    var inner = chains[(side, 0.0)][i];
                    sketch.Constraints.Add(new ParallelConstraint { Id = sketch.NewConstraintId(), A = inner, B = chain[i] });
                    sketch.Constraints.Add(new DistanceDimension { Id = sketch.NewConstraintId(), A = $"{chain[i]}.start", B = inner, Value = "d" });
                }
            }
        }
        return (doc, sketch);
    }

    private static string Solved(Document doc, SketchFeature sketch) =>
        string.Join(" ", sketch.Solve(doc.EvaluateParameters()).Curves.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}={c.Value}"));

    [Fact]
    public void The_same_sketch_always_solves_the_same_way()
    {
        // PlaneGCS orders parameters by address; where the native heap puts them must not change the result.
        var (doc, sketch) = OffsetZigzag(8);
        var first = Solved(doc, sketch);
        for (var round = 0; round < 20; round++)
        {
            // Other solves in between leave the heap in a different state each time.
            var (otherDoc, other) = OffsetZigzag(1 + round % 7);
            Solved(otherDoc, other);
            Assert.Equal(first, Solved(doc, sketch));
        }
    }
}
