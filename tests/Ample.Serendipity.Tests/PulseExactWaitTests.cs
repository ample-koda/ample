using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace Ample.Serendipity.Tests;

/// <summary>The waiting window of <c>pulse.mode exact</c>: what its bar says, its three choices, and how it draws.</summary>
public sealed class PulseExactWaitTests
{
    private static readonly string[] Names = ["Wait", "Play it live (jam)", "Cancel"];
    private static readonly bool[] Themes = [true, false];

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Without_a_count_the_bar_fills_like_last_time_stops_short_and_then_has_no_end()
    {
        ExactWaitProgress usual = new(null);
        Assert.Equal(0.475, usual.Update(S(15), null).Fraction!.Value, 3);
        Assert.True(usual.Update(S(29.9), 3).Fraction < 1);   // a handful of bars is not worth counting
        (double? fraction, string text) = usual.Update(S(42), null);
        Assert.Null(fraction);
        Assert.Equal("This is taking a bit longer. Waiting 42 seconds.", text);
        Assert.Equal(0.095, new ExactWaitProgress(S(100)).Update(S(10), null).Fraction!.Value, 3);
    }

    [Fact]
    public void With_a_count_the_bar_follows_it_and_the_time_left_comes_after_a_few_seconds()
    {
        ExactWaitProgress counted = new(null);
        Assert.Equal((0d, "Waiting 3 seconds."), counted.Update(S(3), 6000));
        Assert.DoesNotContain("left", counted.Update(S(7), 5800).Text, StringComparison.Ordinal);
        (double? fraction, string text) = counted.Update(S(13), 5500);   // 500 in 10 s: 110 s to go
        Assert.Equal(0.95 * 500 / 6000, fraction!.Value, 5);
        Assert.Equal("About 2 minutes left.", text);
        (fraction, text) = counted.Update(S(130), 0);
        Assert.Null(fraction);
        Assert.StartsWith("Almost there", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_last_wait_is_kept_and_anything_else_means_none()
    {
        string root = Directory.CreateTempSubdirectory("ample-exact-wait-").FullName;
        try
        {
            ExactWaitTimes.Folder = root;
            string file = ExactWaitTimes.FileFor(@"..\..\a song.amplet", jump: true);
            Assert.Equal(root, Path.GetDirectoryName(file));
            Assert.Null(ExactWaitTimes.Read(file));
            ExactWaitTimes.Write(file, S(31.7));
            Assert.Equal(S(31.7), ExactWaitTimes.Read(file));
            File.WriteAllText(file, "-4");
            Assert.Null(ExactWaitTimes.Read(file));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_window_has_three_choices_and_only_cancel_answers_escape()
    {
        OnSta(() =>
        {
            ExactWaitWindow window = new(jump: true, null, () => (false, S(4), null, null));
            Button[] buttons = [.. ((StackPanel)window.Content).Children.OfType<Button>()];
            Assert.Equal(Names, buttons.Select(AutomationProperties.GetName));
            Assert.Equal([false, false, true], buttons.Select(b => b.IsCancel));
            Assert.True(buttons[0].IsDefault);
            buttons[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(ExactWaitAnswer.None, window.Result);
            buttons[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(ExactWaitAnswer.Live, window.Result);
        });
    }

    [Fact]
    public void The_window_draws_in_both_themes_at_150_percent()
    {
        OnSta(() =>
        {
            foreach (bool dark in Themes)
            {
                foreach ((string name, TimeSpan waited, string? failure) in new[] { ("waiting", S(12), (string?)null), ("longer", S(42), null), ("failed", S(8), "Agjpqy ÉÅ") })
                {
                    ExactWaitWindow window = new(jump: true, null, () => (false, waited, null, failure));
                    StackPanel content = (StackPanel)window.Content;
                    window.Content = null;
                    content.Children.OfType<TextBlock>().First().Text += "  Agjpqy ÉÅ";
                    window.Content = content;
                    window.Tick();
                    window.Content = null;
                    Border frame = new() { Child = content, Width = 486 };
                    frame.Resources["Text"] = new SolidColorBrush(dark ? Color.FromRgb(0xF1, 0xF1, 0xF1) : Color.FromRgb(0x1E, 0x1E, 0x1E));
                    frame.Background = new SolidColorBrush(dark ? Color.FromRgb(0x2D, 0x2D, 0x30) : Colors.White);
                    System.Windows.Documents.TextElement.SetForeground(frame, (Brush)frame.Resources["Text"]);
                    System.Windows.Documents.TextElement.SetFontSize(frame, 13);
                    Draw(frame, $"exact-wait-{name}-{(dark ? "dark" : "light")}");
                }
            }
        });
    }

    // 144 dpi is 150% scaling; written only when AMPLE_SHOT_EXACT_WAIT names a folder
    private static void Draw(FrameworkElement root, string name)
    {
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        Assert.True(root.ActualHeight > 0);
        if (Environment.GetEnvironmentVariable("AMPLE_SHOT_EXACT_WAIT") is not { Length: > 0 } folder) return;
        RenderTargetBitmap picture = new((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        picture.Render(root);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(picture));
        using FileStream file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    private static void OnSta(Action act)
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                failed = e;
            }
        });
        Assert.Null(failed);
    }
}
