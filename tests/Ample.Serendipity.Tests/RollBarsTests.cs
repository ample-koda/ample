using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The bars of the piano roll and of the windows beside it in a song whose tempo or meter changes (plan/tracker, T-24).</summary>
public class RollBarsTests
{
    // bars 1 and 2 have four beats, from bar 3 they have three and a half; bar 4 on is twice as slow
    private const string Song =
        "composition \"n\" { ample 4  tempo 120  meter 7/8 at 3  tempo 60 at 4  master-seed 1 }\n\n"
        + "midi-clip notes at 1 for 6 {\n  notes \"1:0:1:60:100 3:0:1:62:100 4:0:1:64:100\"\n}\n\nsynth lead at 1 for 6 {\n  from notes.notes -> notes\n}\n\n"
        + "midi-clip late at 3 for 2 {\n  notes \"1:0:1:60:100\"\n}\n\nsynth low at 3 for 2 {\n  from late.notes -> notes\n}\n\n"
        + "mixer both {\n  from lead.audio -> audio1\n  from low.audio -> audio2\n}\n\nmaster out {\n  from both.audio -> audio\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Read() => Parser.Parse(Song, Spec);

    private static RollBars Of(string? block)
    {
        AmpleDocument doc = Read();
        return RollBars.Of(doc.Project, doc.Blocks.FirstOrDefault(b => b.Name == block));
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void Every_bar_line_lies_where_the_bar_starts()
    {
        RollBars bars = Of("notes");
        Assert.True(bars.Changes);
        Assert.Equal([0, 4, 8, 11.5, 15], Enumerable.Range(1, 5).Select(bars.Start));
        Assert.Equal(8 + 1.75, bars.At(3.5), 6);
        Assert.Equal(3.5, bars.BarsAt(9.75), 6);
        Assert.Equal([1, 2, 3, 3, 4], new[] { 0, 4, 8, 11.4, 11.5 }.Select(bars.BarOf));
        Assert.Equal(11.5, bars.End(8), 6);
        Assert.Equal(3, bars.Count(11.5));
        Assert.Equal(4, bars.Count(11.6));
        Assert.True(bars.IsLine(11.5));
        Assert.False(bars.IsLine(12));
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void A_clip_counts_its_bars_from_where_it_starts()
    {
        RollBars bars = Of("late");
        Assert.False(bars.Changes);   // from bar 3 on every bar is a 7/8 bar
        Assert.Equal([0, 3.5, 7], Enumerable.Range(1, 3).Select(bars.Start));
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void The_grid_starts_again_at_a_bar_line_when_the_bars_differ()
    {
        RollBars bars = Of("notes");
        Assert.Equal(11.5, bars.Down(12.4, 1), 6);
        Assert.Equal(12.5, bars.Down(12.6, 1), 6);
        Assert.Equal(11.5, bars.Snap(11.4, 1), 6);   // the last beat of the 7/8 bar is a half: its bar line is nearer than 11
        Assert.Equal(11, bars.Snap(11.1, 1), 6);
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void The_same_numbers_as_ever_in_one_meter()
    {
        RollBars four = 4;
        Assert.Equal([0.0, 4, 8], Enumerable.Range(1, 3).Select(four.Start));
        Assert.Equal(2, four.BarOf(4 - 1e-10));
        Assert.Equal(0, four.Count(0));
        Assert.Equal(2, four.Count(4.01));
        Assert.Equal(4.25, four.Snap(4.3, 0.25), 9);
        Assert.Equal(4, RollBars.Of(double.NaN).First);
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void An_edit_writes_a_note_in_the_bar_where_it_sounds()
    {
        RollBars bars = Of("notes");
        Assert.Equal("3:0:1:62:100 4:0.5:1:64:100", RollTools.WithNotes("3:0:1:62:100", bars, [new ToolNote(12, 1, 64, 100)]));
        RollItem placed = Assert.Single(RollEdits.Place([new RollItem(0, 2, 60, 100)], 11, bars));
        Assert.Equal(0.5, placed.Length, 6);   // cut at the bar line of the 7/8 bar
        Assert.Equal(new LoopRange(3, 4), RollEdits.LoopBars(9, 12, bars));
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void The_windows_beside_the_roll_count_the_same_beats_and_seconds()
    {
        AmpleDocument doc = Read();
        Assert.Equal(3.5, SongPlaces.BeatsOf(doc.Project, doc.Blocks.First(b => b.Name == "late")), 6);
        ProjectInfo here = SongTime.Here(doc, "late")!;
        Assert.Equal(3.5, here.BeatsPerBar, 6);
        // bar 1 of the clip is a 7/8 bar at 120, bar 2 one at 60
        SequencerUser user = new("song", string.Empty, "late", here.Tempo, here.BeatsPerBar) { Map = here };
        Assert.Equal(1.75, user.SecondsAt(2), 3);
        Assert.Equal(1.75 + 3.5, user.SecondsAt(3), 3);
        Assert.Equal(2.5, user.BarAt(1.75 + 1.75), 3);
        Assert.Equal(6, new SequencerUser("song", string.Empty, "one", 120, 4).SecondsAt(4), 9);
    }

    [Fact]
    [Trait("Tracker", "T-24")]
    public void The_sections_of_the_visualiser_start_on_their_bars()
    {
        AmpleDocument doc = Read();
        Ample.Serendipity.SongTimeline made = Ample.Serendipity.SongTimeline.From([new SongSection("A", 1, 3), new SongSection("B", 4, 2)], doc.Project);
        Assert.Equal(5.75, made.Sections[1].Start, 3);   // two bars of 2 s and one of 1.75 s
        Assert.Equal(5.75 + 7, made.Sections[1].End, 3);
    }
}
