namespace Ample.Language.Tests;

/// <summary>A lone | in a melody: a bar line that takes no time from ample 4 (AMP1159 off a bar line), a rest of one beat before it (AMP1160); any other word that is no note is AMP1158.</summary>
public sealed class MelodyBarLineTests
{
    private static string Song(int ample, string melody) =>
        $"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\nmidi-clip tune at 1 for 2 {{\n  melody \"{melody}\"\n}}\n";

    private static List<Diagnostic> Codes(string text) => [.. Parser.Parse(text, Corpus.Spec).Diagnostics.Where(d => d.Code is "AMP1158" or "AMP1159" or "AMP1160")];

    private static AmpleDocument Doc(string text) => Parser.Parse(text, Corpus.Spec);

    private static string MelodyOf(AmpleDocument doc) => doc.Blocks.Single(b => b.Type == "midi-clip").Parameters.Single(p => p.Name == "melody").Value.Trim((char)34);

    [Fact]
    public void A_bar_line_takes_no_time_in_the_reading()
    {
        Assert.Equal(8, ClipShorthand.MelodyBeats("c4:4 | d4:4"));
        (int Bar, int Pitch, double Beat, double Beats, int Velocity) d = ClipShorthand.MelodyWithVelocity("c4:4 | d4:4", 1, 2).Last();
        Assert.Equal((2, 62, 0.0), (d.Bar, d.Pitch, d.Beat));
    }

    [Theory]
    [InlineData(4, 8.0)]
    [InlineData(3, 9.0)]
    [InlineData(1, 9.0)]
    public void The_raw_reading_of_a_melody_is_by_the_ample_of_the_clip(int ample, double beats)
    {
        // no upgrade step in between: the reading itself keeps the sound of an old song
        BlockNode clip = Doc(Song(ample, "c4:4 | d4:4")).Blocks.Single(b => b.Type == "midi-clip");
        bool legacy = ClipShorthand.IsLegacyBarLine(clip, ample);
        Assert.Equal(beats, ClipShorthand.MelodyBeats("c4:4 | d4:4", legacyBarLine: legacy));
        (int Bar, int Pitch, double Beat, double Beats, int Velocity) d = ClipShorthand.MelodyWithVelocity("c4:4 | d4:4", 1, 3, 4.0, legacyBarLine: legacy).Last();
        Assert.Equal(legacy ? (2, 1.0) : (2, 0.0), (d.Bar, d.Beat));
        Assert.Equal(ample < 4, ClipShorthand.WordKind("|", legacy) == ClipShorthand.MelodyWordKind.Unknown);
    }

    [Fact]
    public void A_bar_line_on_a_bar_line_is_quiet_in_ample_4()
    {
        Assert.Empty(Codes(Song(4, "c4:4 | d4:4")));
    }

    [Fact]
    public void A_bar_line_off_a_bar_line_warns_and_names_the_bar()
    {
        Diagnostic d = Assert.Single(Codes(Song(4, "c4:1 | d4:1")));
        Assert.Equal("AMP1159", d.Code);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("bar 1", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_word_is_an_error_from_ample_4()
    {
        Diagnostic d = Assert.Single(Codes(Song(4, "c4:1 c:1 d4:2")));
        Assert.Equal("AMP1158", d.Code);
        Assert.Equal(Severity.Error, d.Severity);
    }

    [Fact]
    public void An_old_song_keeps_the_rest_of_one_beat_and_is_warned()
    {
        string text = Song(3, "c4:3 | d4:4");
        Diagnostic d = Assert.Single(Codes(text));
        Assert.Equal(("AMP1160", Severity.Warning), (d.Code, d.Severity));
        string carried = MelodyOf(AmpleVersions.ForBuild(Doc(text)));
        Assert.Equal("c4:3 r d4:4", carried);
        Assert.Equal(8, ClipShorthand.MelodyBeats(carried));
        Assert.Equal(Severity.Warning, Assert.Single(Codes(Song(3, "c4:1 c:1"))).Severity);
    }

    [Fact]
    public void A_note_without_an_octave_is_an_unknown_word_for_every_reader()
    {
        Assert.Equal(ClipShorthand.MelodyWordKind.Unknown, ClipShorthand.WordKind("c"));
        Assert.Equal(ClipShorthand.MelodyWordKind.Unknown, ClipShorthand.WordKind("|:2"));
        Assert.Equal(ClipShorthand.MelodyWordKind.Note, ClipShorthand.WordKind("f#3:2"));
        Assert.Equal(ClipShorthand.MelodyWordKind.Rest, ClipShorthand.WordKind("r:2"));
        Assert.Equal(ClipShorthand.MelodyWordKind.Dynamic, ClipShorthand.WordKind("mf"));
        Assert.Equal(ClipShorthand.MelodyWordKind.Hairpin, ClipShorthand.WordKind("<"));
    }
}
