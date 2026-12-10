using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The clip edits of a sequence (the Playlist's channel rows): only the clip line that is meant changes, the result still parses,
/// and an edit that cannot be made gives null. Clips are found by their place, which is the order of <see cref="SequenceFile.Clips"/>.</summary>
public sealed class SequenceClipEditsTests
{
    private const string Sequence = "sequencer 1\nchannel kick drum sample=samples/kick.wav\n\npattern beat bars=2\n  kick x...x...\n\npattern fill bars=1\n  kick xxxx\n\n"
        + "playlist\n  clip beat track=1 at=1 for=4\n  clip fill track=1 at=5 for=1\n";

    [Fact]
    public void A_move_changes_only_the_place_and_length_of_that_clip()
    {
        string moved = SequenceClipEdits.Move(Sequence, 1, 7, 2)!;
        Assert.Contains("  clip fill track=1 at=7 for=2", moved, StringComparison.Ordinal);
        Assert.Contains("  clip beat track=1 at=1 for=4", moved, StringComparison.Ordinal);
        Assert.Equal(new SeqClip("fill", 1, 7, 2), SequenceFile.Parse(moved).Clips[1] with { Notes = null });
    }

    [Fact]
    public void A_clip_can_play_another_pattern_and_be_removed()
    {
        string swapped = SequenceClipEdits.SetPattern(Sequence, 0, "fill")!;
        Assert.Equal("fill", SequenceFile.Parse(swapped).Clips[0].Pattern);
        string removed = SequenceClipEdits.Remove(Sequence, 0)!;
        Assert.Single(SequenceFile.Parse(removed).Clips);
        Assert.Equal("fill", SequenceFile.Parse(removed).Clips[0].Pattern);
    }

    [Fact]
    public void A_new_clip_goes_after_the_last_one_with_the_same_indent()
    {
        string added = SequenceClipEdits.Add(Sequence, "beat", 1, 9, 2)!;
        Assert.Contains("  clip fill track=1 at=5 for=1\n  clip beat track=1 at=9 for=2", added, StringComparison.Ordinal);
        Assert.Equal(3, SequenceFile.Parse(added).Clips.Count);
    }

    [Fact]
    public void A_playlist_without_clips_gets_its_first_clip_under_the_playlist_line()
    {
        string empty = "sequencer 1\nchannel kick drum sample=samples/kick.wav\n\npattern beat bars=1\n  kick x...\n\nplaylist\n";
        string added = SequenceClipEdits.Add(empty, "beat", 1, 1, 1)!;
        Assert.Contains("playlist\n  clip beat track=1 at=1 for=1", added, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_endings_of_a_windows_file_are_kept()
    {
        string crlf = Sequence.Replace("\n", "\r\n", StringComparison.Ordinal);
        string added = SequenceClipEdits.Add(crlf, "beat", 1, 9, 2)!;
        Assert.DoesNotContain("\r\r", added, StringComparison.Ordinal);
        Assert.Contains("at=9 for=2\r\n", added, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void A_clip_that_is_not_there_changes_nothing(int index)
    {
        Assert.Null(SequenceClipEdits.Move(Sequence, index, 1, 1));
        Assert.Null(SequenceClipEdits.SetPattern(Sequence, index, "beat"));
        Assert.Null(SequenceClipEdits.Remove(Sequence, index));
    }

    [Theory]
    [InlineData("beat track=2")]
    [InlineData("")]
    [InlineData("a b")]
    public void A_pattern_name_that_is_not_a_name_is_refused(string name)
    {
        Assert.Null(SequenceClipEdits.SetPattern(Sequence, 0, name));
        Assert.Null(SequenceClipEdits.Add(Sequence, name, 1, 1, 1));
    }

    [Fact]
    public void A_place_or_length_below_one_is_refused_and_a_sequence_without_a_playlist_gets_no_clip()
    {
        Assert.Null(SequenceClipEdits.Move(Sequence, 0, 0, 1));
        Assert.Null(SequenceClipEdits.Move(Sequence, 0, 1, 0));
        Assert.Null(SequenceClipEdits.Add("sequencer 1\nchannel kick drum sample=samples/kick.wav\n", "beat", 1, 1, 1));
    }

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
