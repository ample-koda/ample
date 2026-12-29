namespace Ample.Language.Tests;

/// <summary>
/// What the edits of a sequence promise beyond the shared cases (spec-tests/song-edits/sequence.json, lanes.json, kept.json): several edits after each other, and what the rest of the
/// text keeps. Both Studios call these edits.
/// </summary>
public sealed class SequenceEditsTests
{
    private const string Groove =
        "# a groove\n"
        + "sequencer 1\n"
        + "channel kick drum sample=samples/kick.wav color=#e8505b\n"
        + "channel lead notes wave=triangle\n"
        + "pattern verse bars=2\n"
        + "  kick x...x...x...x...\n"
        + "  # the tune\n"
        + "  lead 1:0:1:69:96 2:2:2:76:96\n"
        + "pattern triplets bars=1\n"
        + "  kick x..x..x..x..\n"
        + "playlist\n"
        + "  clip verse track=1 at=1 for=4\n"
        + "  clip triplets track=2 at=5 for=1\n"
        + "  section Verse at=1 for=4\n"
        + "  loop at=1 for=4\n";

    private static SequenceFile Seq(SongEditResult r)
    {
        Assert.Null(r.Error);
        return SequenceFile.Parse(r.Text!);
    }

    [Fact]
    public void A_channel_moves_in_the_list_and_keeps_its_rows()
    {
        SequenceFile moved = Seq(SequenceEdits.MoveChannel(Groove, "lead", 0));
        Assert.Equal(["lead", "kick"], moved.Channels.Select(c => c.Name));
        Assert.Equal("x...x...x...x...", moved.Patterns[0].Rows["kick"]);
        Assert.Equal(["lead", "kick"], Seq(SequenceEdits.MoveChannel(Groove, "kick", 9)).Channels.Select(c => c.Name));
        Assert.NotNull(SequenceEdits.MoveChannel(Groove, "gone", 0).Error);
    }

    [Fact]
    public void The_strength_of_a_step_changes_only_where_there_is_a_hit()
    {
        string text = SequenceEdits.SetStrengths(Groove, "verse", "kick", [(0, 0, 4), (0, 1, 9), (1, 4, 2)]).Text!;
        string row = SequenceFile.Parse(text).Patterns[0].Rows["kick"].Replace(" ", string.Empty, StringComparison.Ordinal);
        Assert.Equal("4...x...x...x...|x...2...x...x...", row);
        Assert.NotNull(SequenceEdits.SetStrengths(Groove, "verse", "kick", [(0, 0, 10)]).Error);
        Assert.NotNull(SequenceEdits.SetStrengths(Groove, "verse", "kick", [(9, 0, 5)]).Error);
        Assert.Equal(Groove, SequenceEdits.SetStrengths(Groove, "verse", "kick", [(0, 1, 5)]).Text);
    }

    [Fact]
    public void Four_clicks_on_a_step_give_a_hit_an_accent_an_open_hit_and_silence_again()
    {
        List<char> cycle = [];
        string text = Groove;
        for (int i = 0; i < 4; i++)
        {
            text = SequenceEdits.ToggleStep(text, "verse", "kick", 0, 1).Text!;
            cycle.Add(SequenceFile.Parse(text).Patterns[0].Rows["kick"][1]);
        }

        Assert.Equal(['x', 'X', 'o', '.'], cycle);
        Assert.Equal(Groove, text);   // both bars are the same again, so one is written
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 7 ", 7)]
    [InlineData("-3", -3)]
    [InlineData("0", 0)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("2.5", null)]
    [InlineData("1e3", null)]
    [InlineData("four", null)]
    [InlineData("99999999999999999999", null)]
    public void A_typed_text_is_a_whole_number_or_nothing(string? typed, int? number) => Assert.Equal(number, SequenceEdits.WholeOf(typed));

    [Fact]
    public void A_triplet_bar_keeps_its_twelve_steps_when_a_step_is_clicked()
    {
        string row = Seq(SequenceEdits.ToggleStep(Groove, "triplets", "kick", 0, 1)).Patterns[1].Rows["kick"];
        Assert.Equal("xx.x..x..x..", row);
        Assert.Equal(12, SequenceSteps.BarsOfRow(row, 1)[0].Length);
    }

    [Fact]
    public void A_variation_starts_from_its_base_and_flattening_keeps_what_it_plays()
    {
        SongEditResult one = SequenceEdits.AddVariation(Groove, "verse");
        Assert.Equal(SongSelection.One("pattern", "verse-b"), one.Selection);
        SequenceFile seq = Seq(one);
        SeqPattern variation = seq.Patterns.Single(p => p.Name == "verse-b");
        Assert.Equal(("verse", 2, 0), (variation.From, variation.Bars, variation.Rows.Count));
        Assert.Equal("x...x...x...x...", seq.RowsOf(variation)["kick"]);
        SongEditResult two = SequenceEdits.AddVariation(one.Text!, "verse-b");   // a variation of a variation is one of the base
        Assert.Equal("verse", Seq(two).Patterns.Single(p => p.Name == "verse-b-2").From);
        string own = SequenceEdits.SetRow(two.Text!, "verse-b", "kick", "xxxxxxxxxxxxxxxx").Text!;
        SequenceFile flat = Seq(SequenceEdits.FlattenVariations(own, "verse"));
        Assert.DoesNotContain(flat.Patterns, p => p.From.Length > 0);
        SeqPattern freed = flat.Patterns.Single(p => p.Name == "verse-b");
        Assert.Equal(["xxxxxxxxxxxxxxxx", "1:0:1:69:96 2:2:2:76:96"], freed.Rows.Values);   // the row it took from its base is its own now
    }

    [Fact]
    public void The_family_of_a_pattern_is_the_pattern_and_its_variations()
    {
        SequenceFile seq = SequenceFile.Parse(Groove.Replace("pattern triplets bars=1\n", "pattern triplets bars=1 from=verse\n", StringComparison.Ordinal));
        Assert.Equal(new HashSet<string> { "verse", "triplets" }, SequenceEdits.PatternFamily(seq, "verse"));
        Assert.Equal(new HashSet<string> { "triplets" }, SequenceEdits.PatternFamily(seq, "triplets"));
    }

    [Fact]
    public void A_pattern_alone_leaves_the_channels_and_the_patterns_as_they_are()
    {
        SequenceFile seq = SequenceFile.Parse(Groove), alone = Seq(SequenceEdits.IsolatePattern(Groove, "triplets"));
        Assert.Equal([new SeqClip("triplets", 1, 1, 1)], alone.Clips);
        Assert.Null(alone.Loop);
        Assert.Equal(seq.Channels.Select(c => c.Name), alone.Channels.Select(c => c.Name));
        Assert.Equal(seq.Patterns.Select(p => p.Name), alone.Patterns.Select(p => p.Name));
    }

    [Fact]
    public void An_edit_that_gives_the_same_sequence_gives_the_same_text()
    {
        Assert.Equal(Groove, SequenceEdits.Tidy(Groove).Text);
        Assert.Equal(Groove, SequenceEdits.SetPattern(Groove, "verse", bars: 2).Text);
        Assert.Equal(Groove, SequenceEdits.SetChannel(Groove, "kick", [("vol", null)]).Text);
    }

    [Theory]
    [InlineData("a\" b")]
    [InlineData("a\nchannel x drum")]
    [InlineData("\"")]
    public void A_setting_can_never_write_another_line_or_a_text_that_does_not_read_back(string value)
    {
        SongEditResult r = SequenceEdits.SetChannel(Groove, "kick", [("sample", value)]);
        Assert.True(r.Text is null || SequenceFile.Parse(r.Text).Channels is [{ } kick, _] && kick.Settings["sample"] == value, r.Text);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_sequence_moves_out_of_the_song_and_in_again_byte_for_byte(string lineEnd)
    {
        const string Song = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\nsequencer one at 1 for 2 {\n  file one.ampleseq\n}\n"
            + "sequencer two at 3 for 2 {\n  lanes lane1=hat\n  file \"my seqs/two.ampleseq\"\n  gain -3 dB\n}\n";
        AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);
        string embedded = EmbeddedSequence.Embed(Song, Parse, "two", Groove.ReplaceLineEndings(lineEnd)).Text!;
        Assert.Equal(Groove.TrimEnd(), EmbeddedSequence.Read(embedded, 4));
        Assert.Null(EmbeddedSequence.Read(embedded, 1));
        Assert.Equal(Song, EmbeddedSequence.Extract(embedded, Parse, "two", "my seqs/two.ampleseq").Text);
    }

    [Fact]
    public void Lanes_are_read_with_all_written_out_for_a_view_and_as_the_word_for_an_edit()
    {
        string[] channels = ["kick", "snare", "hat"];
        Assert.Equal(["kick", "snare"], SequenceLanes.Parse("lane1=kick+snare lane2=hat", channels)[1]);
        Assert.Equal(channels, SequenceLanes.Parse("\"lane1=all\"", channels)[1]);
        Assert.Equal(["all"], SequenceLanes.ParseRaw("lane1=all")[1]);
        Assert.Empty(SequenceLanes.Parse("lane9=kick lane0=kick lanes=kick", channels));   // outside 1 to 8 is not a lane
    }
}
