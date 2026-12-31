using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The tools of the Playlist: scissors cut at the bar under the mouse, the eraser takes clips away, and the other tools leave the press to the mouse scheme.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class PlaylistToolTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 8 {\n  notes 1:0:1:60:90 5:0:1:60:90\n}\n"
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
        view.PartChanged += (_, _, _, _, _) => revision += made ? 1 : 0;
        view.ClipsLayoutRequested += (_, _, _) => revision += made ? 1 : 0;
        PlaylistClip clip = view.Layout.Lines.SelectMany(l => l.Clips).First(c => c.Block == "lead");
        view.ChangeClip("lead", clip.Index, 3, clip.Span, 0);
        Assert.Equal(at, view.Layout.Lines.SelectMany(l => l.Clips).First(c => c.Block == "lead" && c.Index == clip.Index).Start);
    });

    // the text has the clip where the first key put it, and the check has not come yet: the second key goes on from there (PV-7 of plan/open-followups.md)
    [Theory]
    [InlineData("2 for 4, 9 for 4", "arr-move-later", "lead 0 3 4 moved")]
    [InlineData("1 for 3, 9 for 4", "arr-longer", "lead 0 1 4 edge")]
    public void A_key_counts_from_the_song_as_its_text_is_now(string clips, string command, string asked) => WpfThread.Run(() =>
    {
        Held held = new();
        held.View.SelectBlock("lead");
        held.Write(clips, read: false);
        Assert.True(held.View.ClipCommand(command));
        Assert.Equal([asked], held.Asked);
    });

    // Delete and Ctrl+X let go of the choice: a second one does nothing, also before the check; the arrows begin where the clip was
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void A_second_delete_or_cut_takes_no_other_clip(bool cut, bool read) => WpfThread.Run(() =>
    {
        Held held = new();
        held.Write("1 for 3, 5 for 3, 9 for 3", read: true);
        held.View.SelectBlock("lead");
        Assert.True(Press(held.View, cut));
        held.Write("5 for 3, 9 for 3", read);
        Assert.True(Press(held.View, cut));
        Assert.Single(held.Asked);
        held.View.StepClip(1);
        Assert.True(held.View.ClipCommand("arr-longer"));
        Assert.Equal(["lead 0 5 4 edge"], held.Asked.Skip(1));
    });

    private static bool Press(PlaylistView view, bool cut) => cut ? view.LineKeys(Key.X, ModifierKeys.Control) : view.DeleteKey();

    // a view with what it asked for and what it said; the text counts its changes as the song does
    private sealed class Held
    {
        private readonly SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        private string text = Song;

        public Held()
        {
            View = PlaylistToolTests.View();
            View.TextRevision = () => Revision;
            View.SongNow = () => Parser.Parse(text, spec, new ParseOptions());
            View.PartChanged += (block, part, at, length, moved) => Ask($"{block} {part} {at} {length} {(moved ? "moved" : "edge")}");
            View.ClipsLayoutRequested += (block, _, _) => Ask(block);
            View.ClipMoveToLineRequested += move => Ask(move.ToString());
            View.ClipsRemoveRequested += clips => Ask(string.Join(' ', clips));
            View.PartRemoveRequested += (block, part) => Ask($"{block} {part} out");   // a delete that the clips of the text cannot say goes this way
            View.Said += Told.Add;
        }

        public PlaylistView View { get; }

        public List<string> Asked { get; } = [];

        public List<string> Told { get; } = [];

        public long Revision { get; private set; }

        // the text changes, and the view reads it (as after a check) or not yet
        public void Write(string clips, bool read, string inLead = "")
        {
            text = Song.Replace("lead at 1 for 4, 5 for 4 {\n", $"lead at {clips} {{\n{inLead}", StringComparison.Ordinal);
            Revision++;
            if (read) Read();
        }

        public void Read()
        {
            View.Show(Parser.Parse(text, spec, new ParseOptions()), spec, []);
            View.Derive();
        }

        private void Ask(string what)
        {
            Asked.Add(what);
            Revision++;   // the edit is made
        }
    }

    [Fact]
    public void A_clip_says_whether_it_was_moved_or_its_edge_was_dragged() => WpfThread.Run(() =>
    {
        Held held = new();
        held.View.ChangeClip("lead", 1, 9, 4, 0);
        held.View.ChangeClip("lead", 1, 10, 3, 1);
        Assert.Equal(["lead 1 9 4 moved", "lead 1 10 3 edge"], held.Asked);
    });

    // A drag knew its clip by block and number only: when the song changed meanwhile, the clip that had that number by then was moved
    [Theory]
    [InlineData("1 for 2, 3 for 1, 13 for 4", true)]   // the second clip is another one
    [InlineData("1 for 4", true)]                       // there is no second clip
    [InlineData("1 for 4", false)]
    [InlineData("1 for 2, 3 for 1, 13 for 4", false)]   // changed, and not read by the view yet
    public void A_drag_that_is_let_go_after_the_song_changed_changes_nothing_and_says_so_once(string clips, bool read) => WpfThread.Run(() =>
    {
        Held held = new();
        Assert.True(held.View.HoldClip(At(held.View, 6.5)));
        held.View.DragClip(At(held.View, 8.5));
        held.Write(clips, read);
        held.View.DropClip(At(held.View, 8.5));
        Assert.Empty(held.Asked);
        Assert.Equal([PlaylistView.SongChanged], held.Told);
    });

    // a knob or a controller of the person writes its value a moment after it was turned
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_change_somewhere_else_during_a_drag_does_not_refuse_it(bool read) => WpfThread.Run(() =>
    {
        Held held = new();
        Assert.True(held.View.HoldClip(At(held.View, 6.5)));
        held.View.DragClip(At(held.View, 8.5));
        held.Write("1 for 4, 5 for 4, 17 for 4", read, "  gain -3 dB\n");
        held.View.DropClip(At(held.View, 8.5));
        Assert.Single(held.Asked);
        Assert.Empty(held.Told);
    });

    [Fact]
    public void A_drag_is_made_when_the_same_song_is_read_again_and_right_after_another_drag() => WpfThread.Run(() =>
    {
        Held held = new();
        Assert.True(held.View.HoldClip(At(held.View, 6.5)));
        held.Read();
        held.View.DragClip(At(held.View, 8.5));
        held.View.DropClip(At(held.View, 8.5));
        Assert.Single(held.Asked);
        // the next drag begins before the song of the first one is read, which happens while the clip is held
        Assert.True(held.View.HoldClip(At(held.View, 8.5)));
        held.Write("1 for 4, 7 for 4", read: true);
        held.View.DragClip(At(held.View, 10.5));
        held.View.DropClip(At(held.View, 10.5));
        Assert.Equal(2, held.Asked.Count);
        Assert.Empty(held.Told);
    });

    [Theory]
    [InlineData("1 for 2, 3 for 1, 13 for 4", true)]
    [InlineData("1 for 4, 5 for 4, 17 for 4", false)]   // changed somewhere else
    public void The_eraser_takes_no_other_clip_away_when_the_song_changed_while_the_button_was_down(string clips, bool other) => WpfThread.Run(() =>
    {
        Held held = new();
        held.View.Tool = PlaylistTool.Erase;
        Assert.True(held.View.ToolDown(At(held.View, 6.5)));
        held.Write(clips, read: false);
        Assert.True(held.View.NectarUp());
        Assert.Equal(other ? 0 : 1, held.Asked.Count);
        Assert.Equal(other ? 1 : 0, held.Told.Count);
    });

    // the first clip (bars 1 to 4) gets no notes in bars 2 and 3
    private static PlaylistView WithEmptyBars(params string[] by)
    {
        PlaylistView view = View();
        List<PlaylistClip> clips = view.Layout.Lines.Single(l => l.Clips.Any(c => c.Block == "lead")).Clips;
        clips[0] = clips[0] with { Silent = [new PlaylistSilence(2, 2, by)] };
        view.InvalidateVisual();
        view.UpdateLayout();
        return view;
    }

    [Fact]
    public void The_empty_bars_of_a_clip_say_whose_clip_is_not_there() => WpfThread.Run(() =>
    {
        PlaylistView one = WithEmptyBars("riff"), two = WithEmptyBars("riff", "theme");
        Assert.Equal("No notes: riff has no clip here", one.EmptyTip(At(one, 2.1)));
        Assert.Equal("No notes: riff, theme have no clip here", two.EmptyTip(At(two, 3.9)));
        double[] elsewhere = [1.5, 4.1, 5.5, 9.5];
        Assert.All(elsewhere, bar => Assert.Null(one.EmptyTip(At(one, bar))));
    });

    [Fact]
    public void The_empty_bars_go_along_with_a_clip_that_is_moved() => WpfThread.Run(() =>
    {
        PlaylistView view = WithEmptyBars("riff");
        Assert.True(view.HoldClip(At(view, 1.5)));
        view.DragClip(At(view, 9.5));
        Assert.Null(view.EmptyTip(At(view, 9.5)));
        Assert.NotNull(view.EmptyTip(At(view, 10.5)));
        Assert.Null(view.EmptyTip(At(view, 12.5)));
    });

    // one clip: the fill is faded in the empty bars only, and its edge at the top goes on over them
    [Fact]
    public void The_fill_of_the_empty_bars_is_faded_and_the_clip_stays_one() => WpfThread.Run(() =>
    {
        PlaylistView view = WithEmptyBars("riff");
        RenderTargetBitmap picture = new(1200, 400, 96, 96, PixelFormats.Pbgra32);
        picture.Render(view);
        byte[] pixels = new byte[1200 * 400 * 4];
        picture.CopyPixels(pixels, 1200 * 4, 0);
        Color Pixel(double bar, double down)
        {
            Point at = At(view, bar);
            int i = (((int)(at.Y + down) * 1200) + (int)at.X) * 4;
            return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
        }

        // 10 under the middle of the line, where no name is written
        Color sounds = Pixel(1.8, 10), empty = Pixel(2.5, 10);
        Assert.NotEqual(sounds, empty);
        Assert.Equal(empty, Pixel(3.5, 10));
        Assert.Equal(sounds, Pixel(4.5, 10));
        Assert.Equal(sounds, Pixel(5.5, 10));
        Assert.NotEqual(Pixel(9.5, 10), empty);   // no clip there: the row itself
        string[] line = view.Places().Split('\n').First(l => l.StartsWith("line|", StringComparison.Ordinal)).Split('|');
        double strip = 6 - (double.Parse(line[2], CultureInfo.InvariantCulture) / 2);   // 6 under the top of the line: over the faded part, under the edge
        Assert.Equal(Pixel(1.8, strip), Pixel(2.5, strip));
    });

    // a clip of a block that was built: its wave goes on over the faded bars, and they stay faded
    [Fact]
    public void The_empty_bars_of_a_clip_with_a_wave_are_faded_too() => WpfThread.Run(() =>
    {
        PlaylistView view = WithEmptyBars("riff");
        Color[] bare = Column(view, 2.5);
        Color faded = bare[^1];
        Assert.DoesNotContain(faded, Column(view, 1.8));
        float[] quiet = [.. Enumerable.Repeat(0.1f, 400)];
        view.SetWaveforms(new Dictionary<string, WavePeaks> { ["lead"] = new([.. quiet.Select(v => -v)], quiet, 40) }, 120);
        view.UpdateLayout();
        Color[] waved = Column(view, 2.5);
        Assert.NotEqual(bare, waved);   // the wave is drawn there
        Assert.Contains(faded, waved);   // and the bars around it are faded
    });

    // the colours of a clip from its middle down, at a bar
    private static Color[] Column(PlaylistView view, double bar)
    {
        RenderTargetBitmap picture = new(1200, 400, 96, 96, PixelFormats.Pbgra32);
        picture.Render(view);
        byte[] pixels = new byte[1200 * 400 * 4];
        picture.CopyPixels(pixels, 1200 * 4, 0);
        Point at = At(view, bar);
        return [.. Enumerable.Range(0, 11).Select(down => ((((int)at.Y + down) * 1200) + (int)at.X) * 4).Select(i => Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]))];
    }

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
