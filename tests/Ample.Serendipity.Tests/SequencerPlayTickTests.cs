using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The two places a playing sequencer moves its playhead (#2097): a tick of the player while the sequencer is shown, and the moment it is shown again after
/// ticks behind another tab. Both move only the playhead layer: the playlist is not drawn again, and the line stands at the bar that plays.
/// </summary>
public sealed class SequencerPlayTickTests
{
    [Fact]
    public async Task A_tick_while_the_sequencer_is_shown_moves_only_the_playhead_layer()
    {
        (StudioSession session, string folder) = await SequencerPlayFrameTimeTests.Project();
        try
        {
            WpfThread.Run(() =>
            {
                (SequencerView view, Grid host, Window window) = Shown(session);
                try
                {
                    SequencerView.PlaylistView playlist = view.PlaylistForTest;
                    Assert.True(view.IsVisible);
                    view.TickTo(1);
                    view.UpdateLayout();
                    int full = playlist.FullRenders;
                    for (int f = 1; f <= 60; f++)
                    {
                        view.TickTo(1 + (f / 30.0) * 4);
                        view.UpdateLayout();
                    }

                    Assert.Equal(full, playlist.FullRenders);
                    AssertLineAt(playlist, 9);
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            session.Dispose();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Shown_again_after_ticks_behind_another_tab_the_line_catches_up_without_a_full_draw()
    {
        (StudioSession session, string folder) = await SequencerPlayFrameTimeTests.Project();
        try
        {
            WpfThread.Run(() =>
            {
                (SequencerView view, Grid host, Window window) = Shown(session);
                try
                {
                    SequencerView.PlaylistView playlist = view.PlaylistForTest;
                    view.TickTo(2);
                    view.UpdateLayout();
                    host.Visibility = Visibility.Hidden;   // another tab in front: the layout stays, the view is not visible
                    view.UpdateLayout();
                    Assert.False(view.IsVisible);
                    int full = playlist.FullRenders;
                    view.TickTo(5);
                    view.TickTo(9.5);   // ticks behind the other tab move nothing on screen
                    view.UpdateLayout();
                    host.Visibility = Visibility.Visible;
                    view.UpdateLayout();
                    Assert.True(view.IsVisible);
                    Assert.Equal(full, playlist.FullRenders);
                    AssertLineAt(playlist, 9.5);
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            session.Dispose();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    // the sequencer of the frame-time test in a window that is shown (off screen, not activated), so IsVisible is true as in the Studio
    private static (SequencerView View, Grid Host, Window Window) Shown(StudioSession session)
    {
        SequencerView view = new(session, Path.Combine(session.ProjectRoot, "sequences", "big.seq"));
        view.Show(SequencerPlayFrameTimeTests.BigSequence());
        Grid host = new() { Width = 1600, Height = 900 };
        host.Children.Add(view);
        Window window = new()
        {
            Content = host,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            Left = -20000,
            Top = -20000,
        };
        window.Show();
        window.UpdateLayout();
        return (view, host, window);
    }

    private static void AssertLineAt(SequencerView.PlaylistView playlist, double bar)
    {
        int w = (int)Math.Ceiling(playlist.ActualWidth), h = (int)Math.Ceiling(playlist.ActualHeight);
        RenderTargetBitmap picture = new(w, h, 96, 96, PixelFormats.Pbgra32);
        picture.Render(playlist);
        int x = (int)Math.Round(playlist.XOfBar(bar));
        Assert.True(x + 15 < w, $"bar {bar} at {x} lies outside the playlist ({w} wide)");
        double at = SequencerPlayheadLayerTests.Column(picture, x, 2, Math.Min(h - 2, 400));
        double beside = SequencerPlayheadLayerTests.Column(picture, x + 15, 2, Math.Min(h - 2, 400));
        Assert.True(at > beside + 40, $"no playhead line at bar {bar}: column {at:0} against {beside:0} beside it");
    }
}
