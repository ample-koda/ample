namespace Ample.Serendipity.Tests;

/// <summary>The detail rows of the Playlist (L1.2, L1.3): the drum song as it repeats, where a dragged section lands, and the channels of a sequence file.</summary>
public sealed class PlaylistDetailRowsTests
{
    private static readonly PatternSection[] Song = [new("a", 4), new("b", 2)];

    [Fact]
    public void A_drum_song_repeats_from_the_start_of_the_block()
    {
        IReadOnlyList<PlaylistPiece> pieces = PlaylistDetailRows.Pieces(Song, 5, 16);
        Assert.Equal([5, 9, 11, 15], pieces.Select(p => p.At));
        Assert.Equal([0, 1, 0, 1], pieces.Select(p => p.Index));
        Assert.Empty(PlaylistDetailRows.Pieces([], 1, 16));
    }

    [Fact]
    public void A_dragged_section_lands_by_the_middles_of_the_others()
    {
        Assert.Equal(0, PlaylistDetailRows.DropIndex(Song, 1, 1));   // b dragged left of the middle of a
        Assert.Equal(1, PlaylistDetailRows.DropIndex(Song, 1, 3));
        Assert.Equal(1, PlaylistDetailRows.DropIndex(Song, 0, 5.5));   // a dragged past the middle of b
        Assert.Equal(0, PlaylistDetailRows.DropIndex(Song, 0, 4));
    }

    [Fact]
    public void A_file_that_is_no_sequence_gives_no_channel_rows() => Assert.Empty(PlaylistDetailRows.Channels("seq", "not a sequence", 1));
}
