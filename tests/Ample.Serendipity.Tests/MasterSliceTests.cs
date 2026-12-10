using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The master slice (spec master-slice): set from the chosen bars, its edges dragged, cleared, all written on the last master block.</summary>
public sealed class MasterSliceTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private const string Song = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\nmidi-clip c at 1 for 8 {\n  notes 1:0:1:60:96\n}\n\nmaster out {\n  mix 100\n}\n";

    [Fact]
    public void A_slice_is_set_from_the_chosen_bars_read_back_and_cleared()
    {
        (string? set, string? error) = MasterSlice.Write(Song, 3, 4, Parse);
        Assert.Null(error);
        Assert.Contains("slice_from 3", set, StringComparison.Ordinal);
        Assert.Contains("slice_to 4", set, StringComparison.Ordinal);
        Assert.Equal(new SliceRange(3, 4), MasterSlice.Read(Parse(set!)));
        (string? cleared, _) = MasterSlice.Write(set!, null, null, Parse);
        Assert.DoesNotContain("slice_", cleared, StringComparison.Ordinal);
        Assert.Null(MasterSlice.Read(Parse(cleared!)));
    }

    [Fact]
    public void Writing_again_changes_the_values_instead_of_adding_lines()
    {
        (string? first, _) = MasterSlice.Write(Song, 3, 4, Parse);
        (string? second, _) = MasterSlice.Write(first!, 3, 5, Parse);
        Assert.Single(second!.Split('\n'), l => l.Contains("slice_to", StringComparison.Ordinal));
        Assert.Contains("slice_to 5", second, StringComparison.Ordinal);
    }

    [Fact]
    public void A_slice_to_the_end_has_no_last_bar()
    {
        (string? set, _) = MasterSlice.Write(Song, 2, null, Parse);
        Assert.DoesNotContain("slice_to", set, StringComparison.Ordinal);
        Assert.Equal(new SliceRange(2, null), MasterSlice.Read(Parse(set!)));
    }

    [Fact]
    public void A_song_without_a_master_or_a_wrong_range_gives_a_reason()
    {
        string noMaster = Song[..Song.IndexOf("master out", StringComparison.Ordinal)];
        Assert.NotNull(MasterSlice.Write(noMaster, 1, 2, Parse).Error);
        Assert.NotNull(MasterSlice.Write(Song, 5, 3, Parse).Error);
        Assert.NotNull(MasterSlice.Write(Song, 0, 3, Parse).Error);
        Assert.Null(MasterSlice.Read(Parse(noMaster)));
    }

    [Theory]
    [InlineData(true, 1, 1, 6)]     // the left edge to bar 1
    [InlineData(true, 9, 6, 6)]     // the left edge never passes the right one
    [InlineData(false, 8, 3, 8)]    // the right edge to bar 8
    [InlineData(false, 1, 3, 3)]    // the right edge never passes the left one
    [InlineData(false, 99, 3, 10)]  // and stays inside the song
    public void Dragging_an_edge_keeps_the_slice_in_order_and_inside_the_song(bool left, int bar, int from, int to) =>
        Assert.Equal((from, to), MasterSlice.Drag(new SliceRange(3, 6), left, bar, 10));

    [Fact]
    public void A_slice_to_the_end_that_still_reaches_it_keeps_no_last_bar()
    {
        Assert.Null(MasterSlice.StoredTo(new SliceRange(2, null), 10, 10));
        Assert.Equal(9, MasterSlice.StoredTo(new SliceRange(2, null), 9, 10));
        Assert.Equal(10, MasterSlice.StoredTo(new SliceRange(2, 6), 10, 10));
    }
}
