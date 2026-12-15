using CheeseCAD.Kernel;

namespace CheeseCAD.Rendering;

/// <summary>
/// Decides which of several faces in the same plane is seen. Their depths differ only by rounding, so
/// without this the winner changes from pixel to pixel. Bodies that touch get different ranks, and the
/// renderer pushes a body's faces back a little per rank.
/// </summary>
public static class CoplanarOrder
{
    /// <summary>Ranks stay below this, so many touching bodies aren't pushed back visibly.</summary>
    public const int MaxRanks = 8;

    /// <summary>
    /// A rank per body: the lowest one no earlier body that touches it has. Bodies that don't touch can share a
    /// rank; with more than <see cref="MaxRanks"/> bodies in one spot some have to.
    /// </summary>
    public static int[] Ranks(IReadOnlyList<Box3> bounds)
    {
        var ranks = new int[bounds.Count];
        for (var i = 0; i < ranks.Length; i++)
        {
            var taken = 0u;
            for (var j = 0; j < i; j++)
            {
                if (Touch(bounds[i], bounds[j]))
                {
                    taken |= 1u << ranks[j];
                }
            }
            var rank = System.Numerics.BitOperations.TrailingZeroCount(~taken);
            ranks[i] = rank < MaxRanks ? rank : i % MaxRanks;
        }
        return ranks;
    }

    private static bool Touch(Box3 a, Box3 b)
    {
        var slack = 1e-4 * Math.Max(a.Size.Length, b.Size.Length);
        return a.Min.X <= b.Max.X + slack && b.Min.X <= a.Max.X + slack
            && a.Min.Y <= b.Max.Y + slack && b.Min.Y <= a.Max.Y + slack
            && a.Min.Z <= b.Max.Z + slack && b.Min.Z <= a.Max.Z + slack;
    }
}
