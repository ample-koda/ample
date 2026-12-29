using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Tracker;

/// <summary>Where a tracker block sounds, in frames of its own time: frame 0 is the first bar of its first placement.</summary>
public sealed class TrackerPlaces
{
    private TrackerPlaces(IReadOnlyList<(long Start, long End)> parts, bool restart, long frames, long longest)
    {
        Parts = parts;
        Restart = restart;
        Frames = frames;
        Longest = longest;
    }

    /// <summary>Gets the stretches that sound, in order and never over one another. Placements that touch are one stretch, unless each begins the module again.</summary>
    public IReadOnlyList<(long Start, long End)> Parts { get; }

    /// <summary>Gets whether the module begins again at every stretch.</summary>
    public bool Restart { get; }

    /// <summary>Gets the frames from the first to the last that sounds.</summary>
    public long Frames { get; }

    /// <summary>Gets the frames that a player gives at most: the longest stretch when each begins the module again, else all.</summary>
    public long Longest { get; }

    /// <summary>The last stretch that has begun at a frame.</summary>
    /// <param name="frame">The frame of the block.</param>
    /// <returns>Its place in <see cref="Parts"/>; the first when none has begun.</returns>
    public int LastPart(long frame)
    {
        int last = 0;
        for (int i = 1; i < Parts.Count && Parts[i].Start <= frame; i++) last = i;
        return last;
    }

    /// <summary>One stretch, at whose first frame the player begins (a quick start in the middle of a block).</summary>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last.</param>
    /// <param name="frames">The frames of the block.</param>
    /// <returns>The places.</returns>
    internal static TrackerPlaces From(long start, long end, long frames) => new([(start, end)], restart: true, frames, end - start);

    /// <summary>The places of a block.</summary>
    /// <param name="block">The block; its placements may stand anywhere in the song.</param>
    /// <param name="clock">The bars of the song from the first one the block is placed at.</param>
    /// <param name="bars">The bars of a block without a placement.</param>
    /// <returns>The places.</returns>
    public static TrackerPlaces Of(BlockNode block, BlockClock clock, int bars)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(clock);
        bool restart = TrackerFiles.Value(block, "placements") == "restart";
        if (block.Parts.Count == 0)
        {
            long whole = clock.StartOf(Math.Max(1, bars) + 1);
            return new TrackerPlaces([(0, whole)], restart, whole, whole);
        }

        int origin = block.Parts.Min(p => p.At);
        List<(long Start, long End)> parts = [];
        foreach (Part part in block.Parts.Where(p => p.Length > 0).OrderBy(p => p.At))
        {
            long start = clock.StartOf(part.At - origin + 1), end = clock.StartOf(part.At - origin + part.Length + 1);
            if (parts.Count > 0 && start < parts[^1].End && restart)
            {
                // a placement that begins while the one before it plays takes over
                parts[^1] = (parts[^1].Start, start);
                if (parts[^1].Start == start) parts.RemoveAt(parts.Count - 1);
            }
            else if (parts.Count > 0 && start <= parts[^1].End && !restart)
            {
                parts[^1] = (parts[^1].Start, Math.Max(parts[^1].End, end));
                continue;
            }

            parts.Add((start, end));
        }

        long frames = parts.Count == 0 ? clock.StartOf(2) : parts.Max(p => p.End);
        return new TrackerPlaces(parts, restart, frames, restart && parts.Count > 0 ? parts.Max(p => p.End - p.Start) : frames);
    }
}
