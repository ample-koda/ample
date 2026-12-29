using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>Koda's glow is a cached mask, made once per look, and looks like the live blur it replaces.</summary>
public sealed class KodaGlowTests(ITestOutputHelper output)
{
    private static readonly double[] Moments = [0.0, 1.3, 2.5];

    private static (KodaView Koda, Border Frame) Framed(KodaEmotion emotion, bool liveGlow)
    {
        KodaView koda = new() { Emotion = emotion, LiveGlow = liveGlow };
        Border frame = new() { Padding = new Thickness(24), Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)), Child = koda };
        Size size = new(koda.Width + 48, Math.Ceiling(koda.Height) + 48);
        frame.Measure(size);
        frame.Arrange(new Rect(size));
        return (koda, frame);
    }

    private static byte[] Pixels(Border frame, string? save)
    {
        RenderTargetBitmap picture = new((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(frame);
        if (save is not null)
        {
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(picture));
            using FileStream file = File.Create(save);
            png.Save(file);
        }

        byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return pixels;
    }

    [Fact]
    public void The_glow_mask_is_made_once_for_a_look_and_again_for_another_look()
    {
        WpfThread.Run(() =>
        {
            (KodaView koda, Border frame) = Framed(KodaEmotion.Rest, liveGlow: false);
            for (int i = 0; i < 10; i++)
            {
                koda.Advance(i / 30.0);
                frame.UpdateLayout();   // the frame is drawn (OnRender) before the picture is taken, as a layout pass does in the app
                _ = Pixels(frame, null);
            }

            Assert.Equal(1, koda.GlowMasksMade);
            koda.Emotion = KodaEmotion.Thinking;   // another shape: another mask
            frame.UpdateLayout();
            _ = Pixels(frame, null);
            Assert.Equal(2, koda.GlowMasksMade);
        });
    }

    [Theory]
    [InlineData(KodaEmotion.Rest)]
    [InlineData(KodaEmotion.Thinking)]
    public void The_shadow_on_the_ground_does_not_glow(KodaEmotion emotion) => WpfThread.Run(() =>
    {
        (KodaView koda, Border frame) = Framed(emotion, liveGlow: false);
        koda.Freeze(0);
        byte[] pixels = Pixels(frame, null);
        double scale = koda.ActualWidth / 260;
        foreach (double x in new[] { 105.0, 130, 150 })
        {
            int at = (((int)(24 + (232 * scale)) * (int)frame.ActualWidth) + (int)(24 + (x * scale))) * 4;   // just under the shadow
            Assert.True(pixels[at + 1] - pixels[at + 2] <= 4, $"{emotion} at {x}: green {pixels[at + 1]}, red {pixels[at + 2]}");
        }
    });

    [Fact]
    public void The_cached_glow_looks_like_the_live_blur()
    {
        string? folder = Environment.GetEnvironmentVariable("KODA_SHOTS");   // set it to keep the pictures (before = live blur, after = cached)
        if (folder is not null) Directory.CreateDirectory(folder);
        WpfThread.Run(() =>
        {
            foreach (KodaEmotion emotion in Enum.GetValues<KodaEmotion>())
            {
                foreach (double at in Moments)
                {
                    (KodaView before, Border beforeFrame) = Framed(emotion, liveGlow: true);
                    (KodaView after, Border afterFrame) = Framed(emotion, liveGlow: false);
                    before.Freeze(at);
                    after.Freeze(at);
                    string name = $"{emotion}-{at:0.0}".Replace(',', '.');
                    byte[] a = Pixels(beforeFrame, folder is null ? null : Path.Combine(folder, name + "-before.png"));
                    byte[] b = Pixels(afterFrame, folder is null ? null : Path.Combine(folder, name + "-after.png"));
                    long sum = 0;
                    int worst = 0;
                    for (int i = 0; i < a.Length; i++)
                    {
                        int d = Math.Abs(a[i] - b[i]);
                        sum += d;
                        worst = Math.Max(worst, d);
                    }

                    double mean = (double)sum / a.Length;
                    output.WriteLine($"KODA-GLOW {name}: mean difference {mean:F2} of 255, largest {worst}");
                    Assert.True(mean < 3, $"{name}: the cached glow differs from the live blur by {mean:F2} of 255 on average");
                }
            }
        });
    }
}
