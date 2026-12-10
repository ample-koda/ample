using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>Pictures of the automation editor with every segment kind and the shape menu (written only when AMPLE_SHOTS_DIR is set).</summary>
public sealed class AutomationShapeShotTests
{
    private const string Text = "auto(1:200 linear, 2:8000 hold, 3:300 exp 60, 4:6000 s 40, 5:400 sine 3, 6:5000 square 4, 7:250 saw 4, 8:7000 pulse 4 25, 9:300 stairs 5, 10:9000)";

    [Fact]
    public void Editor_with_every_kind_and_the_menu_is_drawn_whole()
    {
        string? dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Exception? failed = null;
        WpfThread.Run(() => { try { Shoot(dir); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static void Shoot(string dir)
    {
        Directory.CreateDirectory(dir);
        // the theme resources of the Studio: the App of WpfThread
        if (Environment.GetEnvironmentVariable("AMPLE_SHOTS_LIGHT") == "1") Light(Application.Current!.Resources);
        foreach (double width in new[] { 420.0, 600.0, 760.0 })
        {
            foreach (double scale in new[] { 1.0, 1.5 })
            {
                AutomationEditorWindow window = new("Agjpqy ÉÅ cutoff", new AutoRange(20, 20000, "Hz", true), AutomationModel.Parse(Text)!, 16, true, _ => { }, null) { Width = width };
                UIElement content = (UIElement)window.Content;
                Grid host = new() { Width = width };
                host.SetResourceReference(Panel.BackgroundProperty, "Chrome");
                host.SetResourceReference(TextElement.ForegroundProperty, "Text");
                host.ColumnDefinitions.Add(new ColumnDefinition());
                host.RowDefinitions.Add(new RowDefinition());
                host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                window.Content = null;
                host.Children.Add(content);
                AutoPlot plot = Find(content)!;
                ContextMenu menu = plot.BuildShapeMenu(2);
                WrapPanel items = new() { Margin = new Thickness(8), Orientation = Orientation.Horizontal };
                foreach (MenuItem item in menu.Items.OfType<MenuItem>().ToList())
                {
                    menu.Items.Remove(item);
                    Menu bar = new() { Background = Brushes.Transparent };
                    bar.SetResourceReference(Control.ForegroundProperty, "Text");
                    bar.Items.Add(item);
                    items.Children.Add(bar);
                }

                Grid.SetRow(items, 1);
                host.Children.Add(items);
                host.Resources.MergedDictionaries.Add(window.Resources);
                host.LayoutTransform = new ScaleTransform(scale, scale);
                host.Measure(new Size(width * scale, 4000));
                host.Arrange(new Rect(0, 0, host.DesiredSize.Width, host.DesiredSize.Height));
                host.UpdateLayout();
                RenderTargetBitmap bmp = new((int)Math.Ceiling(host.DesiredSize.Width), (int)Math.Ceiling(host.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                bmp.Render(host);
                PngBitmapEncoder png = new();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using FileStream file = File.Create(Path.Combine(dir, $"automation-shapes-w{width:0}-{scale * 100:0}.png"));
                png.Save(file);
            }
        }
    }

    // a made-up light palette (the Studio has only neon and dark): what an editor that reads the theme brushes does on a light page
    private static void Light(ResourceDictionary r)
    {
        foreach ((string key, uint rgb) in new (string, uint)[] { ("Back", 0xF5F5F7), ("Panel", 0xEDEDF0), ("Chrome", 0xE4E4E8), ("Line", 0xC8C8D0), ("Text", 0x1E1E1E), ("Muted", 0x5A5A66) })
        {
            r[key] = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
    }

    private static AutoPlot? Find(DependencyObject root)
    {
        if (root is AutoPlot p) return p;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d && Find(d) is { } found) return found;
        }

        return null;
    }
}
