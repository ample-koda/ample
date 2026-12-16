using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>A picture of a plugin card without and with a ui section (groups, scale, kinds, styles, labels), written only when AMPLE_SHOTS_DIR is set.</summary>
public sealed class PluginCardShotTests
{
    private static readonly InstalledPlugin Plugin = new(
        "a.b", "AB", "1.0.0", "MIT", "folder", "program",
        [
            new PluginParam("decay", "Decay", 0, 5, 1) { Unit = "s", Group = "Tone" },
            new PluginParam("bright", "Brightness", 0, 1, 0.6) { Group = "Tone" },
            new PluginParam("shape", "Shape", 0, 3, 2, ["Sine", "Triangle", "Saw", "Square"]) { Step = 1, Group = "Tone" },
            new PluginParam("division", "Division", 0, 4, 2, ["1/4", "1/4t", "1/8", "1/8t", "1/16"]) { Step = 1, Group = "Echo" },
            new PluginParam("feedback", "Feedback", 0, 1, 0.4) { Group = "Echo" },
            new PluginParam("mix", "Mix", 0, 1, 0.5) { Group = "Echo" },
            new PluginParam("sync", "Sync", 0, 1, 1) { Step = 1, Group = "Echo" },
        ],
        new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    private static readonly Dictionary<string, UiSpec> Ui = new()
    {
        ["decay"] = new(Kind: "fader", Label: "Decay time", Group: "Envelope", Scale: 1.25),
        ["bright"] = new(Kind: "fader", Style: "alt", Min: 0.2, Max: 0.9, Group: "Envelope", Color: "cyan"),
        ["shape"] = new(Style: "alt", Scale: 1.0, Color: "amber"),
        ["division"] = new(Style: "alt", Group: "Echo"),
        ["feedback"] = new(Scale: 0.75, Group: "Echo", Color: "violet"),
        ["sync"] = new(Style: "alt", Group: "Echo", Color: "green"),
    };

    [ShotFact]
    public void A_card_is_drawn_without_and_with_a_ui_section()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        WpfThread.Run(() =>
        {
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10) };
            foreach (Dictionary<string, UiSpec>? ui in new Dictionary<string, UiSpec>?[] { null, Ui })
            {
                StackPanel column = new() { Width = 430, Margin = new Thickness(0, 0, 16, 0) };
                column.Children.Add(new TextBlock { Text = ui is null ? "Without ui" : "With ui", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold });
                column.Children.Add(PluginControls.Build(Plugin, PluginControls.QuickSections(Plugin), _ => string.Empty, _ => { }, ui));
                row.Children.Add(column);
            }

            Border host = new() { Child = row, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x30)) };
            host.Measure(new Size(1000, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            RenderTargetBitmap bmp = new((int)Math.Ceiling(host.ActualWidth), (int)Math.Ceiling(host.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using FileStream file = File.Create(Path.Combine(dir, "plugin-card.png"));
            png.Save(file);
        });
    }

    [ShotFact]
    public void The_control_dialog_is_drawn_when_a_picture_folder_is_set()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        WpfThread.Run(() =>
        {
            StudioTheme.Apply(Application.Current.Resources, Environment.GetEnvironmentVariable("AMPLE_SHOT_THEME"));
            PluginControlDialog dialog = new(Plugin.Params[0], Plugin.Id, _ => "fader alt label \"Agjpqy ÉÅ\" group \"Envelope\" scale 1.25 color cyan");
            UIElement content = (UIElement)dialog.Content;
            dialog.Content = null;
            Border host = new() { Child = content };
            host.SetResourceReference(Border.BackgroundProperty, "Chrome");
            host.Measure(new Size(420, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            RenderTargetBitmap bmp = new((int)Math.Ceiling(host.ActualWidth), (int)Math.Ceiling(host.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using FileStream file = File.Create(Path.Combine(dir, "control-dialog-" + (Environment.GetEnvironmentVariable("AMPLE_SHOT_THEME") ?? "default") + ".png"));
            png.Save(file);
        });
    }
}
