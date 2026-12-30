using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The plan of a block that plays its input in another order (reverse, rewind, chop, trim, cut) live: a chain of its own under it, read through a <see cref="TimeSource"/>.</summary>
internal static class FusePlanTime
{
    /// <summary>The name of the sound in <see cref="FusePlan.Inputs"/>.</summary>
    public const string Sound = "in";

    /// <summary>The name of the scratch sample of a rewind in <see cref="FusePlan.Inputs"/>.</summary>
    public const string Second = "fx";

    /// <summary>Whether a block plays through a <see cref="TimeSource"/>: one that is off, or that a twin of its own plays without looking ahead, does not.</summary>
    /// <param name="node">The block.</param>
    /// <param name="text">Its values.</param>
    /// <param name="output">The output that is read, or null.</param>
    /// <param name="timing">The clock of the block.</param>
    /// <returns>True when it does.</returns>
    public static bool Plays(BlockNode node, Func<string, string> text, string? output, StreamTiming timing)
    {
        if (!TimeMap.Types.Contains(node.Type) || node.Sections.Count > 0 || node.ControlRefs.Count > 0 || output is not (null or "audio" or "out")) return false;
        FromLine[] into = [.. node.Froms.Where(f => !f.Disabled)];
        if (into.Count(f => f.Input == Sound) != 1 || into.Count(f => f.Input == Second) > 1 || into.Any(f => f.Input is not (Sound or Second))) return false;
        if (timing.Song is not null && node.Type is "rewind" or "chop") return false;
        // the twin that passes the sound on (off, a rewind without an event), or a cut that begins at the start: a frame goes in and comes out
        IStreamingEffect? twin = StreamingEffects.Create(node.Type, text, timing.DeviceRate, 2, timing: timing, output: output);
        return twin is null || twin.LatencyFrames > 0;
    }

    /// <summary>Why one of these blocks plays from its take here although it has a live form; null for a block of another type or when its own words fit.</summary>
    /// <param name="node">The block.</param>
    /// <returns>The reason, or null.</returns>
    public static string? WhyNot(BlockNode node) =>
        TimeMap.Types.Contains(node.Type) && node.ControlRefs.Count > 0 ? $"{node.Name} reads a control, which its live form does not follow: it plays from its take." : null;
}
