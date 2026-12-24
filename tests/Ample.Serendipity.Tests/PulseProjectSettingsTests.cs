using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Storage.Projects;
using Path = System.IO.Path;

namespace Ample.Serendipity.Tests;

/// <summary>The project's defaults of live play in the project settings: what the form writes, that a save keeps it, and how the window draws.</summary>
public sealed class PulseProjectSettingsTests
{
    private static readonly string[] Modes = ["jam", "exact", "dynamic", "quick"];
    private static readonly bool[] Themes = [true, false];
    private static readonly string[] IconNames = ["Jam mode", "Jam mode", "Jam mode", "Dynamic mode", "Quick mode", "Dynamic mode", "Quick mode", "Exact mode", "Dynamic mode", "Quick mode", "Exact mode", "Dynamic mode", "Quick mode", "Exact mode", "Dynamic mode", "Quick mode"];

    [Fact]
    public async Task What_is_chosen_is_saved_with_the_project_and_a_wrong_number_is_told()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-pulse-settings-" + Guid.NewGuid().ToString("N"));
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        ProjectSettings old = await session.ReadProjectSettingsAsync();
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(old) with { Pulse = new Dictionary<string, string> { ["mode"] = "exact", ["reverb"] = "delayed", ["tail"] = "8" } };
        (ProjectSettings? next, string? error) = ProjectSettingsRules.Apply(old, form);
        Assert.Null(error);
        await session.SaveProjectSettingsAsync(next!, old);
        ProjectSettings read = await session.ReadProjectSettingsAsync();
        Assert.Equal("exact", read.Pulse["mode"]);
        Assert.Equal("delayed", read.Pulse["reverb"]);
        Assert.Equal("8", read.Pulse["tail"]);
        Assert.NotNull(ProjectSettingsRules.Apply(read, form with { Pulse = new Dictionary<string, string> { ["tail"] = "99" } }).Error);
    }

    [Fact]
    public void Long_reverbs_in_jam_follow_pulse_reverb_and_its_default_when_the_settings_cannot_be_read()
    {
        Assert.True(Ample.Language.PulseOptions.Default.ReverbDirect);   // pulse.reverb direct is the documented default
        Assert.True(FuseChainHost.LongConvolutionFor(null));   // missing or unreadable settings: the default, never the last song's value
        Assert.True(FuseChainHost.LongConvolutionFor(Ample.Language.PulseOptions.Default));
        Assert.False(FuseChainHost.LongConvolutionFor(Ample.Language.PulseOptions.Default with { ReverbDirect = false }));   // pulse.reverb delayed
    }

    [Fact]
    public async Task The_window_draws_its_pulse_rows()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-pulse-window-" + Guid.NewGuid().ToString("N"));
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                ProjectSettingsWindow window = new(session);
                FrameworkElement root = (FrameworkElement)window.SettingsScroll.Content;
                Theme(root, dark: false);
                window.AdvancedPart.IsExpanded = true;   // the Pulse rows are in the folded part
                window.Show(ProjectSettings.Default with { Pulse = new Dictionary<string, string> { ["mode"] = "jam", ["reverb"] = "direct" } });
                root.Measure(new Size(700, double.PositiveInfinity));
                root.Arrange(new Rect(root.DesiredSize));
                root.UpdateLayout();
                Assert.True(root.ActualHeight > 300);
                // one icon for the mode that holds, then one per mode a setting is used in
                Assert.Equal(
                    IconNames,
                    Buttons(root).Select(AutomationProperties.GetName));
                if (Environment.GetEnvironmentVariable("AMPLE_SHOT") is { Length: > 0 } shot)
                {
                    DrawingVisual back = new();
                    using (DrawingContext d = back.RenderOpen()) d.DrawRectangle(Brushes.White, null, new Rect(root.DesiredSize));
                    RenderTargetBitmap picture = new((int)root.ActualWidth + 32, (int)root.ActualHeight + 32, 96, 96, PixelFormats.Pbgra32);
                    picture.Render(back);
                    picture.Render(root);
                    PngBitmapEncoder png = new();
                    png.Frames.Add(BitmapFrame.Create(picture));
                    using FileStream file = File.Create(shot);
                    png.Save(file);
                }
            }
            catch (Exception e)
            {
                failed = e;
            }
        });
        Assert.Null(failed);
    }

    [Fact]
    public void Each_mode_has_its_own_icon_with_its_words_on_hover_and_on_a_tap()
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                StackPanel both = new();
                foreach (bool dark in Themes)
                {
                    StackPanel line = new() { Orientation = Orientation.Horizontal };
                    Theme(line, dark);
                    HashSet<string> drawings = [];
                    foreach (string mode in Modes)
                    {
                        Button button = PulseIcons.InfoButton(mode, "Text", 14);
                        Assert.Equal(PulseIcons.Name(mode), AutomationProperties.GetName(button));
                        Assert.Equal(PulseIcons.About(mode), AutomationProperties.GetHelpText(button));
                        Assert.IsType<ToolTip>(button.ToolTip);
                        Popup popup = (Popup)button.Tag;
                        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // what a tap does
                        Assert.True(popup.IsOpen);
                        popup.IsOpen = false;
                        System.Windows.Shapes.Path path = (System.Windows.Shapes.Path)((Canvas)((Viewbox)button.Content).Child).Children[0];
                        Assert.True(drawings.Add(path.Data.ToString(CultureInfo.InvariantCulture)));
                        line.Children.Add(PulseIcons.Icon(mode, "Text", 14));
                        line.Children.Add(PulseIcons.Icon(mode, "Text", 64));
                        Border card = PulseIcons.Card(mode);
                        card.Margin = new Thickness(8);
                        card.Width = 190;
                        line.Children.Add(card);
                    }

                    line.SetResourceReference(Panel.BackgroundProperty, "Chrome");
                    both.Children.Add(line);
                }

                // as in the status bar: 22 high, white on its colour
                StackPanel bar = new() { Orientation = Orientation.Horizontal };
                bar.Resources["StatusText"] = Brushes.White;
                foreach (string mode in Modes) bar.Children.Add(PulseIcons.InfoButton(mode, "StatusText", 14));
                both.Children.Add(new Border { Height = 22, Background = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC)), Child = bar });
                both.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                both.Arrange(new Rect(both.DesiredSize));
                both.UpdateLayout();
                if (Environment.GetEnvironmentVariable("AMPLE_SHOT_ICONS") is { Length: > 0 } shot) Save(both, shot, 144);
            }
            catch (Exception e)
            {
                failed = e;
            }
        });
        Assert.Null(failed);
    }

    // the colours App.xaml and the themes give, for a test that has no application
    private static void Theme(FrameworkElement root, bool dark)
    {
        root.Resources["Text"] = new SolidColorBrush(dark ? Color.FromRgb(0xF1, 0xF1, 0xF1) : Color.FromRgb(0x1E, 0x1E, 0x1E));
        root.Resources["Chrome"] = new SolidColorBrush(dark ? Color.FromRgb(0x2D, 0x2D, 0x30) : Colors.White);
        root.Resources["TipBack"] = root.Resources["Chrome"];
        root.Resources["TipLine"] = new SolidColorBrush(Colors.Gray);
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject below) continue;
            if (below is Button { Tag: Popup } button) yield return button;
            foreach (Button deeper in Buttons(below)) yield return deeper;
        }
    }

    private static void Save(FrameworkElement root, string path, double dpi)
    {
        RenderTargetBitmap picture = new((int)(root.ActualWidth * dpi / 96), (int)(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        picture.Render(root);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(picture));
        using FileStream file = File.Create(path);
        png.Save(file);
    }
}
