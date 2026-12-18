namespace Ample.Serendipity;

/// <summary>The choices of the setting "When the PC is too slow" (owner, 2026-12-17): a live part that cannot keep up stutters, or plays its take.</summary>
public static class SlowChoices
{
    /// <summary>A short gap, then the part plays on in time (the default).</summary>
    public const string Stutter = "stutter";

    /// <summary>The part plays its take from there on.</summary>
    public const string Take = "take";

    /// <summary>Gets the choices with their labels.</summary>
    public static IReadOnlyList<(string Value, string Label)> Choices { get; } = [(Stutter, "Stutter"), (Take, "Play its take")];

    /// <summary>A known choice, else the default.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The choice.</returns>
    public static string Known(string? value) => value == Take ? Take : Stutter;
}

/// <summary>Watches the stutters of the live tree for the setting take: a new stutter names the block that plays its take from then on.</summary>
public sealed class SlowTakeWatch
{
    private long seen = -1;

    /// <summary>Takes the count of stutters now and says whether a block is to play its take (then ask <see cref="SlowPick.Heaviest"/> which).</summary>
    /// <param name="on">Whether the setting is take and Pulse plays (off: never, and the count starts again).</param>
    /// <param name="stutters">The stutters of the rings so far (<c>FuseWorkers.Stutters</c>; no allocation, so it can be read on every tick).</param>
    /// <returns>True when a new stutter came.</returns>
    public bool Check(bool on, long stutters)
    {
        if (!on)
        {
            seen = -1;
            return false;
        }

        bool grew = seen >= 0 && stutters > seen;   // the first count is where it starts: the stutters before the setting was on are no reason
        seen = stutters;
        return grew;
    }

    /// <summary>Starts the count again (the tree was made again: its rings count from 0).</summary>
    public void Restart() => seen = -1;
}

/// <summary>Which block plays its take when the PC is too slow.</summary>
public static class SlowPick
{
    /// <summary>The block of the ring that costs the most, among the rings with no ring below them (a ring above waits for those, so its cost is not its own);
    /// any ring when none is a leaf.</summary>
    /// <param name="rings">The rings: their block, their cost per second of audio and whether they are a leaf.</param>
    /// <returns>The block, or null when no ring has a cost or a name.</returns>
    public static string? Heaviest(IReadOnlyList<(string Block, double Cost, bool Leaf)> rings)
    {
        ArgumentNullException.ThrowIfNull(rings);
        bool anyLeaf = rings.Any(r => r.Leaf && r.Cost > 0 && r.Block.Length > 0);
        string? best = null;
        double most = 0;
        foreach ((string block, double cost, bool leaf) in rings)
        {
            if (block.Length == 0 || cost <= most || (anyLeaf && !leaf)) continue;
            most = cost;
            best = block;
        }

        return best;
    }
}
