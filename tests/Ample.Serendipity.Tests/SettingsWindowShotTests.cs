using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>Pictures of the settings window (written only when AMPLE_SHOTS_DIR is set); the window stays off the screen.
/// AMPLE_SHOTS_THEME names the theme: a process that held one theme cannot take every other one, so each theme is a run of its own.</summary>
public sealed class SettingsWindowShotTests
{
    [ShotFact]
    public void The_settings_are_drawn_in_a_theme() => WpfThread.Run(() =>
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;
        Directory.CreateDirectory(dir);
        string theme = Environment.GetEnvironmentVariable("AMPLE_SHOTS_THEME") ?? StudioTheme.Metal;
        using (new InTheme(theme))   // puts every colour back: Apply alone does not go back from another theme
        {
            Draw(Path.Combine(dir, $"settings-{theme}-audio.png"), 760, w => w.Category = SettingsCatalog.Audio);
            Draw(Path.Combine(dir, $"settings-{theme}-search.png"), 760, w => w.SearchText = "sound card");
            Draw(Path.Combine(dir, $"settings-{theme}-narrow.png"), 520, w => w.Category = SettingsCatalog.General);
            Draw(Path.Combine(dir, $"settings-{theme}-counts.png"), 760, w =>
            {
                w.Kept = () => false;
                w.Facts = () => new([], 4, 256, StudioTheme.Neon, Workflow.Nectar);
                w.Category = SettingsCatalog.Audio;
            });
            Draw(Path.Combine(dir, $"settings-{theme}-counts-advanced.png"), 760, w =>
            {
                w.Facts = () => new([], 3, 256, StudioTheme.Neon, Workflow.Nectar);
                w.Category = SettingsCatalog.Advanced;
            });
            Draw(Path.Combine(dir, $"settings-{theme}-keys.png"), 760, w => w.Category = SettingsCatalog.Shortcuts);
        }
    });

    private static void Draw(string path, double width, Action<SettingsWindow> set)
    {
        StudioSettings settings = new();
        WorkflowRules.Set(settings, "block.open", "editor", Workflow.Ample);   // an own value, with the button beside it
        settings.Playback.OutputDeviceId = "gone";
        SettingsWindow window = new(settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = -9000, Width = width, ShowActivated = false };
        window.Show();
        try
        {
            set(window);
            window.UpdateLayout();
            FrameworkElement content = (FrameworkElement)window.Content;
            Rect all = new(0, 0, content.ActualWidth, content.ActualHeight);
            DrawingVisual drawing = new();
            using (DrawingContext context = drawing.RenderOpen())
            {
                context.DrawRectangle(window.Background, null, all);
                context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, all);
            }

            RenderTargetBitmap picture = new((int)all.Width, (int)all.Height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(drawing);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(picture));
            using FileStream file = File.Create(path);
            png.Save(file);
        }
        finally
        {
            window.Close();
        }
    }
}
