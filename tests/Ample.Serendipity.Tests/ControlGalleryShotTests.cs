using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>A picture of the fader, toggle, rotary switch and wave controls in both looks (written only when AMPLE_SHOTS_DIR is set).</summary>
public sealed class ControlGalleryShotTests
{
    private static readonly bool[] Looks = [false, true];
    private static readonly double[] Levels = [0.25, 0.75];
    private static readonly string[] Notes = ["1/4", "1/4t", "1/8", "1/8t", "1/16"];

    [ShotsFact]
    public void The_controls_are_drawn_in_both_looks()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;
        Directory.CreateDirectory(dir);
        WpfThread.Run(() =>
        {
            StackPanel rows = new() { Margin = new Thickness(12) };
            foreach (bool alt in Looks)
            {
                WrapPanel row = new() { Margin = new Thickness(0, 0, 0, 14) };
                foreach (double v in Levels)
                {
                    row.Children.Add(Gap(new FaderControl { Alt = alt, Position = v }));
                }

                row.Children.Add(Gap(new FaderControl { Alt = alt, Horizontal = true, Position = 0.6 }));
                row.Children.Add(Gap(new ToggleControl { Alt = alt, IsOn = false }));
                row.Children.Add(Gap(new ToggleControl { Alt = alt, IsOn = true }));
                row.Children.Add(Gap(new RotarySwitchControl { Alt = alt, Labels = Notes, Index = 2 }));
                row.Children.Add(Gap(new WaveSelectControl { Alt = alt, Index = alt ? 1 : 2 }));
                rows.Children.Add(row);
            }

            Border host = new() { Child = rows, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x0B, 0x26)) };
            host.Measure(new Size(900, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            RenderTargetBitmap bmp = new((int)Math.Ceiling(host.ActualWidth), (int)Math.Ceiling(host.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using FileStream file = File.Create(Path.Combine(dir, "controls.png"));
            png.Save(file);
        });
    }

    private static FrameworkElement Gap(FrameworkElement e)
    {
        e.Margin = new Thickness(0, 0, 18, 0);
        return e;
    }

    /// <summary>A gallery shot: Skipped with the reason when AMPLE_SHOTS_DIR is not set (it was a silent return).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class ShotsFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")) ? "AMPLE_SHOTS_DIR is not set: no folder to draw the gallery into" : null);
            set => base.Skip = value;
        }
    }
}
