using System.IO;
using System.Windows;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A knob that is let go where it began writes nothing: no step of Undo, no changed song, and the song is heard as it is. No window is shown.</summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class KnobLetGoTests
{
    private const string Curve = "auto(1:420, 3:420)";

    private static string Song(string cutoff) => "composition \"k\" { ample 4  tempo 120  master-seed 7 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth lead at 1 for 1 {\n  filter 1 {\n    cutoff " + cutoff + "\n  }\n  from tune.notes -> notes\n}\n";

    // Pins: a click on the cutoff knob, let go without a movement, wrote a number over its curve
    [Theory]
    [InlineData(Curve)]
    [InlineData("420 Hz")]
    [InlineData("420")]
    public void A_click_that_does_not_move_writes_nothing(string cutoff) => On(cutoff, (song, knob, heard, writes) =>
    {
        string before = song.Text;
        knob.Press(100);
        knob.LetGo();
        knob.Press(100);
        knob.DragTo(100, false);   // the capture of the mouse tells of a move that is none
        knob.LetGo();
        Assert.Equal(before, song.Text);
        Assert.Equal(0, writes());   // no step of Undo
        Assert.Equal(string.Empty, heard());
    });

    [Theory]
    [InlineData(Curve)]
    [InlineData("420 Hz")]
    [InlineData("420")]
    public void A_turn_that_ends_where_it_began_writes_nothing_and_the_song_is_heard(string cutoff) => On(cutoff, (song, knob, heard, writes) =>
    {
        string before = song.Text;
        knob.Press(100);
        knob.DragTo(60, false);
        Assert.NotEqual(string.Empty, heard());
        knob.DragTo(100, false);
        knob.LetGo();
        Assert.Equal(before, song.Text);
        Assert.Equal(0, writes());   // no step of Undo
        Assert.Equal(string.Empty, heard());
    });

    // Pins: a click on a handle of the drawn envelope wrote its four values
    [Fact]
    public void A_click_on_a_handle_of_the_envelope_writes_nothing() => WpfThread.Run(() =>
    {
        EnvEditor graph = new() { Width = 400, Height = 120 };
        graph.Measure(new Size(400, 120));
        graph.Arrange(new Rect(0, 0, 400, 120));
        graph.SetValues(220, 300, 80, 200);
        int writes = 0;
        graph.Commit += _ => writes++;
        (double X, double Y)[] points = EnvShape.Points(graph.ActualWidth, graph.ActualHeight - 24, 220, 300, 80, 200);
        Point on = new(points[0].X + 4, points[0].Y + 22);   // near the handle, not on its middle
        graph.Press(on);
        graph.Drag(on);
        graph.LetGo();
        Assert.Equal(0, writes);
        graph.Press(on);
        graph.Drag(new Point(on.X + 30, on.Y));
        graph.LetGo();
        Assert.Equal(1, writes);
    });

    private static void On(string cutoff, Action<SongDocument, KnobControl, Func<string>, Func<int>> check) => TrackerStudioRig.Run([], rig =>
    {
        string text = Song(cutoff);
        File.WriteAllText(rig.Session.FirstSong, text);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, text);
        Func<SongDocument?>? shown = KnobTape.Shown;
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            KnobTape.Shown = () => song;
            BlockNode lead = song.Parsed!.Blocks.First(b => b.Name == "lead");
            SectionRow row = SectionRows.Of(lead, rig.Session.Spec.Templates["synth"]).SelectMany(g => g.Rows).First(r => r.Path == "filter1.cutoff");
            if (CurveTurns.IsCurve(row.Value)) row = row with { Value = "420 Hz" };   // the card shows what the curve has here
            int writes = 0;
            FrameworkElement cell = OptionCard.Cell(
                row, (path, value) =>
                {
                    writes++;
                    song.SetParameter("lead", path, value);
                }, (_, _) => { }, false, Colors.Orange, OptionCard.Hear("lead", FuseChainHost.Preview), null, song, "lead");
            check(song, Inside(cell).OfType<KnobControl>().Single(), () => CurveTurns.Now.TextOf(song.Path, "lead"), () => writes);
        }
        finally
        {
            CurveTurns.Release();
            KnobTape.Shown = shown;
            song.Close();
        }
    });

    private static IEnumerable<object> Inside(DependencyObject at)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(at))
        {
            yield return child;
            if (child is DependencyObject deeper)
            {
                foreach (object more in Inside(deeper)) yield return more;
            }
        }
    }
}
