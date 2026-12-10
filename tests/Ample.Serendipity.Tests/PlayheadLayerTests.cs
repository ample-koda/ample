using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>
/// While a song plays, the arrangement and the roll move only their playhead layer and do not draw the whole view again (perf review #12), and the layer shows the
/// playhead where the bar is.
/// </summary>
public sealed class PlayheadLayerTests
{
    private static void Sta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    /// <summary>The mean brightness of a column of the picture between two heights (0 to 255).</summary>
    private static double Column(BitmapSource picture, int x, int top, int bottom, Func<byte, byte, byte, double> measure)
    {
        int height = bottom - top;
        byte[] pixels = new byte[height * 4];
        picture.CopyPixels(new Int32Rect(x, top, 1, height), pixels, 4, 0);
        double sum = 0;
        for (int i = 0; i < height; i++) sum += measure(pixels[(i * 4) + 2], pixels[(i * 4) + 1], pixels[i * 4]);
        return sum / height;
    }

    private static RenderTargetBitmap Picture(FrameworkElement view)
    {
        RenderTargetBitmap picture = new((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(view);
        return picture;
    }

    [Fact]
    public void Playing_moves_the_playhead_of_the_arrangement_without_drawing_its_lanes_again()
    {
        Sta(() =>
        {
            TimelineView view = PlayheadFrameTimeTests.Timeline(1600, 1000);
            int before = view.FullRenders;
            for (int f = 0; f < 60; f++)
            {
                view.SetPlayBar(1 + (f / 30.0));
                view.UpdateLayout();
            }

            Assert.Equal(before, view.FullRenders);

            view.SetPlayBar(9);
            view.UpdateLayout();
            RenderTargetBitmap picture = Picture(view);
            int x = (int)Math.Round(view.BarX(8));
            double at = Column(picture, x, 80, 900, (r, g, b) => (r + g + b) / 3.0), beside = Column(picture, x + 15, 80, 900, (r, g, b) => (r + g + b) / 3.0);
            Assert.True(at > beside + 40, $"no playhead line at bar 9: column {at:0} against {beside:0} beside it");
        });
    }

    /// <summary>Reads one pixel as (red, green, blue).</summary>
    private static (byte R, byte G, byte B) Pixel(BitmapSource picture, int x, int y)
    {
        byte[] p = new byte[4];
        picture.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return (p[2], p[1], p[0]);
    }

    [Fact]
    public void The_played_band_lies_under_the_clips_so_a_played_clip_keeps_its_colour()
    {
        Sta(() =>
        {
            TimelineView view = PlayheadFrameTimeTests.Timeline(1600, 1000);
            view.SetPlayBar(9);
            view.UpdateLayout();
            RenderTargetBitmap picture = Picture(view);
            Rect clip = view.ClipBox(0, 0);   // lane 1 plays bars 1 to 16; the playhead is at bar 9
            int y = (int)(clip.Bottom - 4), played = (int)Math.Round(view.BarX(5.37)), unplayed = (int)Math.Round(view.BarX(12.37));
            Assert.True(played > clip.Left + 60 && unplayed < clip.Right - 4, $"the test points lie outside the clip {clip} ({played}, {unplayed})");
            Assert.Equal(Pixel(picture, unplayed, y), Pixel(picture, played, y));

            // the band still shows where no clip is: in the 4 pixels between the top of the lane and its clip, a played and an unplayed column differ
            int gap = (int)(clip.Top - 2);
            Assert.NotEqual(Pixel(picture, unplayed, gap), Pixel(picture, played, gap));
        });
    }

    [Fact]
    public void Playing_moves_the_playhead_of_the_roll_without_drawing_its_notes_again()
    {
        Sta(() =>
        {
            PianoRollView roll = PlayheadFrameTimeTests.Roll(1600, 900);
            int before = roll.FullRenders;
            for (int f = 0; f < 60; f++)
            {
                roll.SetPlayBar(1 + (f / 30.0));
                roll.UpdateLayout();
            }

            Assert.Equal(before, roll.FullRenders);

            roll.SetPlayBar(2);
            roll.UpdateLayout();
            RenderTargetBitmap picture = Picture(roll);
            int x = (int)Math.Round(roll.XOfBar(2));
            double at = Column(picture, x, 40, 400, (r, g, b) => r - g), beside = Column(picture, x + 15, 40, 400, (r, g, b) => r - g);
            Assert.True(at > beside + 20, $"no playhead line at bar 2: red over green {at:0} against {beside:0} beside it");
        });
    }
}
