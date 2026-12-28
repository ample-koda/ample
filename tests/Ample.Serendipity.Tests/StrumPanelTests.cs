using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.MidiLive;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>The Patterns panel with the strum of a guitar: painting, what is written, the sections, and the place beside the mixer.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class StrumPanelTests
{
    private const string Song = """
        ample 4
        composition "iron-tide" tempo 120 key E meter 4/4

        guitar chug at 1 for 16 {
          chords E5 E5 G5 A5
          strum D.DD.DD.D.DD.DD.
        }

        master out {
          from chug.audio -> in
        }
        """;

    private const string Parts = "  patterns verse=D...D.u.D.u.D.u. / fill=DdDdDdDdDUDUDUDU / chorus=D.xUxudUD.dUxudU\n  song verse*4 fill*1 chorus*8\n";

    [Theory]
    [InlineData(16, 4.0, 4, true, "1 e & a 2")]
    [InlineData(12, 3.0, 4, true, "1 e & a 2")]
    [InlineData(8, 4.0, 2, true, "1 & 2 & 3")]
    [InlineData(12, 4.0, 3, true, "1   2 ")]
    [InlineData(14, 3.5, 4, true, "1 e & a 2")]
    [InlineData(10, 4.0, 4, false, "1 2 3 4 5")]   // the steps do not fit the beats: numbers
    [InlineData(3, 4.0, 4, false, "1 2 3")]
    public void The_steps_stand_together_per_beat(int width, double beats, int steps, bool beat, string counts)
    {
        (int Steps, bool Beat) group = StrumModel.Group(width, beats);
        Assert.Equal((steps, beat), group);
        Assert.Equal(counts, string.Join(' ', Enumerable.Range(0, Math.Min(width, 5)).Select(i => StrumModel.Count(i, group))));
    }

    [Fact]
    public void A_stroke_rings_until_the_next_one_and_a_mute_ends_it() =>
        Assert.Equal("..rr.r.....r", string.Concat(StrumModel.Rings([".D..", "u.x.", ".xU."]).Select(r => r ? 'r' : '.')).PadRight(12, '.'));

    [Fact]
    public Task A_drag_is_one_change_and_one_step_of_undo() => Run(Song, (doc, panel) =>
    {
        int changes = 0;
        doc.TextChanged += () => changes++;
        panel.ChooseStroke('x');
        panel.Grid.Press(1, 'x');
        panel.Grid.Paint(2);
        panel.Grid.Paint(4);
        Assert.Equal("DxxDxDD.D.DD.DD.", panel.Grid.Shown);
        Assert.Contains("strum D.DD.DD.D.DD.DD.", doc.Text, StringComparison.Ordinal);   // nothing is written while the button is down
        panel.Grid.Release();
        Assert.Contains("strum DxxDxDD.D.DD.DD.", doc.Text, StringComparison.Ordinal);
        Assert.Equal(1, changes);
        Assert.Equal("DxxDxDD.D.DD.DD.", panel.Line);
        WpfThread.PumpUntilChecked(doc);
        Assert.Equal("DxxDxDD.D.DD.DD.", panel.Grid.Shown);
        doc.Undo();
        WpfThread.PumpUntilChecked(doc);
        Assert.Contains("strum D.DD.DD.D.DD.DD.", doc.Text, StringComparison.Ordinal);
        Assert.Equal("D.DD.DD.D.DD.DD.", panel.Grid.Shown);
    });

    // the mouse was seen on step 2 and then on step 8: the steps between them were left out
    [Fact]
    public Task A_fast_drag_paints_the_steps_the_mouse_went_over() => Run(Song, (doc, panel) =>
    {
        panel.Measure(new Size(1100, 400));
        panel.Arrange(new Rect(0, 0, 1100, 400));
        Point On(int step) => panel.Grid.Keys[step].TranslatePoint(new Point(panel.Grid.Keys[step].ActualWidth / 2, panel.Grid.Keys[step].ActualHeight / 2), panel.Grid);
        panel.Grid.PressAt(On(1), 'x');
        panel.Grid.PaintTo(On(7));
        Assert.Equal("DxxxxxxxD.DD.DD.", panel.Grid.Shown);
        panel.Grid.PaintTo(new Point(On(7).X, -400));   // out of the steps and back somewhere else: nothing on the way
        panel.Grid.PaintTo(new Point(On(12).X, -400));
        panel.Grid.PaintTo(On(12));
        panel.Grid.Release();
        Assert.Contains("strum DxxxxxxxD.DDxDD.", doc.Text, StringComparison.Ordinal);
    });

    // a song with an error makes no sound: the window takes the loop back without anything that plays
    [Fact]
    public Task The_button_says_Loop_again_when_the_loop_could_not_start() => Run(Song, (doc, panel) =>
    {
        string Button() => All(panel).OfType<ToggleButton>().Select(AutomationProperties.GetName).Single(n => n.Contains("the guitar", StringComparison.Ordinal));
        Assert.Equal("Loop the guitar", Button());
        doc.ShowBlockLoop("chug");
        Assert.Equal("Stop the loop of the guitar", Button());
        doc.ShowBlockLoop(null);
        Assert.Equal("Loop the guitar", Button());
    });

    [Fact]
    public Task The_same_stroke_again_lets_the_string_ring_and_Escape_takes_a_drag_back() => Run(Song, (doc, panel) =>
    {
        panel.Grid.Press(0, 'D');
        panel.Grid.Paint(2);
        Assert.StartsWith("...D", panel.Grid.Shown, StringComparison.Ordinal);
        Assert.True(panel.Grid.CancelDrag());
        Assert.False(panel.Grid.CancelDrag());
        Assert.Equal("D.DD.DD.D.DD.DD.", panel.Grid.Shown);
        Assert.Contains("strum D.DD.DD.D.DD.DD.", doc.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_second_change_before_the_song_is_read_keeps_the_first() => Run(Song, (doc, panel) =>
    {
        StrumKey[] keys = [.. panel.Grid.Keys];
        panel.ChooseStroke('u');
        keys[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // the keyboard and a screen reader
        Assert.NotEqual(doc.Revision, doc.ParsedRevision);
        keys[4].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Contains("strum DuDDuDD.D.DD.DD.", doc.Text, StringComparison.Ordinal);
        Assert.Equal("Up, soft", AutomationProperties.GetItemStatus(keys[4]));
        Assert.Same(keys[4], panel.Grid.Keys[4]);   // the same key stays, so the keyboard stays on it
        WpfThread.PumpUntilChecked(doc);
        Assert.Equal("DuDDuDD.D.DD.DD.", panel.Grid.Shown);
    });

    [Fact]
    public Task A_change_and_its_undo_before_the_song_is_read_show_the_song() => Run(Song, (doc, panel) =>
    {
        panel.Grid.Press(1, 'D');
        panel.Grid.Release();
        doc.Undo();
        WpfThread.PumpUntilChecked(doc);
        WpfThread.PumpUntil(() => panel.Grid.Shown == "D.DD.DD.D.DD.DD.");
        Assert.Equal("D.DD.DD.D.DD.DD.", panel.Grid.Shown);
    });

    [Fact]
    public Task The_sections_are_there_only_when_the_song_has_them() => Run(Song, (doc, panel) =>
    {
        Assert.Equal(Visibility.Collapsed, panel.Sections.Visibility);
        Named<Button>(panel, "Add a section to the song").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WpfThread.PumpUntilChecked(doc);
        Assert.Equal(Visibility.Visible, panel.Sections.Visibility);
        Assert.Contains("song pattern", doc.Text, StringComparison.Ordinal);
        Named<Button>(panel, "Add a bar to the strum").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(32, panel.Grid.Keys.Count);
        Named<Button>(panel, "Remove bar 2 of the strum").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(16, panel.Grid.Keys.Count);
    });

    [Fact]
    public Task A_section_shows_its_pattern_and_a_change_goes_there() => Run(WithParts, (doc, panel) =>
    {
        UIElementCollection clips = panel.Sections.Children;
        Assert.Equal(3, clips.Count);
        ((Button)clips[2]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal("D.xUxudUD.dUxudU", panel.Grid.Shown);
        Assert.Equal("chorus", StepEditors.ChosenPattern(doc.Path + "\nchug"));   // Properties shows the same one
        panel.Grid.Press(1, 'D');
        panel.Grid.Release();
        Assert.Contains("chorus=DDxUxudUD.dUxudU", doc.Text, StringComparison.Ordinal);
        Assert.Contains("strum D.DD.DD.D.DD.DD.", doc.Text, StringComparison.Ordinal);
        Assert.Equal("chorus=DDxUxudUD.dUxudU   song verse*4 fill chorus*8", panel.Line.Replace("fill*1", "fill", StringComparison.Ordinal));
    });

    [Fact]
    public Task The_step_that_sounds_is_lit() => Run(WithParts, (doc, panel) =>
    {
        doc.ChoosePattern("chug", "chorus");
        panel.Read();
        doc.SetPlayBar(6.25);   // the chorus begins at bar 6
        Assert.Equal(4, panel.Grid.Head);
        Assert.Equal("1.2.1", panel.Place);
        doc.SetPlayBar(5.25);   // the fill plays, not what is shown
        Assert.Equal(-1, panel.Grid.Head);
    });

    [Fact]
    public Task A_strum_that_cannot_be_read_says_why_and_can_start_again() => Run(Song.Replace("D.DD.DD.D.DD.DD.", "D.Q.", StringComparison.Ordinal), (doc, panel) =>
    {
        Button again = Named<Button>(panel, "Start the strum again");
        Assert.Equal(Visibility.Visible, again.Visibility);
        again.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Contains("strum D...D...D.u.D.u.", doc.Text, StringComparison.Ordinal);
        Assert.Equal("D...D...D.u.D.u.", panel.Grid.Shown);
    });

    [Fact]
    public Task Another_block_leaves_the_guitar_and_a_closed_panel_listens_to_nothing() => Run(Song, (doc, panel) =>
    {
        panel.Hold(doc, "out");
        Assert.Equal("chug", panel.Block);
        ((IStudioPanel)panel).Closed();
        doc.SetParameter("chug", "strum", "D...............");
        WpfThread.PumpUntilChecked(doc);
        Assert.Equal("D.DD.DD.D.DD.DD.", panel.Grid.Shown);
        ((IStudioPanel)panel).Opened();
        Assert.Equal("D...............", panel.Grid.Shown);
        panel.Hold(null, null);
        Assert.Null(panel.Block);
    });

    [Theory]
    [InlineData("1", 1)]
    [InlineData(" 999 ", 999)]
    [InlineData("0", null)]
    [InlineData("1000", null)]
    [InlineData("four", null)]
    [InlineData("-2", null)]
    public void The_bars_of_a_section_are_a_number_or_refused(string typed, int? bars) => Assert.Equal(bars, StepEditors.SectionBars(typed));

    [Theory]
    [InlineData(700, new[] { 4, 1, 8 }, true)]
    [InlineData(1100, new[] { 1 }, true)]
    [InlineData(300, new[] { 1, 1, 1, 1, 1, 1 }, false)]   // too many for the room: it scrolls
    public void The_sections_fill_the_room_and_stay_readable(double room, int[] bars, bool fits)
    {
        IReadOnlyList<double> widths = StrumSections.Widths(bars, room);
        double all = widths.Sum() + (2 * (widths.Count - 1)) + 8;
        Assert.All(widths, w => Assert.True(w >= 64));
        Assert.Equal(fits, all <= room);
        if (fits) Assert.InRange(all, room - bars.Length, room);
    }

    [Theory]
    [InlineData(174)]
    [InlineData(226)]
    [InlineData(330)]
    public Task A_low_panel_still_shows_the_whole_steps(double high) => Run(WithParts, (_, panel) =>
    {
        (panel.Width, panel.Height) = (900, high);
        for (int pass = 0; pass < 3; pass++)
        {
            panel.Measure(new Size(900, high));
            panel.Arrange(new Rect(0, 0, 900, high));
            panel.UpdateLayout();
        }

        ScrollViewer view = (ScrollViewer)panel.Grid.Parent;
        Assert.True(panel.Grid.ActualHeight <= view.ViewportHeight + 0.5, $"{panel.Grid.ActualHeight} in {view.ViewportHeight}");
    });

    [Theory]
    [InlineData(1100, 250, 1)]
    [InlineData(1100, 250, 4)]
    [InlineData(520, 200, 1)]
    [InlineData(2400, 380, 2)]
    public Task The_keys_fit_the_room_and_keep_their_least_size(double wide, double high, int bars) => Run(Song, (_, _) =>
    {
        StrumGrid grid = new();
        string bar = "D.DD.DD.D.DD.DD.";
        grid.Show([.. Enumerable.Repeat(bar, bars)], 16, 4, null, true);
        grid.Fit(new Size(wide, high));
        grid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        grid.Arrange(new Rect(grid.DesiredSize));
        grid.UpdateLayout();
        Assert.True(grid.DesiredSize.Width <= wide, $"{grid.DesiredSize.Width} in {wide}");
        Assert.All(grid.Keys, k => Assert.True(k.ActualWidth >= StrumGrid.Narrow && k.ActualHeight >= StrumGrid.Low, $"{k.ActualWidth} x {k.ActualHeight}"));
        for (int i = 0; i < grid.Keys.Count; i++)
        {
            Point middle = grid.Keys[i].TranslatePoint(new Point(grid.Keys[i].ActualWidth / 2, grid.Keys[i].ActualHeight / 2), grid);
            Assert.Equal(i, grid.StepAt(middle));
        }
    });

    [Fact]
    public void A_guitar_opens_its_patterns_beside_the_mixer() => MainWindowRig.Check(
        rig =>
        {
            Assert.Null(rig.Window.Panel(MainWindow.PatternsId));
            Assert.Equal("mixer", PanelLayout.OnDemand.Single(p => p.Id == MainWindow.PatternsId).NextTo);
            MenuItem item = Items((Menu)rig.Window.FindName("MainMenu")).Single(i => i.Tag as string == "panel:patterns");
            item.IsChecked = true;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            AvalonDock.Layout.LayoutAnchorable panel = rig.Window.Panel(MainWindow.PatternsId)!;
            Assert.True(panel.IsVisible);
            Assert.True(panel.IsSelected);
            Assert.Same(rig.Window.Panel("errors")!.Parent, panel.Parent);
            string xml = rig.Window.SerializeDock()!;
            Assert.True(rig.Window.RestoreDock(xml));   // a kept layout brings it back
            Assert.IsType<StrumPanel>(rig.Window.Panel(MainWindow.PatternsId)!.Content);
        },
        sourceControl: false,
        history: false);

    [Fact]
    public Task The_chosen_stroke_is_seen_in_the_look_of_an_open_project() => Run(Song, (doc, _) =>
    {
        using InTheme colours = new(StudioTheme.Metal);
        EditorButtons.ApplyApp(ProjectLooks.Default);
        StrumPanel panel = new() { Width = 1100, Height = 330 };
        ((IStudioPanel)panel).Opened();
        panel.Hold(doc, "chug");
        panel.ChooseStroke('x');
        panel.Measure(new Size(1100, 330));
        panel.Arrange(new Rect(0, 0, 1100, 330));
        panel.UpdateLayout();
        Brush Back(string stroke)
        {
            ToggleButton key = Named<ToggleButton>(panel, "Stroke " + stroke);
            return ((Border)key.Template.FindName("Box", key)).Background;
        }

        Assert.Same(StudioMaterials.UnderlinedKey, Back("Mute"));
        Assert.NotSame(StudioMaterials.UnderlinedKey, Back("Down"));
        ((IStudioPanel)panel).Closed();
    });

    [ShotFact]
    public Task Pictures() => Run(WithParts, (doc, _) =>
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;
        Directory.CreateDirectory(dir);
        string theme = Environment.GetEnvironmentVariable("AMPLE_SHOT_THEME") ?? StudioTheme.Metal;
        using InTheme colours = new(theme);
        EditorButtons.ApplyApp(ProjectLooks.Default);   // as the Studio does when a project opens
        foreach ((string name, string pattern, Size size, int bars) in new[]
        {
            ("wide", "chorus", new Size(1130, 330), 1), ("low", "chorus", new Size(760, 226), 1), ("bars", "verse", new Size(1130, 330), 3), ("plain", DrumPatternSet.Main, new Size(1130, 290), 1),
        })
        {
            doc.ChoosePattern("chug", pattern);
            StrumPanel panel = new() { Width = size.Width, Height = size.Height };
            ((IStudioPanel)panel).Opened();
            panel.Hold(doc, "chug");
            Border host = new() { Child = panel, Width = size.Width, Height = size.Height };
            host.SetResourceReference(Border.BackgroundProperty, "Back");
            for (int pass = 0; pass < 3; pass++)
            {
                host.Measure(size);
                host.Arrange(new Rect(size));
                host.UpdateLayout();
                if (pass == 0 && bars > 1) panel.Grid.Show([.. Enumerable.Repeat("D...D.u.D.u.D.u.", bars)], 16, 4, StudioMaterials.On ? doc.GroupColours.OfBlock("chug") : null, true);
                panel.Grid.ShowHead(4);
            }

            RenderTargetBitmap bmp = new((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
            bmp.Render(host);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using FileStream stream = File.Create(Path.Combine(dir, $"strum-{theme}-{name}.png"));
            png.Save(stream);
            ((IStudioPanel)panel).Closed();
        }
    });

    private static string WithParts => Song.Replace("DD.DD.\n}", "DD.DD.\n" + Parts + "}", StringComparison.Ordinal);

    private static IEnumerable<MenuItem> Items(ItemsControl menu) => menu.Items.OfType<MenuItem>().SelectMany(i => Items(i).Prepend(i));

    private static T Named<T>(DependencyObject root, string name)
        where T : FrameworkElement => All(root).OfType<T>().First(e => AutomationProperties.GetName(e) == name);

    private static IEnumerable<DependencyObject> All(DependencyObject root) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root)).Select(i => VisualTreeHelper.GetChild(root, i)).SelectMany(c => All(c).Prepend(c));

    private static async Task Run(string song, Action<SongDocument, StrumPanel> check)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-strum-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), song);
                StrumPanel panel = new() { Width = 1100, Height = 330 };
                try
                {
                    WpfThread.PumpUntilChecked(doc);
                    ((IStudioPanel)panel).Opened();
                    panel.Hold(doc, "chug");
                    panel.Measure(new Size(1100, 330));
                    panel.Arrange(new Rect(0, 0, 1100, 330));
                    panel.UpdateLayout();
                    check(doc, panel);
                }
                finally
                {
                    ((IStudioPanel)panel).Closed();
                    doc.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }
}
