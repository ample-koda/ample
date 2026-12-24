using Ample.Docs;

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
    public void The_bars_of_a_curve_count_from_the_start_of_its_block_or_of_what_feeds_it()
    {
        const string song = "composition \"c\" { ample 4  tempo 120  master-seed 1 }\n\n"
            + "drums beat at 9 for 4 {\n  pattern kick:x...\n}\n\nvolume swell {\n  gain auto(1:-24, 3:0)\n  from beat.audio -> audio\n}\n\n"
            + "mixer mix {\n  inputs 1\n  from swell.audio -> audio1\n}\n\nvolume last {\n  gain auto(1:-24, 3:0)\n  from mix.audio -> audio\n}\n";
        Ample.Language.AmpleDocument doc = Ample.Language.Parser.Parse(song, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        int Start(string block) => PlaylistDetailRows.For(doc, block, null).Single(r => r.Kind == PlaylistDetailKind.Curve).Start;
        Assert.Equal(9, Start("swell"));
        Assert.Equal(1, Start("last"));
    }

    [Fact]
    public void A_file_that_is_no_sequence_gives_no_channel_rows() => Assert.Empty(PlaylistDetailRows.Channels("seq", "not a sequence", 1));
}
