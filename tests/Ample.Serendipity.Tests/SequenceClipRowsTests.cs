namespace Ample.Serendipity.Tests;

/// <summary>The channel rows of the Playlist for a sequencer block: each clip knows its place in the sequence, which is what the edits of a clip name.</summary>
public sealed class SequenceClipRowsTests
{
    private const string Sequence = "sequencer 1\nchannel kick drum sample=samples/kick.wav\n\npattern beat bars=2\n  kick x...x...\n\npattern fill bars=1\n  kick xxxx\n\n"
        + "playlist\n  clip beat track=1 at=1 for=4\n  clip fill track=1 at=5 for=1\n";

    [Fact]
    public void The_channel_rows_number_their_clips_by_their_place_in_the_sequence_and_know_where_the_sequence_is()
    {
        IReadOnlyList<PlaylistDetail> rows = PlaylistDetailRows.Channels("drums", Sequence, 3, embedded: true);
        PlaylistDetail kick = Assert.Single(rows);
        Assert.True(kick.Embedded);
        Assert.Equal([0, 1], kick.Clips.Select(c => c.Index));
        Assert.Equal(3, kick.Clips[0].At);   // the block starts at bar 3
        Assert.Equal(2, kick.PatternBars["beat"]);
        Assert.False(PlaylistDetailRows.Channels("drums", Sequence, 1).Single().Embedded);
    }
}
