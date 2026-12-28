namespace Ample.Language.Tests;

/// <summary>
/// The chord symbols of a midi-clip: ample 4 builds every quality in full, ample 3 knew the qualities up to 9 and played the others as a triad (Cmaj9 as C Eb G).
/// A clip of ample 3 keeps the old sound through the migration; the full reading has a test per symbol, against intervals worked out by hand.
/// </summary>
public sealed class ClipChordsTests
{
    private const string Player = "synth keys at 1 for 2 {\n  from tune.notes -> notes\n}\n\nmaster out {\n  from keys.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Song(string clipLines, int version) =>
        $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n\nmidi-clip tune at 1 for 2 {{\n{clipLines}}}\n\n" + Player;

    private static string? Param(BlockNode b, string name) => b.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim();

    // C3 = 48: the root of every symbol below is C, so the tones are 48 plus the intervals
    [Theory]
    [InlineData("C", new[] { 0, 4, 7 })]
    [InlineData("Cmaj", new[] { 0, 4, 7 })]
    [InlineData("CM", new[] { 0, 4, 7 })]
    [InlineData("Cm", new[] { 0, 3, 7 })]
    [InlineData("Cmin", new[] { 0, 3, 7 })]
    [InlineData("C-", new[] { 0, 3, 7 })]
    [InlineData("Cdim", new[] { 0, 3, 6 })]
    [InlineData("Caug", new[] { 0, 4, 8 })]
    [InlineData("C+", new[] { 0, 4, 8 })]
    [InlineData("C5", new[] { 0, 7 })]
    [InlineData("Csus2", new[] { 0, 2, 7 })]
    [InlineData("Csus4", new[] { 0, 5, 7 })]
    [InlineData("Csus", new[] { 0, 5, 7 })]
    [InlineData("C7sus4", new[] { 0, 5, 7, 10 })]
    [InlineData("C9sus4", new[] { 0, 5, 7, 10, 14 })]
    [InlineData("C6", new[] { 0, 4, 7, 9 })]
    [InlineData("Cm6", new[] { 0, 3, 7, 9 })]
    [InlineData("C69", new[] { 0, 4, 7, 9, 14 })]
    [InlineData("Cm69", new[] { 0, 3, 7, 9, 14 })]
    [InlineData("Cadd9", new[] { 0, 4, 7, 14 })]
    [InlineData("Cmadd9", new[] { 0, 3, 7, 14 })]
    [InlineData("Cadd11", new[] { 0, 4, 7, 17 })]
    [InlineData("C7", new[] { 0, 4, 7, 10 })]
    [InlineData("Cmaj7", new[] { 0, 4, 7, 11 })]
    [InlineData("CM7", new[] { 0, 4, 7, 11 })]
    [InlineData("Cm7", new[] { 0, 3, 7, 10 })]
    [InlineData("Cmin7", new[] { 0, 3, 7, 10 })]
    [InlineData("CmMaj7", new[] { 0, 3, 7, 11 })]
    [InlineData("Cm7b5", new[] { 0, 3, 6, 10 })]
    [InlineData("Cdim7", new[] { 0, 3, 6, 9 })]
    [InlineData("C7b5", new[] { 0, 4, 6, 10 })]
    [InlineData("C7#5", new[] { 0, 4, 8, 10 })]
    [InlineData("Caug7", new[] { 0, 4, 8, 10 })]
    [InlineData("C9", new[] { 0, 4, 7, 10, 14 })]
    [InlineData("Cmaj9", new[] { 0, 4, 7, 11, 14 })]
    [InlineData("Cm9", new[] { 0, 3, 7, 10, 14 })]
    [InlineData("C7b9", new[] { 0, 4, 7, 10, 13 })]
    [InlineData("C7#9", new[] { 0, 4, 7, 10, 15 })]
    [InlineData("Cmaj7#11", new[] { 0, 4, 7, 11, 18 })]
    [InlineData("C11", new[] { 0, 4, 7, 10, 14, 17 })]
    [InlineData("Cm11", new[] { 0, 3, 7, 10, 14, 17 })]
    [InlineData("C13", new[] { 0, 4, 7, 10, 14, 21 })]
    [InlineData("Cmaj13", new[] { 0, 4, 7, 11, 14, 21 })]
    [InlineData("Cm13", new[] { 0, 3, 7, 10, 14, 21 })]
    public void Every_quality_builds_its_whole_chord(string symbol, int[] intervals)
    {
        Assert.Equal(intervals.Select(i => 48 + i), ClipChords.Tones(symbol, legacy: false));
        Assert.True(ClipChords.IsChord(symbol));
    }

    [Fact]
    public void Every_quality_of_the_table_has_a_case_above()
    {
        HashSet<string> tested = typeof(ClipChordsTests).GetMethod(nameof(Every_quality_builds_its_whole_chord))!
            .GetCustomAttributes(typeof(InlineDataAttribute), false).Cast<InlineDataAttribute>()
            .Select(a => ((string)a.GetData(null!).Single()[0])[1..]).ToHashSet(StringComparer.Ordinal);
        Assert.All(NoteTheory.Qualities, q => Assert.Contains(q.Suffix, tested));
    }

    [Theory]
    [InlineData("Cmaj9", new[] { 48, 51, 55 })]    // the bug: a minor triad for a major chord
    [InlineData("Dbmaj9", new[] { 49, 52, 56 })]
    [InlineData("Cmaj7#11", new[] { 48, 51, 55 })]
    [InlineData("Gm9", new[] { 55, 58, 62 })]
    [InlineData("Gm11", new[] { 55, 58, 62 })]
    [InlineData("D7sus4", new[] { 50, 54, 57 })]
    [InlineData("Ab5", new[] { 56, 60, 63 })]
    [InlineData("C13", new[] { 48, 52, 55 })]
    public void The_old_reading_plays_what_ample_3_played(string symbol, int[] tones)
    {
        Assert.Equal(tones, ClipChords.Tones(symbol, legacy: true));
        Assert.True(ClipChords.ReadsDifferently(symbol));
    }

    [Theory]
    [InlineData("Am")]
    [InlineData("F")]
    [InlineData("Bbm7")]
    [InlineData("Cmaj7")]
    [InlineData("Dsus4")]
    [InlineData("C9")]
    [InlineData("Cadd9")]
    [InlineData("C/E")]
    [InlineData("Am/G")]
    [InlineData("F#m7b5")]
    public void A_chord_ample_3_knew_sounds_the_same_in_both_readings(string symbol) => Assert.False(ClipChords.ReadsDifferently(symbol));

    [Fact]
    public void A_slash_chord_with_a_new_quality_puts_its_bass_lowest()
    {
        Assert.Equal([52, 55, 59, 60, 62], ClipChords.Tones("Cmaj9/E", legacy: false));   // E lowest, C and D an octave up: an inversion
        Assert.Equal([42, 48, 52, 55, 59, 62], ClipChords.Tones("Cmaj9/F#", legacy: false));   // F# is no tone of the chord: an extra bass note below
    }

    [Fact]
    public void A_symbol_that_is_no_chord_plays_the_triad_of_its_root_and_maj_is_not_minor()
    {
        Assert.Equal([48, 52, 55], ClipChords.Tones("Cmaj7b13", legacy: false));
        Assert.Equal([48, 51, 55], ClipChords.Tones("Cmb13", legacy: false));
        Assert.False(ClipChords.IsChord("Cmaj7b13"));
    }

    [Fact]
    public void The_clip_notes_follow_the_reading()
    {
        string? full = ClipShorthand.ClipNotes(null, "Cmaj9", 1, ClipBars.Of(4), null, false, longNotes: false, legacyChords: false);
        string? old = ClipShorthand.ClipNotes(null, "Cmaj9", 1, ClipBars.Of(4), null, false, longNotes: false, legacyChords: true);
        Assert.Equal("1:0:4:48:96 1:0:4:52:96 1:0:4:55:96 1:0:4:59:96 1:0:4:62:96", full);
        Assert.Equal("1:0:4:48:96 1:0:4:51:96 1:0:4:55:96", old);
    }

    [Fact]
    public void The_step_from_ample_3_writes_the_old_word_only_where_the_chords_change()
    {
        BlockNode Built(string lines, int version) => AmpleVersions.ForBuild(Parse(Song(lines, version))).Blocks.Single(b => b.Name == "tune");
        Assert.Equal(ClipChords.Legacy, Param(Built("  chords \"Cmaj9 F\"\n", 3), ClipChords.Parameter));
        Assert.Null(Param(Built("  chords \"Am F C G7\"\n", 3), ClipChords.Parameter));
        Assert.Null(Param(Built("  melody \"c4:1 d4:1\"\n  chords \"Cmaj9\"\n", 3), ClipChords.Parameter));   // a melody wins: the chords are not heard
        Assert.Equal(ClipChords.Full, Param(Built("  chords \"Cmaj9\"\n  chord-symbols full\n", 3), ClipChords.Parameter));
        Assert.Null(Param(Built("  chords \"Cmaj9 F\"\n", 4), ClipChords.Parameter));
    }

    [Fact]
    public void The_migration_asks_about_a_clip_with_changed_chords_and_names_both_sounds()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song("  chords \"Cmaj9 F\"\n", 3), Corpus.Spec);
        SoundChoice choice = Assert.Single(plan.Choices, c => c.Step.Key == "ClipChords.FullFrom");
        Assert.Contains("Cmaj9 plays C E G B D; ample 3 played C D# G", choice.Question, StringComparison.Ordinal);
    }

    [Fact]
    public void The_identity_of_a_take_changes_only_for_a_clip_that_sounds_different()
    {
        BlockNode Tune(string lines, int version) => AmpleVersions.ForBuild(Parse(Song(lines, version))).Blocks.Single(b => b.Name == "tune");
        static bool Says(BlockNode b) => ClipChords.Identity(b, b.Parameters).Any(p => p.Name == ClipChords.Parameter);
        Assert.True(Says(Tune("  chords \"Cmaj9 F\"\n", 4)));          // the new sound needs a new take
        Assert.False(Says(Tune("  chords \"Cmaj9 F\"\n", 3)));         // the old sound keeps the old take
        Assert.False(Says(Tune("  chords \"Am F\"\n", 4)));            // the same sound in both readings keeps the take
    }

    [Fact]
    public void A_name_that_is_no_chord_warns_with_L016_and_a_chord_does_not()
    {
        Diagnostic warning = Assert.Single(Parse(Song("  chords \"Am Cmaj7b13 F\"\n", 4)).Diagnostics, d => d.Code == "L016");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("\"Cmaj7b13\" is not a chord symbol", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(Song("  chords \"Am Cmaj9 Gm11 D7sus4 Ab5 C/E\"\n", 4)).Diagnostics, d => d.Code == "L016");
    }
}
