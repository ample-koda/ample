using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pictures of the three transport bar parts in a small demo host at 100, 125 and 150 % (the parts look the same in both themes) (written only when AMPLE_SHOTS_DIR is set): the
/// text of every part is checked by eye for clipped descenders and accents with "Agjpqy ÉÅ".
/// </summary>
public sealed class BarPartsShotTests
{
    private const string Probe = "Agjpqy ÉÅ";
    private static readonly double[] Scales = [1.0, 1.25, 1.5];

    [Fact]
    public void The_bar_parts_are_drawn_whole_at_every_scale()
    {
        string? dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        WpfThread.Run(() =>
        {
            foreach (double scale in Scales)
            {
                {
                    Border host = Demo();
                    host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    host.Arrange(new Rect(host.DesiredSize));
                    host.UpdateLayout();
                    RenderTargetBitmap bmp = new(
                        (int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bmp.Render(host);
                    PngBitmapEncoder png = new();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using FileStream file = File.Create(Path.Combine(dir, $"bar-parts-{scale * 100:0}.png"));
                    png.Save(file);
                }
            }
        });
    }

    /// <summary>The demo host: a bar like the transport bar with the parts as they are meant to sit, and a second row with the probe text in every field.</summary>
    private static Border Demo()
    {
        StackPanel rows = new() { Margin = new Thickness(0) };
        rows.Children.Add(Row(Lcd(9.0, inBars: false), Meter(0.23, 0), Panel("Night Drive", "Play the song (F5)")));
        rows.Children.Add(Row(Lcd(9.0, inBars: true), Meter(0.78, 0), Panel("First Light", "Load of the audio output and dropouts since play started")));
        TransportLcd probe = Lcd(0, inBars: false);
        probe.ShowRawForTests(Probe);
        rows.Children.Add(Row(probe, Meter(0.95, 3), Panel(Probe + " song name", Probe + " hint line")));
        string longHint = Probe + " a hint much longer than the room it has, cut with an ellipsis: Agjpqy ÉÅ Agjpqy ÉÅ Agjpqy ÉÅ Agjpqy ÉÅ";
        rows.Children.Add(Row(Lcd(3725.5, inBars: false), Meter(0, 0), Panel(Probe + " a song name that is far too long for the panel", longHint)));
        Border bar = new() { Child = rows, Padding = new Thickness(10, 6, 10, 6) };
        bar.Background = Down(0x3B2D54, 0x1D1429);   // the bar of the mock: the parts sit on it
        return bar;
    }

    private static DockPanel Row(TransportLcd lcd, AudioLoadMeter meter, HintPanel panel)
    {
        DockPanel row = new() { Width = 640, Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
        // the raised zone around the meter is the bar's (drawn here as the mock has it)
        Border zone = new() { Child = meter, Width = 70, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(8, 0, 8, 0), BorderThickness = new Thickness(1) };
        zone.Background = Down(0x3A2B52, 0x251A37);
        zone.BorderBrush = new SolidColorBrush(Color.FromRgb(0x0C, 0x08, 0x14));
        zone.CornerRadius = new CornerRadius(5);
        DockPanel.SetDock(lcd, Dock.Left);
        DockPanel.SetDock(zone, Dock.Left);
        row.Children.Add(lcd);
        row.Children.Add(zone);
        row.Children.Add(panel);
        return row;
    }

    private static LinearGradientBrush Down(uint top, uint bottom) =>
        new(Color.FromRgb((byte)(top >> 16), (byte)(top >> 8), (byte)top), Color.FromRgb((byte)(bottom >> 16), (byte)(bottom >> 8), (byte)bottom), 90);

    private static TransportLcd Lcd(double at, bool inBars)
    {
        TransportLcd lcd = new() { Format = inBars ? PositionFormats.Bars : PositionFormats.Time, VerticalAlignment = VerticalAlignment.Center };
        lcd.SetSong(120, 4, 4);
        lcd.ShowPosition(at);
        return lcd;
    }

    private static AudioLoadMeter Meter(double load, int drops)
    {
        AudioLoadMeter meter = new();
        meter.Attach(new AudioLoad());
        meter.Show(load, drops);
        return meter;
    }

    private static HintPanel Panel(string song, string hint)
    {
        HintPanel panel = new() { SongName = song, VerticalAlignment = VerticalAlignment.Center };
        panel.ShowFor(new Button { ToolTip = hint });
        return panel;
    }
}
