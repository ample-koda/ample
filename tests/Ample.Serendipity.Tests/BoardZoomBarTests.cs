using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The zoom bar of the board (owner, 2026-12-08): the play lights switch moved there from the top bar, between Map and Fit as on the web,
/// and every button has a short tooltip.
/// </summary>
public sealed class BoardZoomBarTests
{
    [Fact]
    public void The_bar_has_lights_between_map_and_fit_and_ends_at_the_right()
    {
        (System.Windows.Rect Box, string Act)[] bar = BlockGraphView.ZoomBar(800, 600);
        Assert.Equal(["-", "100", "+", "map", "lights", "waves", "fit"], bar.Select(b => b.Act));
        Assert.Equal(800 - 12, bar[^1].Box.Right);
        for (int i = 1; i < bar.Length; i++) Assert.Equal(bar[i - 1].Box.Right, bar[i].Box.Left);
        Assert.Empty(BlockGraphView.ZoomBar(150, 600));
    }

    [Fact]
    public void Every_button_has_its_own_short_tooltip()
    {
        string[] tips = [.. BlockGraphView.ZoomBar(800, 600).Select(b => BlockGraphView.ZoomTip(b.Act))];
        Assert.Equal(["Zoom out", "Zoom to 100%", "Zoom in", "Mini map", "Play lights", "Waveforms (Ctrl+Alt+W)", "Fit the board (F)"], tips);
    }

    [Fact]
    public void A_hover_on_a_button_opens_its_tooltip_above_it_and_a_move_off_closes_it()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            Window? win = null;
            try
            {
                BlockGraphView board = new();
                win = new Window { Width = 800, Height = 600, Content = board, ShowActivated = false, Left = -2000, Top = -2000 };
                win.Show();
                WpfThread.PumpUntil(() => board.ActualWidth > 0, leastMs: 0, limitMs: 10_000);
                (System.Windows.Rect Box, string Act) lights = BlockGraphView.ZoomBar(board.ActualWidth, board.ActualHeight).Single(b => b.Act == "lights");
                board.UpdateHover(new System.Windows.Point(lights.Box.X + 5, lights.Box.Y + 5));   // what the board's mouse move runs
                WpfThread.PumpUntil(() => board.OpenZoomTip is not null, leastMs: 0, limitMs: 5_000);
                System.Windows.Controls.ToolTip tip = board.OpenZoomTip!;
                Assert.Equal("Play lights", tip.Content);
                Assert.True(tip.VerticalOffset + Math.Max(tip.ActualHeight, 1) <= lights.Box.Top, "the tip lies above the button, never over it");
                board.UpdateHover(new System.Windows.Point(20, 20));
                Assert.Null(board.OpenZoomTip);
            }
            catch (Exception exception) { failure = exception; }
            finally { win?.Close(); }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_switch_that_is_on_looks_different_from_one_that_is_off_also_under_the_mouse() => WpfThread.Run(() =>
    {
        bool before = BlockGraphView.LightsOn;
        try
        {
            BlockGraphView board = new();
            board.Measure(new Size(800, 600));
            board.Arrange(new Rect(0, 0, 800, 600));
            Rect lights = BlockGraphView.ZoomBar(800, 600).Single(b => b.Act == "lights").Box;
            string Look(bool on, bool hover)
            {
                BlockGraphView.LightsOn = on;
                board.UpdateHover(hover ? new Point(lights.X + 5, lights.Y + 5) : new Point(20, 20));
                board.InvalidateVisual();
                board.UpdateLayout();
                System.Windows.Media.Imaging.RenderTargetBitmap picture = new(800, 600, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                picture.Render(board);
                byte[] pixel = new byte[4];
                picture.CopyPixels(new Int32Rect((int)lights.X + 4, (int)lights.Y + 4, 1, 1), pixel, 4, 0);   // beside the word
                return Convert.ToHexString(pixel);
            }

            string[] looks = [Look(false, false), Look(false, true), Look(true, false), Look(true, true)];
            Assert.Equal(4, looks.Distinct().Count());
        }
        finally
        {
            BlockGraphView.LightsOn = before;
        }
    });

    [Fact]
    public void The_waveform_button_switches_the_waveforms_and_says_so() => WpfThread.Run(() =>
    {
        List<bool> told = [];
        void Told(bool on) => told.Add(on);
        BlockGraphView.WavesSwitched += Told;
        try
        {
            BlockGraphView board = new();
            board.RunZoomAct("waves");
            Assert.False(board.ShowWaveforms);
            board.RunZoomAct("waves");
            Assert.True(board.ShowWaveforms);
            Assert.Equal([false, true], told);
        }
        finally
        {
            BlockGraphView.WavesSwitched -= Told;
        }
    });

    [Theory]
    [InlineData("map")]
    [InlineData("lights")]
    [InlineData("waves")]
    [InlineData("fit")]
    public void The_icons_of_the_bar_stay_inside_their_box(string act)
    {
        Rect box = BoardIcons.Of(act)!.Bounds;
        Assert.True(box.X >= 1 && box.Y >= 1 && box.Right <= BoardIcons.Size - 1 && box.Bottom <= BoardIcons.Size - 1, box.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_lights_button_switches_the_lights_and_says_so()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            bool was = BlockGraphView.LightsOn;
            List<bool> told = [];
            void Told(bool on) => told.Add(on);
            BlockGraphView.LightsSwitched += Told;
            try
            {
                BlockGraphView.LightsOn = true;
                BlockGraphView board = new();
                board.RunZoomAct("lights");
                Assert.False(BlockGraphView.LightsOn);
                board.RunZoomAct("lights");
                Assert.True(BlockGraphView.LightsOn);
                Assert.Equal([false, true], told);
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                BlockGraphView.LightsSwitched -= Told;
                BlockGraphView.LightsOn = was;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
