using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The scroll bar beside the views that draw their own rows, the height of the lines of the Playlist, and the end of a long hint.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class RowScrollBarTests : IDisposable
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip c at 1 for 4 {\n  chords Am F C G\n}\n\n"
        + "synth pad at 1 for 4 {\n  from c.notes -> notes\n}\n\nsynth bass at 1 for 4 {\n  from c.notes -> notes\n}\n\n"
        + "mixer mix {\n  from pad.audio -> audio1\n  from bass.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    public void Dispose() => PlaylistView.LineHeightChoice = null;

    private static void Lay(UIElement element, double width, double height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    // a long song leaves a thumb of a few pixels when only the share of the song in view counts
    [Theory]
    [InlineData(Orientation.Vertical, 10000, 1, 20)]
    [InlineData(Orientation.Horizontal, 10000, 1, 20)]
    [InlineData(Orientation.Vertical, 100, 100, 196)]     // half of the song in view: half of the 400 px, less the 4 px around it
    [InlineData(Orientation.Horizontal, 100, 100, 196)]
    public void The_thumb_of_a_bar_can_always_be_taken(Orientation way, double most, double inView, double length) => WpfThread.Run(() =>
    {
        bool down = way == Orientation.Vertical;
        ScrollBar bar = new() { Orientation = way, Maximum = most, ViewportSize = inView };
        Border around = new() { Child = bar };   // a control on its own has no style of the application
        Lay(around, down ? 12 : 400, down ? 400 : 12);
        Track track = (Track)bar.Template.FindName("PART_Track", bar);
        double Long(Size size) => down ? size.Height : size.Width;
        Assert.Equal(length, Long(track.Thumb.RenderSize), 0.5);
        double At() => track.Thumb.TranslatePoint(default, bar) is var p && down ? p.Y : p.X;
        Assert.Equal(2, At(), 0.5);
        bar.Value = most;
        Lay(around, down ? 12 : 400, down ? 400 : 12);
        Assert.Equal(398, At() + Long(track.Thumb.RenderSize), 0.5);   // the end of the song is the end of the bar
    });

    [Fact]
    public void The_bar_of_a_roll_follows_the_roll_and_moves_it() => WpfThread.Run(() =>
    {
        PianoRollView roll = new();
        RowScrollBar host = RowScrollBar.Beside(roll);
        Lay(host, 600, 300);
        Assert.Equal(Visibility.Visible, host.Bar.Visibility);
        Assert.Equal(roll.Rows.Most, host.Bar.Maximum);
        Assert.Equal(roll.Rows.At, host.Bar.Value);
        Assert.Equal(600 - RowScrollBar.BarWidth, roll.ActualWidth);
        host.Bar.Value = 40;
        Assert.Equal(40, roll.Rows.At);
        roll.ScrollRows(99999);
        Lay(host, 600, 300);
        Assert.Equal(host.Bar.Maximum, host.Bar.Value);
        Lay(host, 600, 5000);   // every row is in view: no bar, and the roll keeps its width
        Assert.Equal(Visibility.Hidden, host.Bar.Visibility);
        Assert.Equal(600 - RowScrollBar.BarWidth, roll.ActualWidth);
    });

    [Fact]
    public void In_metal_a_song_wider_than_the_playlist_has_a_horizontal_bar_that_moves_it() => WpfThread.Run(() =>
    {
        using InTheme metal = new(StudioTheme.Metal);
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new();
        view.Show(Parser.Parse(Song.Replace("at 1 for 4", "at 1 for 40", StringComparison.Ordinal), spec), spec, []);
        view.Derive();
        RowScrollBar host = RowScrollBar.Beside(view);
        void Look()
        {
            Lay(host, 900, 300);
            new RenderTargetBitmap(900, 300, 96, 96, PixelFormats.Pbgra32).Render(host);   // the view tells where it is when it draws
            Lay(host, 900, 300);
        }

        view.ZoomBars(-100);
        Look();
        Assert.Equal(Visibility.Collapsed, host.Across!.Visibility);   // all bars are in view
        view.ZoomBars(100);
        Look();
        Assert.Equal(Visibility.Visible, host.Across.Visibility);
        Assert.Equal(300 - RowScrollBar.BarWidth, view.ActualHeight);
        host.Across.Value = 7;
        Assert.Equal(7, view.Bars.At, 6);
        view.ScrollBarsTo(3);
        Look();
        Assert.Equal(3, host.Across.Value, 6);
        view.ScrollBarsTo(100);   // past the end of the song, as Shift and the wheel can go: the way back stays
        Look();
        Assert.Equal(100, host.Across.Value, 6);
    });

    [Fact]
    public void Where_the_minimap_moves_the_bars_there_is_no_second_bar()
    {
        Assert.Equal(0, new BarScroll(0, 40, 10, Needed: false).Most);
        Assert.Equal(30, new BarScroll(0, 40, 10, Needed: true).Most);
        Assert.Equal(0, new BarScroll(0, 10, 10, Needed: true).Most);
        Assert.Equal(35, new BarScroll(35, 40, 10, Needed: true).Most);
    }

    [Fact]
    public void The_lines_of_the_playlist_get_higher_and_no_lower_than_their_names() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new();
        view.Show(Parser.Parse(Song, spec), spec, []);
        view.Derive();
        RowScrollBar host = RowScrollBar.Beside(view);
        Lay(host, 900, 120);
        double before = view.Rows.All;
        List<double> kept = [];
        void Keep(double height) => kept.Add(height);
        PlaylistView.LineHeightChosen += Keep;
        try
        {
            view.ZoomLines(3);
            Assert.True(view.Rows.All > before);
            Assert.Equal([PlaylistView.LineHeight], kept);
            view.ZoomLines(-20);
            Assert.Equal(PlaylistView.LeastLine, PlaylistView.LineHeight);
            Assert.Equal(before, view.Rows.All);
            view.ZoomLines(50);
            Assert.Equal(PlaylistView.MostLine, PlaylistView.LineHeight);
            view.ZoomLines(0.05);   // against the limit: nothing is saved up
            PlaylistView.LineHeightChoice = 40;
            for (int i = 0; i < 20; i++) view.ZoomLines(0.05);   // a touchpad: each step is less than a pixel
            Assert.InRange(PlaylistView.LineHeight, 46, 50);     // one whole step is 48
        }
        finally
        {
            PlaylistView.LineHeightChosen -= Keep;
        }
    });

    [Fact]
    public void A_line_starts_at_36_and_can_be_as_low_as_24_in_metal() => WpfThread.Run(() =>
    {
        using InTheme metal = new(StudioTheme.Metal);
        Assert.Equal(36, PlaylistView.LineHeight);
        PlaylistView.LineHeightChoice = 1;
        Assert.Equal(24, PlaylistView.LineHeight);
    });

    [Fact]
    public void A_long_hint_follows_the_frames_only_while_it_is_in_a_window() => WpfThread.Run(() =>
    {
        InfoMarquee line = new() { Moves = true, Text = new string('w', 200) };
        Lay(line, 120, 20);
        Assert.False(line.Running);
        Window window = new() { Content = line, Width = 200, Height = 80, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show();
            WpfThread.PumpUntil(() => line.Running, 0, 10_000);
            window.Content = null;
            WpfThread.PumpUntil(() => !line.Running, 0, 10_000);
            Lay(line, 100, 20);
            Assert.False(line.Running);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_long_song_name_in_the_bar_scrolls_to_its_end(bool display) => WpfThread.Run(() =>
    {
        HintPanel panel = new() { SongName = "Neon After Midnight Agjpqy ÉÅ" };
        InfoMarquee name = display ? MainWindow.SongNameLine() : panel.SongLine;
        name.Text = panel.SongName;
        name.Moves = true;
        StackPanel around = new();
        if (display) around.Children.Add(name);
        FrameworkElement shown = display ? around : panel;
        Lay(shown, 110, 34);
        name.Step(0);
        name.Step(name.Machine.WaitMs);
        Assert.Equal(MarqueePhase.Out, name.Machine.Phase);
        while (name.Machine.Phase != MarqueePhase.Edge) name.Step(50);
        Assert.Equal(Math.Ceiling(name.TextWidth()) - name.ActualWidth, name.Machine.Offset, 1);
        if (!display) return;
        TextBlock plain = new() { Text = name.Text, FontFamily = name.Line.FontFamily, FontSize = name.Line.FontSize, FontWeight = name.Line.FontWeight };
        plain.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.Equal(plain.DesiredSize.Height, name.DesiredSize.Height, 1);   // the display does not grow
    });

    [Fact]
    public void The_end_of_a_long_hint_comes_into_view() => WpfThread.Run(() =>
    {
        InfoMarquee line = new() { Moves = true, Background = Brushes.Black };
        line.Line.Foreground = Brushes.White;
        line.Line.FontSize = 12;
        line.Text = "The first song of the folder is open and its sound is readyMMMM";
        Lay(line, 120, 20);
        line.Step(0);
        line.Step(line.Machine.WaitMs);   // the wait ends
        while (line.Machine.Phase != MarqueePhase.Edge) line.Step(50);
        Lay(line, 120, 20);
        RenderTargetBitmap picture = new(120, 20, 96, 96, PixelFormats.Pbgra32);
        picture.Render(line);
        byte[] pixels = new byte[120 * 20 * 4];
        picture.CopyPixels(pixels, 120 * 4, 0);
        line.Text = string.Empty;   // it follows the frames of the screen while it scrolls
        int ink = 0;
        for (int y = 0; y < 20; y++)
        {
            for (int x = 90; x < 120; x++) if (pixels[(((y * 120) + x) * 4) + 1] > 160) ink++;
        }

        Assert.True(ink > 40, $"the end of the text is missing: {ink} bright pixels in the last 30 columns");
    });
}
