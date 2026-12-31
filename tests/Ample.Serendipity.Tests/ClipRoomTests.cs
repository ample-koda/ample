using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A clip that is dragged or made longer stays clear of the other clips of its block, in the Playlist and in the Arrangement.</summary>
public sealed class ClipRoomTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static string Song(string places, bool again) =>
        $"composition \"w\" {{ ample 4  tempo 120  master-seed 1 }}\n\nimport-audio riser at {places} {{\n  file a.wav\n"
        + (again ? "  placements restart\n" : string.Empty)
        + "}\n\nmaster out {\n  from riser.audio -> audio\n}\n";

    // clips on bars 1 to 4, 7 to 8 and 12 to 15
    private static (double At, double Length) Dragged(int index, int edge, double bars, bool copy = false, string places = "1 for 4, 7 for 2, 12 for 4", bool again = false)
    {
        (double, double) found = default;
        WpfThread.Run(() =>
        {
            AmpleDocument doc = Parser.Parse(
Song(places, again), Spec);
            PlaylistView view = new();
            view.Show(doc, Spec, []);
            view.Derive();
            found = view.DraggedBy("riser", index, edge, bars, copy);
        });
        return found;
    }

    [Fact]
    public void An_edge_stops_at_the_next_clip()
    {
        Assert.Equal((1, 5), Dragged(0, 1, 1));
        Assert.Equal((1, 6), Dragged(0, 1, 9));     // up to bar 7, where the next one begins
        Assert.Equal((12, 14), Dragged(2, 1, 10));  // nothing after it
        Assert.Equal((5, 4), Dragged(1, -1, -5));   // back to the end of the clip before it
        Assert.Equal((1, 2), Dragged(0, 1, -2));
    }

    [Fact]
    public void A_moved_clip_takes_the_nearest_free_place()
    {
        Assert.Equal((5, 2), Dragged(1, 0, -3));    // asked on bar 4, under the first clip
        Assert.Equal((10, 2), Dragged(1, 0, 4));    // asked on bar 11, half under the last clip
        Assert.Equal((17, 2), Dragged(1, 0, 10));   // free: past the last clip
        Assert.Equal((16, 4), Dragged(0, 0, 14));   // asked on bar 15
    }

    [Fact]
    public void A_copy_never_lies_on_the_clip_it_is_made_from()
    {
        Assert.Equal((16, 4), Dragged(2, 0, 1, copy: true));
        Assert.Equal((16, 4), Dragged(0, 0, 2, copy: true));    // no gap of four bars before the end
        Assert.Equal((9, 2), Dragged(1, 0, 2, copy: true));     // free
        Assert.Equal((5, 2), Dragged(1, 0, -1, copy: true));
        Assert.Equal((12, 4), Dragged(2, 0, 0, copy: true));    // not dragged yet: no copy
    }

    [Fact]
    public void Clips_that_overlap_already_get_shorter_and_move_away_and_never_overlap_more()
    {
        const string over = "1 for 10, 4 for 2, 14 for 2";
        Assert.Equal((1, 8), Dragged(0, 1, -2, places: over));
        Assert.Equal((1, 10), Dragged(0, 1, 2, places: over));
        Assert.Equal((11, 2), Dragged(1, 0, 7, places: over));
        Assert.Equal((4, 2), Dragged(1, 0, 1, places: over));
    }

    // clips on bars 1 to 4, 7 to 8 and 12 to 15 of a file that begins again in each: two of them may overlap
    [Fact]
    public void The_clips_of_a_sound_file_that_begins_again_may_lie_over_each_other_by_a_part()
    {
        Assert.Equal((1, 7), Dragged(0, 1, 3, again: true));    // one bar over the second
        Assert.Equal((1, 7), Dragged(0, 1, 9, again: true));    // never past its end: it would lie inside
        Assert.Equal((3, 6), Dragged(1, -1, -4, again: true));
        Assert.Equal((2, 7), Dragged(1, -1, -9, again: true));  // the first keeps a bar of its own
        Assert.Equal((4, 2), Dragged(1, 0, -3, again: true));
        Assert.Equal((4, 2), Dragged(1, 0, -4, again: true));   // on bar 3 it would lie inside the first
        Assert.Equal((3, 4), Dragged(0, 0, 2, copy: true, again: true));
        Assert.Equal((3, 4), Dragged(0, 0, 2, copy: true, places: "1 for 4"));   // the first copy: it writes the word
    }

    // the end of the first clip lies under the second: it can still be held, and dragged back
    [Fact]
    public void The_end_of_a_clip_that_flows_into_the_next_one_can_be_held()
    {
        (int, int)?[] held = [];
        WpfThread.Run(() =>
        {
            AmpleDocument doc = Parser.Parse(Song("1 for 4, 3 for 4", again: true), Spec);
            PlaylistView view = new();
            view.Show(doc, Spec, []);
            view.Derive();
            view.Measure(new System.Windows.Size(1200, 300));
            view.Arrange(new System.Windows.Rect(0, 0, 1200, 300));
            held = [view.HeldAt(2), view.HeldAt(3.12), view.HeldAt(4), view.HeldAt(4.88), view.HeldAt(5.5), view.HeldAt(6.88)];
        });
        Assert.Equal([(0, 0), (1, -1), (1, 0), (0, 1), (1, 0), (1, 1)], held);
    }

    [Fact]
    public void Three_clips_never_play_at_once()
    {
        const string row = "1 for 4, 4 for 4, 9 for 4";
        Assert.Equal((1, 4), Dragged(0, 1, 0, places: row, again: true));
        Assert.Equal((5, 8), Dragged(2, -1, -7, places: row, again: true));   // from bar 5 on, where the first is over
        Assert.Equal((4, 8), Dragged(1, 1, 4, places: row, again: true));
    }

    [Theory]
    [InlineData("1 for 4", 0, 3, "at 1 for 4, 4 for 4")]
    [InlineData("1 for 4, 7 for 2", 0, 5, "at 1 for 4, 6 for 4, 7 for 2")]
    public void A_copy_over_a_part_of_a_clip_is_written(string places, int part, int by, string header)
    {
        string text = Song(places, again: true);
        SongEditContext context = new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());
        SongEditResult made = ClipRepeats.Repeat(text, context, "riser", 1 + by, null, part, restart: true);
        if (header.Contains("7 for 2", StringComparison.Ordinal)) Assert.False(made.Ok);   // the short clip would lie inside the copy
        else Assert.Contains("riser " + header, made.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 1, 9, 1, 6)]      // the end asked nine bars later
    [InlineData(1, 5, 4, 5, 4)]      // the beginning on the end of the clip before it
    [InlineData(1, 3, 6, 5, 4)]      // and asked further
    [InlineData(1, 4, 2, 5, 2)]      // moved under the first clip
    [InlineData(1, 17, 2, 17, 2)]    // a free place
    public void The_arrangement_has_the_same_rule(int part, int at, int length, int toAt, int toLength)
    {
        List<Part> parts = [new(1, 4, string.Empty), new(7, 2, string.Empty), new(12, 4, string.Empty)];
        Assert.Equal((toAt, toLength), TimelineView.InRoom(parts, part, (parts[part].At, parts[part].Length), (at, length), flows: false));
    }
}
