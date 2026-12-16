using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The waveforms in the FL look (owner, 2026-12-14): the player strip draws the played part bright and the rest dim, moves only its play layer while a song
/// plays, and every block's clip waveform has the colour the web app gives that block.
/// </summary>
public sealed class WaveformLookTests
{
    private static void Sta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static WaveformView Strip()
    {
        // ten seconds of a steady loud tone: the shape is the same everywhere, so only the played part can make a column brighter
        float[] min = Enumerable.Repeat(-0.8f, 2000).ToArray(), max = Enumerable.Repeat(0.8f, 2000).ToArray();
        WaveformView view = new() { Width = 800, Height = 80 };
        view.Show(new WavePeaks(min, max, 10), 120, 4);
        view.Measure(new Size(800, 80));
        view.Arrange(new Rect(0, 0, 800, 80));
        view.UpdateLayout();
        return view;
    }

    private static double Brightness(FrameworkElement view, int x)
    {
        RenderTargetBitmap picture = new((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(view);
        int top = 30, height = 30;
        byte[] pixels = new byte[height * 4];
        picture.CopyPixels(new Int32Rect(x, top, 1, height), pixels, 4, 0);
        double sum = 0;
        for (int i = 0; i < height; i++) sum += (pixels[(i * 4) + 2] + pixels[(i * 4) + 1] + pixels[i * 4]) / 3.0;
        return sum / height;
    }

    [Fact]
    public void Playing_moves_only_the_play_layer_of_the_strip()
    {
        Sta(() =>
        {
            WaveformView view = Strip();
            int before = view.FullRenders;
            for (int f = 0; f < 120; f++)
            {
                view.SetPosition(f / 30.0);
                view.UpdateLayout();
            }

            Assert.Equal(before, view.FullRenders);
        });
    }

    [Fact]
    public void The_played_part_is_bright_and_the_rest_dim()
    {
        Sta(() =>
        {
            WaveformView view = Strip();
            view.SetPosition(5);   // the middle of the strip
            view.UpdateLayout();
            double played = Brightness(view, 200), rest = Brightness(view, 600);
            Assert.True(played > rest + 25, $"played {played:0} against not yet played {rest:0}");
        });
    }

    [Theory]
    [InlineData("bass", 218)]
    [InlineData("drums", 178)]
    [InlineData("lead", 207)]
    [InlineData("é-pad", 260)]
    public void A_block_has_the_hue_the_web_app_gives_it(string block, int hue)
    {
        // the values of web/lib/wave-shape.mjs blockHue for the same names
        Assert.Equal(hue, WaveColors.Hue(block));
    }

    [Fact]
    public void A_hsl_colour_is_the_colour_css_makes_of_it()
    {
        Assert.Equal(Color.FromRgb(255, 0, 0), WaveColors.FromHsl(0, 1, 0.5));
        Assert.Equal(Color.FromRgb(0, 128, 0), WaveColors.FromHsl(120, 1, 0.25));
        Assert.Equal(Color.FromRgb(128, 128, 128), WaveColors.FromHsl(200, 0, 0.5));
    }

    [Fact]
    public void A_playlist_clip_shows_its_take_counted_from_the_first_clip_of_its_block()
    {
        PlaylistLine line = new() { Id = "l1" };
        PlaylistClip first = new("bass", 0, 5, 4, false, string.Empty, false), second = new("bass", 1, 13, 2, false, string.Empty, false);
        line.Clips.Add(first);
        line.Clips.Add(second);
        // the take of a placed block starts at its first part (bar 5): bar 13 is 8 bars in, at 2 seconds a bar
        Assert.Equal((16.0, 20.0), PlaylistView.ClipWaveSeconds(line, second, 13, 2, 2));
        Assert.Equal((0.0, 8.0), PlaylistView.ClipWaveSeconds(line, first, 5, 4, 2));
        PlaylistClip whole = new("pad", 0, 1, 16, false, string.Empty, true);
        Assert.Equal((0.0, 32.0), PlaylistView.ClipWaveSeconds(line, whole, 1, 16, 2));
    }
}
