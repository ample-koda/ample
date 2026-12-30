using Ample.Audio.Engine;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Ample.Serendipity.Tests.DialogParts;

namespace Ample.Serendipity.Tests;

/// <summary>The window Paste special, used through the patterns of UI Automation.</summary>
[Collection("Paste special (remembered choices)")]
public sealed class PasteSpecialWindowTests
{
    public PasteSpecialWindowTests() => PasteSpecialModel.Forget();

    [Fact]
    public void The_window_gives_the_paste_it_shows_and_nothing_when_it_is_cancelled() => WpfThread.Run(() =>
    {
        PasteSpecialModel model = new(global::Ample.Testing.PasteSpecialSongs.Work(), "pad");
        PasteSpecialWindow window = new(model, "b Agjpqy ÉÅ.amplet", 5.5);
        window.Show();
        try
        {
            Assert.True(Named<Button>(window, "Paste").IsDefault);
            Assert.True(Named<Button>(window, "Cancel").IsCancel);
            string[] Shown() => [.. All<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text)];
            Assert.DoesNotContain("Changes, and what stays behind", Shown());   // nothing changes: no empty heading
            Assert.Contains("mix: new input 2, -6 dB, pan centre", Shown());
            double high = window.ActualHeight;
            Assert.True(high < 620, $"{high} high");   // as high as its content
            Named<CheckBox>(window, "Effects").IsChecked = false;
            window.UpdateLayout();
            Assert.Contains("2 blocks", Shown());
            Assert.Contains("Changes, and what stays behind", Shown());   // lead plays without its reverb
            Named<ComboBox>(window, "Where").SelectedItem = "At bar";
            TextBox bar = Named<TextBox>(window, "Bar");
            Assert.Equal(Visibility.Visible, bar.Visibility);
            bar.Text = "x";
            Assert.False(Named<Button>(window, "Paste").IsEnabled);
            bar.Text = "9";
            Assert.True(Named<Button>(window, "Paste").IsEnabled);
            Assert.Equal(9, model.At);
            Named<RadioButton>(window, "Only the settings, onto pad").IsChecked = true;
            window.UpdateLayout();
            Assert.Contains("default; was 5 ms", Shown());
            Assert.DoesNotContain("What is added", Shown());
            Assert.True(window.ActualWidth < 500, $"{window.ActualWidth} wide");
        }
        finally
        {
            window.Close();
        }
    });

    [ShotFact]
    public void The_window_is_drawn_in_each_theme_and_scale() => WpfThread.Run(() =>
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon })
        {
            using InTheme colours = new(theme);
            Draw(dir, "paste-special", theme, _ => { });
            Draw(dir, "paste-special-changes", theme, w => Named<CheckBox>(w, "Effects").IsChecked = false);
            Draw(dir, "paste-special-settings", theme, w => Named<RadioButton>(w, "Only the settings, onto pad").IsChecked = true);
        }
    });

    private static void Draw(string dir, string name, string theme, Action<Window> choose)
    {
        PasteSpecialModel.Forget();
        PasteSpecialWindow window = new(new PasteSpecialModel(global::Ample.Testing.PasteSpecialSongs.Work(), "pad"), "b Agjpqy ÉÅ.amplet", 5.5);
        window.Show();
        try
        {
            choose(window);
            window.UpdateLayout();
            FrameworkElement content = (FrameworkElement)window.Content;
            Rect all = new(0, 0, content.ActualWidth + 32, content.ActualHeight + 32);
            foreach (double scale in new[] { 1.0, 1.5 })
            {
                DrawingVisual drawing = new();
                using (DrawingContext context = drawing.RenderOpen())
                {
                    context.DrawRectangle(window.Background, null, all);
                    context.DrawRectangle(new VisualBrush(content), null, new Rect(16, 16, content.ActualWidth, content.ActualHeight));
                }

                RenderTargetBitmap picture = new((int)Math.Ceiling(all.Width * scale), (int)Math.Ceiling(all.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                picture.Render(drawing);
                PngBitmapEncoder png = new();
                png.Frames.Add(BitmapFrame.Create(picture));
                using FileStream file = File.Create(Path.Combine(dir, $"{name}-{theme}-{scale * 100:0}.png"));
                png.Save(file);
            }
        }
        finally
        {
            window.Close();
        }
    }
}
