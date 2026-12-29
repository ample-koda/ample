namespace Ample.Language;

/// <summary>
/// The window of an effect that reads an arranged sound (one rule for the build, Pulse and the migration): an effect <c>at 5 for 2</c> after a mixer, a bus, the
/// master or a block they feed (an arranged block is on the song's time, not on its own) is, from ample 3 on, a placed effect: it hears only bars 5 and 6 of its
/// input, runs on them as its own take of two bars and is placed by what reads it. Before, such an effect ignored its placement and played over the whole input.
/// <c>crop ample-legacy-v0.2.2</c> keeps that reading in a block; <c>crop own</c> asks for the window. A block that says nothing plays the reading of its version.
/// </summary>
public static class EffectWindow
{
    /// <summary>The word of the window (the default from ample 3 on).</summary>
    public const string Own = "own";

    /// <summary>The word of the reading of ample 1 and 2: no window (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which an effect without a crop line plays its window.</summary>
    public const int Since = 3;

    /// <summary>
    /// The block types the window belongs to (the effects that read their sound on <c>in</c>; each has the <c>crop</c> line). The vocoder is not one: it reads
    /// a <c>modulator</c> and a <c>carrier</c>, which the arranged rule does not follow, so a crop line on it would do nothing.
    /// </summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        "autotune", "basskit", "bitcrusher", "chop", "chorus", "compressor", "convolution", "cut", "deesser", "delay", "denoise", "distortion", "duck", "eq",
        "fade", "filter", "flanger", "galactic", "gate", "granular", "limiter", "mda-leslie", "mda-loudness", "mda-subsynth", "meter", "normalize", "orbitkick",
        "pan", "peq", "phaser", "pitch", "reverb", "reverse", "rewind", "ringmod", "scratch", "shift", "stretch", "talkbox", "tape", "tremolo", "trim",
        "volume", "width",
    };

    /// <summary>Whether a block sits on the song's time (a mixer, a bus or the master).</summary>
    /// <param name="block">The block.</param>
    public static bool IsTimeline(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type is "mixer" or "bus" or "master";
    }

    /// <summary>
    /// Whether a block is on the song's time: a mixer, a bus or the master, or a block whose audio (or render) input comes from one. The one rule of the build and of the
    /// live planner (BlockTiming.IsArranged is this).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="visited">The names seen on the way (a loop is not arranged).</param>
    public static bool IsArranged(BlockNode block, IReadOnlyList<BlockNode> blocks, HashSet<string> visited)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(visited);
        for (BlockNode? at = block; at is not null;)
        {
            EvaluationAllowance.Read();
            if (IsTimeline(at)) return true;
            if (!visited.Add(at.Name)) return false;
            FromLine? input = at.Froms.Where(f => !f.Disabled).FirstOrDefault(f => f.Input is "in" or "render_in");
            at = blocks.FirstOrDefault(b => b.Name == input?.Block);
        }

        return false;
    }

    /// <summary>Whether an effect has a window of its own and reads an arranged sound (the case the window is about, whatever its version).</summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    public static bool Applies(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        return Types.Contains(block.Type) && block.Parts.Count > 0 && !IsTimeline(block) && IsArranged(block, blocks, []);
    }

    /// <summary>
    /// The bars an effect plays, as (first bar, bars) of the song, or null when it plays over its whole input: no window of its own, a sound that is not arranged
    /// (the placed effect of 2026-12-09 reads its bars by <c>BuildEngine.InputShift</c>), or the reading of ample 1 and 2. From ample 3 such an effect is a placed
    /// effect like one on an instrument: its input is cut to these bars, it runs on them as its own take (so reverse, fade and the like work on its own bars) and the
    /// mixer places the take. With several parts the window runs from the first bar of the first part to the end of the last one.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static (int At, int Bars)? Of(BlockNode block, IReadOnlyList<BlockNode> blocks, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        if (!Applies(block, blocks) || IsLegacy(block, songVersion)) return null;
        int at = block.Parts.Min(p => p.At);
        return (at, block.Parts.Max(p => p.At + p.Length) - at);
    }

    /// <summary>
    /// Whether an effect plays without a window: the block's own <c>crop</c> line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).
    /// Read from the block's own parameters, never through a reader that fills in the template default (the default is the ample 3 word).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsLegacy(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "crop")?.Value;
        return IsLegacy(written, AmpleVersions.OfBlock(block, songVersion));
    }

    /// <summary>Whether a crop word (null or empty when not written) plays without a window in a block of <paramref name="blockVersion"/>.</summary>
    /// <param name="written">The value of the crop line as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static bool IsLegacy(string? written, int blockVersion)
    {
        string word = Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
        return word.Length > 0 ? word == Legacy : blockVersion < Since;
    }

    /// <summary>The step from ample 2 without the song (one block alone): every effect with a placement says the old reading.</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepNoWindow(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !Types.Contains(block.Type) || block.Parts.Count == 0 || block.Parameters.Any(p => p.Name == "crop") ? block : WithLegacy(block);
    }

    /// <summary>The step from ample 2: an effect with a placement that reads an arranged sound gets the old reading, written; any other block is left as it is (it sounds the same).</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepNoWindow(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        return block.Parameters.Any(p => p.Name == "crop") || !Applies(block, song.Blocks) ? block : WithLegacy(block);
    }

    private static BlockNode WithLegacy(BlockNode block) => AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("crop", Legacy, block.Line)]);
}
