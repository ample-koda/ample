namespace Ample.Language;

/// <summary>
/// The end of an echo after a short sound. An effect without a placement lasts as long as the block that feeds it, so up to ample 3 the build cut a delay, a reverb, a convolution or a
/// galactic off at the last bar of a short clip, while live play let it ring. From ample 4 on such an effect runs on until its sound is gone (<c>ring-out on</c>, the default);
/// <c>ring-out ample-legacy-v0.3.2</c> keeps the cut. How long it runs is <c>EchoRingLength</c> in the engine. The browser has no twin: it plays one block over the bars it is given.
/// </summary>
public static class EchoRing
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "ring-out";

    /// <summary>The word for an echo that rings out (the default from ample 4 on).</summary>
    public const string On = "on";

    /// <summary>The word that keeps the cut of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing rings out.</summary>
    public const int RingsFrom = 4;

    /// <summary>The block types that ring on after their input ends.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "delay", "reverb", "convolution", "galactic" };

    // what may read a longer sound: it sums it on the time of the song, or works frame by frame and is as long as its input. Any other block (join, crossfade, reverse, stretch, fade,
    // chop) works with the whole length of what it reads, and a longer echo would move or stretch the rest of the song
    private static readonly HashSet<string> Follows = new(StringComparer.Ordinal)
    {
        "mixer", "bus", "master", "send", "follow",
        "delay", "reverb", "convolution", "galactic",
        "volume", "eq", "peq", "filter", "compressor", "limiter", "gate", "deesser", "duck", "distortion", "bitcrusher", "chorus", "flanger", "phaser", "tremolo", "width", "pan",
        "tape", "ringmod", "mda-leslie", "mda-loudness", "mda-subsynth", "meter", "normalize", "pitch",
    };

    /// <summary>Whether a line of a block is the <c>ring-out</c> line. It is left out of the identity of a take: the bars of the take say it.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    /// <returns>True when it is.</returns>
    public static bool IsLine(string type, string name) => name == Parameter && Types.Contains(type);

    /// <summary>
    /// Whether the end of the block is its own to choose: it has no placement and no length, it reads a sound that is not on the time of the song, and everything that reads it can take a
    /// longer one.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>True when the two readings can differ.</returns>
    public static bool Applies(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        return IsOpen(block) && ReadsAudio(block) && !EffectWindow.IsArranged(block, blocks, []) && MayGrow(block, blocks, []);
    }

    /// <summary>Whether the block rings out: its own line decides, else its version, and only where it <see cref="Applies"/>.</summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it does.</returns>
    public static bool Rings(BlockNode block, IReadOnlyList<BlockNode> blocks, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && SaysOn(block, songVersion) && Applies(block, blocks);
    }

    /// <summary>Whether the block's own line, else its version, lets it ring out.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True for the reading of ample 4.</returns>
    public static bool SaysOn(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string word = Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value ?? string.Empty).Trim().Trim('"').Trim();
        return word.Length > 0 ? word != Legacy : AmpleVersions.OfBlock(block, songVersion) >= RingsFrom;
    }

    /// <summary>Whether a song may have such a block (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may be.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => Types.Any(type => line.Contains(type, StringComparison.Ordinal)));
    }

    /// <summary>The step from ample 3 without the song: every such block without a length gets the old word.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !IsOpen(block) || block.Parameters.Any(p => p.Name == Parameter)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    /// <summary>The step from ample 3: a block whose end the two readings can play differently gets the old word.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(song);
        return IsOpen(block) && Applies(block, song.Blocks) ? KeepLegacy(block) : block;
    }

    private static bool IsOpen(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && HasNoLength(block);
    }

    internal static bool HasNoLength(BlockNode block) => block.Parts.Count == 0 && !block.Parameters.Any(p => p.Name == "bars");

    // the first input that counts for the length is a sound (not the seams of a region, not a render)
    private static bool ReadsAudio(BlockNode block) => block.Froms.FirstOrDefault(f => !f.Disabled)?.Input == "in";

    internal static bool MayGrow(BlockNode block, IReadOnlyList<BlockNode> blocks, HashSet<string> visited)
    {
        if (!visited.Add(block.Name)) return true;
        if (FadesAtItsEnd(block)) return false;
        foreach (BlockNode reader in blocks.Where(b => !b.Skipped && !b.Flags.Contains("disabled") && b.Froms.Any(f => !f.Disabled && f.Block == block.Name)))
        {
            if (EffectWindow.IsTimeline(reader) || reader.Type == "follow") continue;   // on the time of the song, or a control
            if (!Follows.Contains(reader.Type) || !HasNoLength(reader) || !MayGrow(reader, blocks, visited)) return false;
        }

        return true;
    }

    private static bool FadesAtItsEnd(BlockNode block) => block.Parameters.Any(p => p.Value.TrimStart('"', ' ').StartsWith("fadeout", StringComparison.Ordinal));
}
