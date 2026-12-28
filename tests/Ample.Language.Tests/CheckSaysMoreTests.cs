namespace Ample.Language.Tests;

/// <summary>What the check of a song says about a range, a chord and the bars of a curve (#3338, #3399, #3401, #3405, #3407). None of it changes a sound.</summary>
public sealed class CheckSaysMoreTests
{
    private static Diagnostic[] Check(string blocks, string code, int ample = 4) =>
        [.. Parser.Parse($"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\n{blocks}", Corpus.Spec).Diagnostics.Where(d => d.Code == code)];

    [Theory]
    [InlineData("vowel 400", 1)]
    [InlineData("vowel auto(1:400, 4:20)", 1)]
    [InlineData("voice -5", 1)]
    [InlineData("mouth 101", 1)]
    [InlineData("vowel 100", 0)]
    [InlineData("vowel a", 0)]
    [InlineData("vowel auto(1:0, 4:100)", 0)]
    public void The_shape_of_a_delay_llama_has_a_range(string line, int warned)
    {
        foreach (int ample in new[] { 1, 3, 4 })
        {
            Diagnostic[] found = Check($"delay-llama l {{\n  {line}\n}}", "AMP2021", ample);
            Assert.Equal(warned, found.Length);
            Assert.All(found, d => Assert.Equal(Severity.Warning, d.Severity));
        }
    }

    // a range in a template is checked, or stands on the list with its reason: a new parameter does not slip through
    [Fact]
    public void Every_range_of_a_template_is_checked_or_says_why_not()
    {
        string[] missed = [.. Corpus.Spec.Templates.SelectMany(t => t.Value.ParameterSpecs.Values
            .Where(p => (p.Min is not null || p.Max is not null) && !CheckedRanges.Applies(t.Key, p)).Select(p => $"{t.Key} {p.Name}")).Order(StringComparer.Ordinal)];
        Assert.Equal(CheckedRanges.NotHere.Keys.Order(StringComparer.Ordinal), missed);
    }

    [Theory]
    [InlineData("semitones auto(1:0, 4:48)\n  range 48", 0)]     // half of the range
    [InlineData("semitones auto(1:-100, 4:100)\n  range 12", 0)]
    [InlineData("semitones auto(1:0, 4:120)\n  range 12", 1)]
    [InlineData("semitones auto(1:0, 4:36)", 0)]                 // without range the points are semitones, up to 48
    [InlineData("semitones auto(1:0, 4:60)", 1)]
    [InlineData("semitones 30", 1)]
    [InlineData("semitones 30\n  range 48", 1)]                  // range is only for a curve
    [InlineData("semitones 24", 0)]
    public void The_points_of_a_pitch_curve_have_a_scale_of_their_own(string lines, int warned) =>
        Assert.Equal(warned, Check($"pitch p {{\n  {lines}\n}}", "AMP2021").Length);

    private static string Following(string points, int at = 9) =>
        $"synth lead at {at} for 24 {{\n  wave saw\n}}\n\nvolume fx {{\n  gain {points}\n  from lead.audio -> audio\n}}\n";

    [Fact]
    public void A_curve_that_may_be_in_bars_of_the_song_is_a_note_with_the_bar_and_the_curve_that_is_meant()
    {
        Diagnostic d = Assert.Single(Check(Following("auto(13:0, 16.5:-30 dB)"), "AMP1161"));
        Assert.Equal(Severity.Info, d.Severity);
        Assert.Contains("Bar 13 of gain is bar 21 of the song", d.Message, StringComparison.Ordinal);
        Assert.Contains("where lead starts (bar 9)", d.Message, StringComparison.Ordinal);
        Assert.Contains("auto(5:0, 8.5:-30 dB)", d.Hint, StringComparison.Ordinal);
        Assert.Equal("auto(5:0, 8.5:-30 dB)", d.Fix?.Text);
        Assert.Empty(Check(Following("auto(5:0, 8.5:-30 dB)"), "AMP1161"));
    }

    [Theory]
    [InlineData("auto(1:0, 16:-30)", 9)]      // from bar 1 of the block
    [InlineData("auto(13:0, 16:-30)", 1)]     // the block starts at bar 1: the bars are the same
    [InlineData("auto(20s:0, 24s:-30)", 9)]   // seconds
    [InlineData("auto(30:0, 40:-30)", 9)]     // beyond the block: that is AMP2264
    [InlineData("-3", 9)]
    public void Another_curve_gets_no_note(string points, int at) => Assert.Empty(Check(Following(points, at), "AMP1161"));

    [Fact]
    public void A_curve_after_a_mixer_or_in_a_placed_block_gets_no_note()
    {
        const string mixed = "synth s at 5 for 8 {\n  wave saw\n}\n\nmixer m {\n  from s.audio -> audio1\n}\n\nvolume v {\n  gain auto(5:0, 9:-30)\n  from m.audio -> audio\n}\n";
        Assert.Empty(Check(mixed, "AMP1161"));
        Assert.Empty(Check("filter f at 3 for 8 {\n  cutoff auto(3:200, 5:900)\n}\n", "AMP1161"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_chord_with_a_length_is_named_and_a_ninth_is_a_chord(int ample)
    {
        Diagnostic d = Assert.Single(Check("midi-clip a {\n  chords Am Em:3 C Am9 C#m9\n  bars 5\n}\n", "L016", ample));
        Assert.Contains("Em:3", d.Message, StringComparison.Ordinal);
        Assert.Contains("takes no length", d.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void A_minor_ninth_plays_five_tones_from_ample_4_and_the_triad_of_before_in_an_older_song()
    {
        Assert.Equal(5, ClipChords.Tones("Am9", legacy: false).Length);
        Assert.Equal(3, ClipChords.Tones("Am9", legacy: true).Length);
    }
}
