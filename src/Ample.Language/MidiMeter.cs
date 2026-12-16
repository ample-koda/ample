namespace Ample.Language;

/// <summary>
/// The bar of the notes a <c>midi</c> block hands on and a <c>gm</c> block plays (one rule for the build, Pulse, the browser twin and the migration):
/// <c>meter song</c> (ample 3) cuts and reads the notes in bars of the song's meter (three quarters in 3/4, three and a half in 7/8), so an instrument after
/// <c>midi.notes</c> plays each note at its time and a <c>gm</c> fed by a clip plays beat 2 of a 3/4 bar on beat 2; <c>meter ample-legacy-v0.2.2</c> keeps the
/// bar of four quarters of ample 1 and 2 in every meter (in 3/4 the notes of a midi block moved a beat later each bar, a gm squeezed four quarters into the bar).
/// In 4/4 both are the same. A block that says nothing reads the bar of its version.
/// </summary>
public static class MidiMeter
{
    /// <summary>The word of the bar of the song's meter (the default from ample 3 on).</summary>
    public const string Song = "song";

    /// <summary>The word of the bar of four quarters of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which a block without a meter line reads bars of the song's meter.</summary>
    public const int SongSince = 3;

    /// <summary>The block types the meter belongs to: the midi block (its note output) and the SoundFont players of notes (gm, and midi-render fed notes).</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "midi", "gm", "midi-render" };

    /// <summary>
    /// Whether a block reads bars of the song's meter: the block's own <c>meter</c> line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).
    /// Read from the block's own parameters, never through a reader that fills in the template default (the default is the ample 3 word).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool FollowsSong(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "meter")?.Value;
        return FollowsSong(written, AmpleVersions.OfBlock(block, songVersion));
    }

    /// <summary>Whether a meter word (null or empty when not written) reads bars of the song's meter in a block of <paramref name="blockVersion"/>.</summary>
    /// <param name="written">The value of the meter line as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static bool FollowsSong(string? written, int blockVersion)
    {
        string word = Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
        return word.Length > 0 ? word != Legacy : blockVersion >= SongSince;
    }

    /// <summary>
    /// The quarters of one bar of the notes as an exact fraction (numerator, denominator a power of two): the song's beats per bar when the block follows the
    /// song, else 4 over 1. A meter is 1 to 16 over 2, 4, 8 or 16 (AMP1120), so the denominator is at most 4.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="beatsPerBar">The quarters of a bar of the song (<c>RenderRequest.BeatsPerBar</c>).</param>
    public static (long Quarters, long Over) BarOf(BlockNode block, int songVersion, double beatsPerBar) =>
        FollowsSong(block, songVersion) ? Fraction(beatsPerBar) : (4, 1);

    /// <summary>A number of quarters as a fraction with a power of two below (3.5 is 7 over 2); a value that is not such a fraction (none of the meters) is 4 over 1.</summary>
    /// <param name="quarters">The quarters.</param>
    public static (long Quarters, long Over) Fraction(double quarters)
    {
        for (long over = 1; over <= 64; over *= 2)
        {
            double scaled = quarters * over;
            if (scaled >= 1 && scaled <= 1 << 20 && scaled == Math.Floor(scaled)) return ((long)scaled, over);
        }

        return (4, 1);
    }

    /// <summary>
    /// The step from ample 2: a midi, gm or midi-render block with no meter line gets the legacy word written, in a song whose bar is not four quarters (in 4/4 the two
    /// bars are the same, so nothing is written there).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(song);
        return song.FourBeats ? block : KeepLegacy(block);
    }

    /// <summary>The step when the song is not known: the legacy word is written into every midi, gm and midi-render block that says nothing (it reads the same in 4/4).</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "meter")) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("meter", Legacy, block.Line)]);
    }
}
