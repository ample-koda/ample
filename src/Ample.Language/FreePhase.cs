namespace Ample.Language;

/// <summary>
/// The phase of a free LFO (<c>lfo 1 { retrigger free }</c>) and of a free oscillator or operator (<c>phase-mode free</c>) in a synth and a sampler. The templates say they run on the clock of
/// the song. Up to ample 3 they counted from the first bar of the block, so a clip that began in bar 4 sounded as one that began in bar 1. From ample 4 on they count from bar 1 of the song, also
/// with later tempos and meters (<c>free-phase song</c>, the default); <c>free-phase ample-legacy-v0.3.2</c> keeps the old count for one block. A range of the song has the phase of the whole.
/// The browser twin is <c>freePhaseFrom</c> in <c>web/lib/sound-words.mjs</c>.
/// </summary>
public static class FreePhase
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "free-phase";

    /// <summary>The word for a phase on the clock of the song (the default from ample 4 on).</summary>
    public const string Song = "song";

    /// <summary>The word that keeps the count of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing runs its free phases on the clock of the song.</summary>
    public const int SongFrom = 4;

    /// <summary>The rule. The block alone says whether it has a free phase; the song says whether it starts after bar 1.
    /// The take is named after the bar it starts at (<see cref="OriginIn"/>), not after the word.</summary>
    public static readonly SoundWord Word = new(Parameter, Song, Legacy, SongFrom, new HashSet<string>(StringComparer.Ordinal) { "synth", "sampler" }, HasFreePhase)
    {
        NamesTheTake = false,
        DiffersInSong = (block, song) => BlockOrigin.Of(block, song.Blocks, song.Version) > 1,
    };

    /// <summary>Whether a block has a free LFO, oscillator or operator in its sections.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it has one.</returns>
    public static bool HasFreePhase(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters)
            .Any(p => p.Name is "retrigger" or "phase-mode" && Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim() == "free");
    }

    /// <summary>The bar a block starts at when its free phases count from the song and that is not bar 1: what its take is named after. Null for every other block.</summary>
    /// <param name="block">The block as the build reads it (through the steps).</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>The bar, or null.</returns>
    public static int? OriginIn(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        if (!Word.Types.Contains(block.Type) || Word.IsLegacy(block) || !HasFreePhase(block)) return null;
        int origin = BlockOrigin.Of(block, blocks, AmpleVersions.Current);
        return origin > 1 ? origin : null;
    }
}
