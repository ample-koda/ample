namespace Ample.Serendipity.Tests;

/// <summary>The melody and chords model of the melody editor (plan I3), twin of web/lib/melody-model.mjs: read, change, write back without losing words.</summary>
[Collection(MeasuredAlone.Name)]
public sealed class MelodyTextTests
{
    [Fact]
    public void A_bar_line_takes_no_time_and_a_typo_is_still_a_problem()
    {
        Melody m = MelodyText.ParseMelody("c4:4 | d4:4");
        Assert.True(m.Ok);
        Assert.Equal(4, m.Notes[1].At);
        Assert.False(MelodyText.ParseMelody("c4:1 c:1").Ok);
    }

    [Fact]
    public void A_melody_is_read_with_its_rests_marks_and_velocities_and_written_back_the_same()
    {
        const string Text = "\"mp c4:1 d4:1 e4:2 r:1 g4:0.5 a4:0.5 ff c5:4:110 r:2\"";
        Melody m = MelodyText.ParseMelody(Text);
        Assert.True(m.Ok);
        Assert.Equal([60, 62, 64, 67, 69, 72], m.Notes.Select(n => n.Midi));
        Assert.Equal(5, m.Notes[3].At);
        Assert.Equal(110, m.Notes[5].Velocity);
        Assert.Equal(2, m.TrailingRest);
        Assert.Equal(64, MelodyText.EffectiveVelocity(m.Notes[0], m.Marks));
        Assert.Equal("mp c4:1 d4:1 e4:2 r:1 g4:0.5 a4:0.5 ff c5:4:110 r:2", MelodyText.Melody(m.Notes, m.Marks, m.TrailingRest));
    }

    [Fact]
    public void A_drawn_note_in_a_gap_takes_the_rest_and_the_marks_stay_before_their_note()
    {
        Melody m = MelodyText.ParseMelody("c4:1 r:2 f p g4:1");
        MelodyNote added = new(64, 1.5, 0.5, null);
        Assert.False(MelodyText.Overlaps(m.Notes, added.At, added.Length));
        Assert.True(MelodyText.Overlaps(m.Notes, 0.5, 1));
        Assert.Equal(1.5, MelodyText.Room(m.Notes, 1.5, 10));
        Assert.Equal("c4:1 r:0.5 e4:0.5 r:1 f p g4:1", MelodyText.Melody([.. m.Notes, added], m.Marks));
    }

    [Fact]
    public void A_word_that_is_not_understood_makes_the_melody_read_only()
    {
        Melody m = MelodyText.ParseMelody("c4:1 x9 d4");
        Assert.False(m.Ok);
        Assert.Contains("x9", m.Problem, StringComparison.Ordinal);
        Assert.False(MelodyText.ParseMelody("c4:1:99999999999999999999").Ok);   // a velocity of twenty digits is a problem, not an exception
    }

    [Fact]
    public void Note_names_and_numbers_go_both_ways()
    {
        Assert.Equal(60, MelodyText.MidiOf("c4"));
        Assert.Equal(70, MelodyText.MidiOf("bb4"));
        Assert.Equal(61, MelodyText.MidiOf("C#4"));
        Assert.Null(MelodyText.MidiOf("h4"));
        Assert.Equal("c#4", MelodyText.NameOf(61));
        Assert.Equal("b-1", MelodyText.NameOf(11));
    }

    [Fact]
    public void Chords_are_read_per_bar_with_shared_bars_and_slash_bass_and_unknown_words_are_kept()
    {
        IReadOnlyList<IReadOnlyList<ChordWord>> bars = MelodyText.ParseChords("\"Am F C/E G7.Gsus4 Xyz\"");
        Assert.Equal(5, bars.Count);
        Assert.Equal(2, bars[3].Count);
        Assert.Equal("E", bars[2][0].Bass);
        Assert.Equal("Xyz", bars[4][0].Raw);
        Assert.Equal("Am F C/E G7.Gsus4 Xyz", MelodyText.Chords(bars));
        Assert.Equal([9, 0, 4], MelodyText.ChordClasses(bars[0][0]));
        Assert.Equal([4, 0, 7], MelodyText.ChordClasses(bars[2][0]));   // the bass first
        Assert.Equal([7, 11, 2, 5], MelodyText.ChordClasses(bars[3][0]));
        Assert.Empty(MelodyText.ChordClasses(bars[4][0]));
    }

    [Fact]
    public void A_value_stays_quoted_when_it_was_and_is_quoted_when_it_has_spaces()
    {
        Assert.Equal("\"c4:1 d4:1\"", MelodyText.Quote("c4:1 d4:1", quoted: false));
        Assert.Equal("Am", MelodyText.Quote("Am", quoted: false));
        Assert.Equal("\"Am\"", MelodyText.Quote("Am", quoted: true));
        Assert.True(MelodyText.IsQuoted("\"Am F\""));
    }

    [Fact]
    public void The_root_and_quality_buttons_of_a_chord_light_by_meaning_not_by_spelling()
    {
        ChordWord am = MelodyText.ParseChord("Am");
        Assert.True(MelodyText.SameRoot(am.Root, "A"));
        Assert.False(MelodyText.SameRoot(am.Root, "Ab"));
        Assert.True(MelodyText.SameRoot("A#", "Bb"));
        Assert.True(MelodyText.SameQuality(am.Quality, "m"));
        Assert.True(MelodyText.SameQuality("min", "m"));
        Assert.True(MelodyText.SameQuality(string.Empty, string.Empty));
        Assert.False(MelodyText.SameQuality("m7", "m"));
    }

    [Fact]
    public void Only_a_melody_or_chords_line_opens_the_editor_from_a_ctrl_click()
    {
        Assert.True(CodeEditor.IsNoteLine("  melody \"c4:1\""));
        Assert.True(CodeEditor.IsNoteLine("chords Am F"));
        Assert.False(CodeEditor.IsNoteLine("  melodyx c4"));
        Assert.False(CodeEditor.IsNoteLine("  notes 1:0:1:60:100"));
        Assert.False(CodeEditor.IsNoteLine(string.Empty));
    }

    [Fact]
    public void A_long_word_of_digits_that_does_not_fit_is_refused_at_once()
    {
        string digits = new('1', 50_000);
        foreach (string word in new[] { $"c4:{digits}x", $"r:{digits}x", $"c4:1:{digits}x" })
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            Melody m = MelodyText.ParseMelody(word);
            Assert.False(m.Ok);
            Assert.True(watch.ElapsedMilliseconds < 500, $"{word[..8]} took {watch.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public void The_number_after_a_colon_is_whole_with_a_fraction_or_a_bare_fraction()
    {
        foreach (string word in new[] { "c4:2", "c4:0.5", "c4:.5", "r:2", "r:1.25", "r:.5", "c4:.5:80" }) Assert.True(MelodyText.ParseMelody(word).Ok, word);
        foreach (string word in new[] { "c4:5.", "c4:.", "r:5.", "r:.", "c4:1.2.3" }) Assert.False(MelodyText.ParseMelody(word).Ok, word);
    }
}
