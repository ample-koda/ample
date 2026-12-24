namespace Ample.Language;

/// <summary>
/// The bar in which a <c>sequencer</c> counts the notes, bends and controllers of its channels (one rule for the build, the live twin, the browser twin and the
/// migration). <c>meter song</c> (ample 4) counts bars of the song's meter: three quarters in 3/4, three and a half in 7/8. Before ample 4 a tone, sample or
/// llama channel squeezed four quarters into every bar, so in 3/4 beat 1 came at three quarters of a beat, while a gm channel of the same pattern was right from
/// ample 3 on. <c>meter ample-legacy-v0.3.0</c> keeps that reading, and <c>meter ample-legacy-v0.2.2</c> the one of ample 1 and 2, where the gm channels counted
/// four quarters as well. In 4/4 all three are the same. Drum grids and strums always followed the meter.
/// </summary>
public static class SequencerMeter
{
    /// <summary>The word of the bar of the song's meter (the default from ample 4 on).</summary>
    public const string Song = "song";

    /// <summary>The word that keeps the reading of ample 1 and 2: four quarters in every bar, in every channel.</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The word that keeps the reading of ample 3: four quarters in every bar, but the notes of a gm channel in the song's meter.</summary>
    public const string Legacy030 = "ample-legacy-v0.3.0";

    /// <summary>The version from which a sequencer without a meter line counts bars of the song's meter.</summary>
    public const int SongFrom = 4;

    /// <summary>The block types the word belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "sequencer" };

    /// <summary>
    /// Whether a sequencer counts bars of the song's meter: its own <c>meter</c> line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).
    /// Read from the block's own parameters, never through a reader that fills in the template default (the default is the ample 4 word).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool FollowsSong(BlockNode block, int songVersion)
    {
        string word = WordOf(block);
        return word.Length > 0 ? word is not (Legacy or Legacy030) : AmpleVersions.OfBlock(block, songVersion) >= SongFrom;
    }

    /// <summary>Whether the block says that its gm channels count four quarters in every bar as well (the reading of ample 1 and 2).</summary>
    /// <param name="block">The block.</param>
    public static bool GmLegacy(BlockNode block) => WordOf(block) == Legacy;

    /// <summary>The length of a bar of the channels in micro-beats (millionths of a quarter): the song's when the block follows it, else 4,000,000.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="beatsPerBar">The quarters of a bar of the song (<c>RenderRequest.BeatsPerBar</c>); every meter gives a whole number of micro-beats.</param>
    public static long BarMicrobeats(BlockNode block, int songVersion, double beatsPerBar)
    {
        (long quarters, long over) = BarOf(block, songVersion, beatsPerBar);
        return quarters * NotePipeline.Beat / over;
    }

    /// <summary>The quarters of a bar of the channels as an exact fraction (7 over 2 in 7/8).</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="beatsPerBar">The quarters of a bar of the song.</param>
    public static (long Quarters, long Over) BarOf(BlockNode block, int songVersion, double beatsPerBar) =>
        FollowsSong(block, songVersion) ? MidiMeter.Fraction(beatsPerBar) : (4, 1);

    /// <summary>The step from ample 2: a sequencer without a meter line keeps the bar of ample 1 and 2, in a song whose bar is not four quarters.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(song);
        // a person who takes the new sound for this block (a sound choice of ample 4) gets it whole: no old word from this step either
        return song.FourBeats || song.NewSound?.Invoke(block) == true ? block : Keep(block, Legacy);
    }

    /// <summary>The step from ample 2 when the song is not known (it reads the same in 4/4).</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block) => Keep(block, Legacy);

    /// <summary>The step from ample 3: a sequencer without a meter line keeps the bar of ample 3, in a song whose bar is not four quarters.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepLegacy030(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(song);
        return song.FourBeats ? block : Keep(block, Legacy030);
    }

    /// <summary>The step from ample 3 when the song is not known (it reads the same in 4/4).</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy030(BlockNode block) => Keep(block, Legacy030);

    private static BlockNode Keep(BlockNode block, string word)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "meter")) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("meter", word, block.Line)]);
    }

    private static string WordOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "meter")?.Value;
        return Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
    }
}
