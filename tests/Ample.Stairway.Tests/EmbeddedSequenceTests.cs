namespace Ample.Stairway.Tests;

/// <summary>I1: a sequence kept in the song, and the lanes of a sequencer block (the same cases as the web tests).</summary>
public sealed class EmbeddedSequenceTests
{
    private const string Seq = "sequencer 1\nchannel kick drum sample=samples/kick.wav\n\npattern v bars=1\n  kick x...\n";

    private const string WithFile =
        "composition \"x\" { ample 1  tempo 100  master-seed 1 }\nsequencer sq at 1 for 4 {\n  file sequences/a.ampleseq\n  lanes lane1=kick\n}\nlayout sq 10 20\n";

    [Fact]
    public void A_sequence_is_moved_into_the_song_and_read_back_as_the_text_of_the_file()
    {
        string embedded = EmbeddedSequence.Embed(WithFile, 1, Seq);
        Assert.Contains("  sequence {\n    sequencer 1\n    channel kick drum", embedded, StringComparison.Ordinal);
        Assert.DoesNotContain("file sequences", embedded, StringComparison.Ordinal);
        Assert.Contains("  lanes lane1=kick\n}\nlayout sq 10 20", embedded, StringComparison.Ordinal);   // what else the block and the song have stays
        Assert.Equal(Seq.TrimEnd(), EmbeddedSequence.Read(embedded, 1));
    }

    [Fact]
    public void The_sequence_in_the_song_can_be_changed_and_extracted_to_a_file_name()
    {
        string embedded = EmbeddedSequence.Embed(WithFile, 1, Seq);
        string changed = EmbeddedSequence.With(embedded, 1, Seq + "channel hat drum sample=samples/hat.wav\n");
        Assert.Contains("    channel hat drum", changed, StringComparison.Ordinal);
        Assert.Equal(2, changed.Split("sequence {").Length);   // replaced, not added a second time
        string extracted = EmbeddedSequence.Extract(changed, 1, "sequences/my beat.ampleseq");
        Assert.Contains("  file \"sequences/my beat.ampleseq\"\n  lanes lane1=kick", extracted, StringComparison.Ordinal);
        Assert.Null(EmbeddedSequence.Read(extracted, 1));
        Assert.Equal(WithFile, EmbeddedSequence.Extract(WithFile, 1, "x"));   // nothing to extract
    }

    [Fact]
    public void A_block_without_a_file_or_a_sequence_gets_the_sequence_at_its_end_and_the_next_block_is_left_alone()
    {
        const string text = "sequencer a {\n  lanes lane1=kick\n}\nsequencer b {\n  file x.ampleseq\n}\n";
        string added = EmbeddedSequence.With(text, 0, Seq);
        Assert.Contains("  lanes lane1=kick\n  sequence {\n    sequencer 1", added, StringComparison.Ordinal);
        Assert.Contains("}\nsequencer b {\n  file x.ampleseq\n}", added, StringComparison.Ordinal);
        Assert.Null(EmbeddedSequence.Read(added, 3));
        EmbeddedSequence.Part part = EmbeddedSequence.Find(added, 0);
        Assert.True(part.Open > 0 && part.Close > part.Open && part.BlockEnd > part.Close);
    }

    [Fact]
    public void Lanes_are_read_toggled_and_written_the_way_the_web_does()
    {
        string[] channels = ["kick", "snare", "hat"];
        Assert.Equal(["kick", "snare"], SequenceLanes.Parse("lane1=kick+snare lane2=hat", channels)[1]);
        Assert.Equal(channels, SequenceLanes.Parse("\"lane1=all\"", channels)[1]);   // all expands for reading
        Assert.Equal(["all"], SequenceLanes.ParseRaw("lane1=all")[1]);               // and stays the word for other edits
        Assert.Empty(SequenceLanes.Parse("lane9=kick lane0=kick lanes=kick", channels));   // outside 1 to 8 is not a lane

        Dictionary<int, List<string>> toggled = SequenceLanes.Toggle("lane1=kick lane2=all", channels, 1, "hat");
        Assert.Equal("lane1=kick+hat lane2=all", SequenceLanes.Format(toggled));
        Assert.Equal("lane2=all", SequenceLanes.Format(SequenceLanes.Toggle("lane1=kick lane2=all", channels, 1, "kick")));   // an empty lane is not written
        Assert.Equal("lane1=snare+hat lane2=hat", SequenceLanes.Format(SequenceLanes.Renamed(SequenceLanes.ParseRaw("lane1=kick+hat lane2=hat"), "kick", "snare")));
        Assert.Equal("lane1=hat", SequenceLanes.Format(SequenceLanes.Without(SequenceLanes.ParseRaw("lane1=kick+hat lane2=kick"), "kick")));
        Assert.Equal(string.Empty, SequenceLanes.Format(new Dictionary<int, List<string>>()));
    }
}
