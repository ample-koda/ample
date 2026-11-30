using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Stairway.Tests;

/// <summary>S2: both poses draw, and they differ.</summary>
public sealed class LlamaPoseTests
{
    [Fact]
    public void Sitting_and_standing_are_two_pictures()
    {
        byte[][] pixels = [];
        Exception? failed = null;
        Thread thread = new(() =>
        {
            try
            {
                pixels = [Draw(false), Draw(true)];
            }
            catch (Exception exception)
            {
                failed = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
        Assert.NotEqual(pixels[0], pixels[1]);
    }

    private static byte[] Draw(bool standing)
    {
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 400, 632));
            LlamaArt.Draw(dc, new Rect(0, 0, 400, 632), new LlamaState(64, 0.3, 0.8, 0.9), "trans", 0.3, standing);
        }

        RenderTargetBitmap bitmap = new(400, 632, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        if (Environment.GetEnvironmentVariable("AMPLE_SHOTS") is { Length: > 0 } folder)
        {
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream file = File.Create(Path.Combine(folder, standing ? "llama-stand.png" : "llama-sit.png"));
            png.Save(file);
        }

        byte[] data = new byte[400 * 632 * 4];
        bitmap.CopyPixels(data, 400 * 4, 0);
        return data;
    }
}
