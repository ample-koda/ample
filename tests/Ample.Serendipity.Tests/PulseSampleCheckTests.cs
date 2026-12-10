using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace Ample.Serendipity.Tests;

/// <summary>The sample check of a project: which songs need it, the choice kept on this computer, the blocking window and the status bar icon.</summary>
public sealed class PulseSampleCheckTests : IDisposable
{
    private static readonly string[] Names = ["Wait", "Size and date only (low risk)", "Close project"];
    private static readonly bool[] Themes = [true, false];
    private readonly string root = Directory.CreateTempSubdirectory("ample-sample-check-").FullName;

    public PulseSampleCheckTests() => SampleCheckStore.Folder = Path.Combine(root, "local");

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static string Song(string mode) => "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n"
        + (mode.Length == 0 ? string.Empty : "settings { pulse.mode " + mode + " }\n")
        + "midi-clip c at 1 for 2 {\n  chords C F\n}\nsampler inst at 1 for 2 {\n  file samples/one.wav\n  from c.notes -> notes\n}\n"
        + "mixer mix {\n  from inst.audio -> audio1\n}\nmaster master {\n  from mix.audio -> audio\n}\n";

    [Theory]
    [InlineData("jam", false)]
    [InlineData("exact", true)]
    [InlineData("quick", true)]
    public async Task Only_an_opened_segment_engine_song_is_checked_and_the_hashes_stay_outside_the_project(string mode, bool needed)
    {
        string project = Path.Combine(root, "project");
        Directory.CreateDirectory(Path.Combine(project, "samples"));
        File.WriteAllBytes(Path.Combine(project, "samples", "one.wav"), new byte[2000]);
        File.WriteAllBytes(Path.Combine(project, "samples", "two.wav"), new byte[3000]);
        string first = Path.Combine(project, "first.amplet"), second = Path.Combine(project, "second.amplet");
        File.WriteAllText(first, Song(mode));
        File.WriteAllText(second, Song("exact").Replace("one.wav", "two.wav", StringComparison.Ordinal));
        using (StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot()))
        {
            using SampleCheckRun run = new(session, SampleChoice.Wait);
            await run.Completion;
            Assert.Equal(0, session.Fingerprints.Hashed);   // opening the project reads no song

            Assert.True(run.Open(first, Song(mode)));
            await run.Completion;
            Assert.Equal(needed, run.Needed);
            Assert.Equal(needed ? 1 : 0, run.Total);
            Assert.Equal(needed ? 1 : 0, run.Done);
            Assert.Equal(needed ? 1 : 0, session.Fingerprints.Hashed);   // the other song's file is not touched
            Assert.False(run.Open(first, Song(mode)));

            Assert.True(run.Open(second, File.ReadAllText(second)));
            await run.Completion;
            int both = needed ? 2 : 1;
            Assert.Equal(both, run.Total);
            Assert.Equal(both, session.Fingerprints.Hashed);

            run.Choose(SampleChoice.SizeAndDate);
            await run.Completion;
            Assert.Equal(both, session.Fingerprints.Hashed);
            Assert.False(run.CheckedNow);
            run.CheckNow();
            await run.Completion;
            Assert.True(run.CheckedNow);
            Assert.Equal(2 * both, session.Fingerprints.Hashed);
        }

        Assert.True(File.Exists(SampleCheckStore.HashesFile(project)));
        Assert.Empty(Directory.EnumerateFiles(project, "*.hashes.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void The_choice_is_kept_per_project_and_anything_else_means_wait()
    {
        string one = Path.Combine(root, "one"), two = Path.Combine(root, "two");
        Assert.Equal(SampleChoice.Wait, SampleCheckStore.Choice(one));
        SampleCheckStore.Remember(one, SampleChoice.SizeAndDate);
        SampleCheckStore.Remember(two, SampleChoice.SizeAndDate);
        Assert.Equal(SampleChoice.SizeAndDate, SampleCheckStore.Choice(one));
        Assert.Equal(SampleChoice.SizeAndDate, SampleCheckStore.Choice(two));
        foreach (string file in Directory.GetFiles(SampleCheckStore.Folder, "*.choice")) File.WriteAllText(file, "skip");   // an earlier build's
        Assert.Equal(SampleChoice.Wait, SampleCheckStore.Choice(one));
        foreach (string file in Directory.GetFiles(SampleCheckStore.Folder, "*.choice")) File.WriteAllText(file, new string('x', 100));
        Assert.Equal(SampleChoice.Wait, SampleCheckStore.Choice(one));
    }

    [Fact]
    public void The_window_has_three_choices_no_escape_and_answers_while_the_check_runs()
    {
        OnSta(() =>
        {
            foreach ((int index, SampleAnswer answer) in new[] { (1, SampleAnswer.SizeAndDate), (2, SampleAnswer.CloseProject) })
            {
                SampleCheckWindow window = new(() => (120, 400, false));
                Button[] buttons = [.. ((StackPanel)window.Content).Children.OfType<Button>()];
                Assert.Equal(Names, buttons.Select(AutomationProperties.GetName));
                Assert.DoesNotContain(buttons, b => b.IsCancel);
                buttons[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(SampleAnswer.None, window.Result);
                buttons[index].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(answer, window.Result);
            }
        });
    }

    [Fact]
    public void The_window_and_the_icon_card_draw_in_both_themes_at_150_percent()
    {
        OnSta(() =>
        {
            foreach (bool dark in Themes)
            {
                string theme = dark ? "dark" : "light";
                SampleCheckWindow window = new(() => (120, 400, false));
                StackPanel content = (StackPanel)window.Content;
                window.Content = null;
                content.Children.OfType<TextBlock>().First().Text += "  Agjpqy ÉÅ";
                Theme(content, dark);
                window.Content = content;
                window.Tick();
                window.Content = null;
                Border frame = new() { Child = content, Width = 486 };
                Theme(frame, dark);
                System.Windows.Documents.TextElement.SetForeground(frame, (Brush)frame.Resources["Text"]);
                System.Windows.Documents.TextElement.SetFontSize(frame, 13);
                frame.Background = (Brush)frame.Resources["Chrome"];
                Draw(frame, "dialog-" + theme);

                Border card = SampleCheckIcon.Card(() => { });
                ((TextBlock)((StackPanel)card.Child).Children[0]).Text = SampleCheckIcon.About + " Agjpqy ÉÅ";
                Theme(card, dark);
                Draw(card, "icon-card-" + theme);

                // the dialog refuses to close until it has an answer: answer it, or it stays open for every later WPF check
                content.Children.OfType<Button>().ElementAt(1).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.NotEqual(SampleAnswer.None, window.Result);
            }

            Button icon = SampleCheckIcon.Button(() => { });
            SampleCheckIcon.Show(icon, (3, 9));
            Assert.Contains("3 of 9", AutomationProperties.GetHelpText(icon), StringComparison.Ordinal);
            icon.Visibility = Visibility.Visible;
            icon.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // what a tap does
            Popup popup = (Popup)icon.Tag;
            Assert.True(popup.IsOpen);
            popup.IsOpen = false;
            Draw(new Border { Height = 22, Padding = new Thickness(10, 0, 10, 0), Background = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC)), Child = icon }, "status-icon");
        });
    }

    private static void Theme(FrameworkElement root, bool dark)
    {
        root.Resources["Text"] = new SolidColorBrush(dark ? Color.FromRgb(0xF1, 0xF1, 0xF1) : Color.FromRgb(0x1E, 0x1E, 0x1E));
        root.Resources["Chrome"] = new SolidColorBrush(dark ? Color.FromRgb(0x2D, 0x2D, 0x30) : Colors.White);
        root.Resources["TipBack"] = root.Resources["Chrome"];
        root.Resources["TipLine"] = new SolidColorBrush(Colors.Gray);
    }

    // 144 dpi is 150% scaling; written only when AMPLE_SHOT_SAMPLES names a folder
    private static void Draw(FrameworkElement root, string name)
    {
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        Assert.True(root.ActualHeight > 0);
        if (Environment.GetEnvironmentVariable("AMPLE_SHOT_SAMPLES") is not { Length: > 0 } folder) return;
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
