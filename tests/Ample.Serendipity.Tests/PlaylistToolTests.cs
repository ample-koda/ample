using System.Globalization;
using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The tools of the Playlist: scissors cut at the bar under the mouse, the eraser takes clips away, and the other tools leave the press to the mouse scheme.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class PlaylistToolTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 8 {\n  notes 1:0:1:60:90\n}\n"
        + "synth lead at 1 for 4, 5 for 4 {\n  from n.notes -> notes\n}\nmixer mix {\n  from lead.audio -> audio1\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static PlaylistView View()
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new();
        view.Show(Parser.Parse(Song, spec, new ParseOptions()), spec, []);
        view.Measure(new Size(1200, 400));
        view.Arrange(new Rect(0, 0, 1200, 400));
        view.UpdateLayout();
        view.Derive();   // it does this itself only while it is on the screen
        return view;
    }

    [Fact]
    public void What_the_middle_button_holds_moves_with_the_mouse() => WpfThread.Run(() =>
    {
        PlaylistView view = View();
        view.Arrange(new Rect(0, 0, 1200, 60));
        double x = At(view, 5).X;
        view.TakeHand(new Point(700, 50));
        view.HandTo(new Point(660, 45));
        Assert.Equal(x - 40, At(view, 5).X, 6);
        Assert.Equal(Math.Min(5, view.Rows.Most), view.Rows.At, 6);
        view.HandTo(new Point(1190, 400));
        Assert.Equal(0, view.Rows.At);
    });

    // a place on the first line, in bars from 1
    private static Point At(PlaylistView view, double bar)
    {
        string[] lines = view.Places().Split('\n');
        double[] bars = [.. lines[0].Split('|').Skip(1).Select(n => double.Parse(n, CultureInfo.InvariantCulture))];
        string[] line = lines.First(l => l.StartsWith("line|", StringComparison.Ordinal)).Split('|');
        double top = double.Parse(line[1], CultureInfo.InvariantCulture), height = double.Parse(line[2], CultureInfo.InvariantCulture);
        return new Point(bars[0] + ((bar - 1 - bars[2]) * bars[1]), top + (height / 2));
    }

    [Fact]
    public void The_scissors_cut_at_the_nearest_bar_and_not_at_the_end_of_a_clip() => WpfThread.Run(() =>
    {
        PlaylistView view = View();
        List<string> cuts = [];
        view.ClipSplitRequested += (block, part, bar) => cuts.Add($"{block} {part} {bar}");
        view.ClipsLayoutRequested += (block, wishes, _) => cuts.Add($"{block} {wishes.Count}");
        view.Tool = PlaylistTool.Cut;
        Assert.True(view.ToolDown(At(view, 3.1)));
        Assert.Single(cuts);
        Assert.StartsWith("lead ", cuts[0], StringComparison.Ordinal);
        Assert.True(view.ToolDown(At(view, 1.1)));
        Assert.Single(cuts);
    });

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    public void A_clip_stands_where_it_was_put_before_the_song_is_read_again_and_stays_when_it_was_refused(bool made, int at) => WpfThread.Run(() =>
    {
        PlaylistView view = View();
        long revision = 0;
        view.TextRevision = () => revision;
        view.PartChanged += (_, _, _, _) => revision += made ? 1 : 0;
        view.ClipsLayoutRequested += (_, _, _) => revision += made ? 1 : 0;
        PlaylistClip clip = view.Layout.Lines.SelectMany(l => l.Clips).First(c => c.Block == "lead");
        view.ChangeClip("lead", clip.Index, 3, clip.Span, 0);
        Assert.Equal(at, view.Layout.Lines.SelectMany(l => l.Clips).First(c => c.Block == "lead" && c.Index == clip.Index).Start);
    });

    [Fact]
    public void Select_and_Draw_leave_the_press_to_the_mouse_scheme() => WpfThread.Run(() =>
    {
        PlaylistView view = View();
        foreach (PlaylistTool tool in new[] { PlaylistTool.Select, PlaylistTool.Draw })
        {
            view.Tool = tool;
            Assert.False(view.ToolDown(At(view, 3)));
        }
    });

    [Fact]
    public void Mute_asks_for_the_line_and_a_second_click_lets_it_sound_again() => WpfThread.Run(() =>
    {
        PlaylistView view = View();
        List<int> muted = [];
        view.MarksChanged += _ => muted.Add(view.MutedLines.Count);
        view.Tool = PlaylistTool.Mute;
        Assert.True(view.ToolDown(At(view, 3)));
        Assert.True(view.ToolDown(At(view, 3)));
        Assert.Equal([1, 0], muted);
    });

    [Fact]
    public void A_tool_that_is_chosen_is_told_once() => WpfThread.Run(() =>
    {
        PlaylistView view = View();
        int told = 0;
        view.ToolChanged += () => told++;
        view.Tool = PlaylistTool.Erase;
        Assert.Equal((PlaylistTool.Erase, 1), (view.Tool, told));
    });
}
