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
        Assert.Equal(["-", "100", "+", "map", "lights", "fit"], bar.Select(b => b.Act));
        Assert.Equal(800 - 12, bar[^1].Box.Right);
        for (int i = 1; i < bar.Length; i++) Assert.Equal(bar[i - 1].Box.Right, bar[i].Box.Left);
        Assert.Empty(BlockGraphView.ZoomBar(150, 600));
    }

    [Fact]
    public void Every_button_has_its_own_short_tooltip()
    {
        string[] tips = [.. BlockGraphView.ZoomBar(800, 600).Select(b => BlockGraphView.ZoomTip(b.Act))];
        Assert.Equal(["Zoom out", "Zoom to 100%", "Zoom in", "Mini map", "Play lights", "Fit the board (F)"], tips);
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
