using CheeseCAD.Kernel;
using CheeseCAD.Rendering;

namespace CheeseCAD.App.Tests;

public sealed class CoplanarOrderTests
{
    private static Box3 Cube(double x, double size = 10) => new(new Vec3(x, 0, 0), new Vec3(x + size, size, size));

    [Fact]
    public void Touching_bodies_get_different_ranks_and_separate_ones_share() =>
        Assert.Equal([0, 1, 0, 0], CoplanarOrder.Ranks([Cube(0), Cube(10), Cube(20), Cube(50)]));

    [Fact]
    public void Adding_a_body_keeps_the_ranks_of_the_others()
    {
        Box3[] bodies = [Cube(0), Cube(5), Cube(8)];
        Assert.Equal(CoplanarOrder.Ranks(bodies), CoplanarOrder.Ranks([.. bodies, Cube(2)])[..3]);
    }

    [Fact]
    public void Ranks_stay_bounded()
    {
        var ranks = CoplanarOrder.Ranks([.. Enumerable.Repeat(Cube(0), 40)]);
        Assert.All(ranks, r => Assert.InRange(r, 0, CoplanarOrder.MaxRanks - 1));
        Assert.Equal(CoplanarOrder.MaxRanks, ranks.Distinct().Count());
    }
}
