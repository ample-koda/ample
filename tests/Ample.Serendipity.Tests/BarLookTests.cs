using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The bar looks like the mock (owner, 2026-12-08: "exactly like the mock"): the icons are the mock's path data, and the name of a lit Fuse or Pulse
/// segment reads over its light at the brightest moment (4.5:1).
/// </summary>
public sealed partial class BarLookTests
{
    // the path data of the mock (B4/F4: transport, toggles, views), as it is in its source
    private static readonly Dictionary<string, string> Mock = new()
    {
        ["IconPlay"] = "M8 5v14l11-7z",
        ["IconPause"] = "M7 5h3v14H7zM14 5h3v14h-3z",
        ["IconStop"] = "M6 6h12v12H6z",
        ["IconRec"] = "M12 7a5 5 0 1 0 0.01 0z",
        ["IconLoop"] = "M4 12a6 6 0 0 1 6-6h8M15 3l3 3-3 3M20 12a6 6 0 0 1-6 6H6M9 21l-3-3 3-3",
        ["IconLive"] = "M13 3L5 14h6l-1 7 8-11h-6z",
        ["IconMidiIn"] = "M3 6h18v12H3zM8 6v7M12 6v7M16 6v7",
        ["IconMonitor"] = "M4 15v-3a8 8 0 0 1 16 0v3M4 15h3v5H4zM17 15h3v5h-3z",
        ["IconBlocks"] = "M4 4h6v6H4zM14 14h6v6h-6zM7 10v4h7",
        ["IconSource"] = "M9 7l-5 5 5 5M15 7l5 5-5 5",
        ["IconArrangement"] = "M3 6h10M7 12h12M3 18h8",
        ["IconPianoRoll"] = "M4 4h16v16H4zM4 9h7M4 14h11M4 19h5",
        ["IconMixer"] = "M6 4v16M12 4v16M18 4v16M4 9h4M10 15h4M16 7h4",
        ["IconPlaylist"] = "M4 6h12M4 12h12M4 18h9",
        ["IconWave"] = "M2 12h3l2-6 3 12 3-14 3 16 2-8h4",
    };

    // icons the bar got after the mock
    private static readonly Dictionary<string, string> Later = new() { ["IconMetronome"] = "M8 3h8l4 18H4zM6 15h12M12 15L18 6" };

    [Fact]
    public void The_icons_are_the_path_data_of_the_mock_and_every_bar_icon_uses_one()
    {
        string root = RepoRoot();
        string icons = File.ReadAllText(Path.Combine(root, "src", "Ample.Serendipity", "BarIcons.xaml"));
        Dictionary<string, string> found = Geometry().Matches(icons).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.Equal(Mock.Concat(Later).OrderBy(p => p.Key), found.OrderBy(p => p.Key));
        WpfThread.Run(() =>
        {
            foreach (string key in Mock.Keys.Concat(Later.Keys)) Assert.IsAssignableFrom<System.Windows.Media.Geometry>(Application.Current.FindResource(key));   // they parse
        });

        // the bar draws no Segoe glyph any more: every icon of the transport, the toggles and the views is a BarGlyph of the dictionary
        string window = File.ReadAllText(Path.Combine(root, "src", "Ample.Serendipity", "MainWindow.xaml"));
        int start = window.IndexOf("<local:BarFold x:Name=\"BarRow\"", StringComparison.Ordinal), end = window.IndexOf("</local:BarFold>", StringComparison.Ordinal);
        string bar = window[start..end];
        Assert.DoesNotContain("ToolIcon", bar, StringComparison.Ordinal);
        foreach (string key in Mock.Keys.Concat(Later.Keys).Where(k => k != "IconPause")) Assert.Contains("{StaticResource " + key + "}", bar, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("build", PlayMode.Build)]
    [InlineData("fuse", PlayMode.Fuse)]
    [InlineData("pulse", PlayMode.Pulse)]
    public void Each_segment_of_the_mode_switch_names_its_mode(string tag, PlayMode mode)
    {
        string window = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Serendipity", "MainWindow.xaml"));
        string name = mode + "ModeButton";
        Match segment = Regex.Match(window, "x:Name=\"" + name + "\"[^>]*Tag=\"([a-z]+)\"");
        Assert.True(segment.Success, name + " is found");
        Assert.Equal(tag, segment.Groups[1].Value);
        Assert.Equal(mode, PlayModes.OfTag(segment.Groups[1].Value));
        Assert.Equal(PlayMode.Build, PlayModes.OfTag(null));
    }

    [Theory]
    [InlineData("fuse", "Fuse", false)]
    [InlineData("pulse", "Pulse", false)]
    [InlineData("fuse", "Fuse", true)]
    [InlineData("pulse", "Pulse", true)]
    public void The_name_of_a_lit_segment_reads_over_its_light_at_the_brightest_moment(string tag, string name, bool mockSound)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            ResourceDictionary app = Application.Current.Resources;
            string[] keys = [.. StudioTheme.NeonBar.Keys];
            Dictionary<string, object> before = keys.ToDictionary(k => k, k => app[k]);
            try
            {
                foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon })
                {
                    foreach (string key in keys) app[key] = before[key];
                    StudioTheme.BarColours(app, theme);
                    // the full level held, or the mock's sound up to its loudest frame
                    double[] levels = mockSound ? MockLevel.UpToLoudest() : [.. Enumerable.Repeat(1.0, 60)];
                    double ratio = Contrast(tag, name, levels, out string where);
                    Assert.True(ratio >= 4.5, $"{name} in {theme} ({(mockSound ? "mock sound" : "held full level")}): {ratio:0.00}:1 at the brightest moment ({where})");
                }
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                foreach (string key in keys) app[key] = before[key];
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    // a lit segment playing the given levels, one a frame: the contrast of white text against the brightest pixel behind the name
    private static double Contrast(string tag, string name, double[] levels, out string where)
    {
        ModeFx.ReducedMotionOverride = false;
        try
        {
            TextBlock label = new() { Text = name, VerticalAlignment = VerticalAlignment.Center };
            ToggleButton segment = new() { Style = (Style)Application.Current.FindResource("BarSegment"), IsChecked = true, Tag = tag, Content = label };
            Border host = new() { Width = 62, Height = 36, Child = segment };
            host.SetResourceReference(Border.BackgroundProperty, "BarBack");
            host.Measure(new Size(62, 36));
            host.Arrange(new Rect(0, 0, 62, 36));
            host.UpdateLayout();
            if (tag == "fuse") ModeFx.Attach(segment, ModeFx.FuseColor, new OrbitLook(OrbitLook.Audio, audio: true));
            else ModeFx.Attach(segment, ModeFx.PulseColor, new ScopeLook());
            ModeFx.Set(segment, ModeFxState.Running, 120);
            foreach (double level in levels) ModeFx.Level(segment, level, 1 / 60.0);
            host.UpdateLayout();
            Assert.Equal(Colors.White, ((SolidColorBrush)label.Foreground).Color);
            // the ink of the letters (their outline bounds), not the line box with its empty space above the capitals
            FormattedText text = new(name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch), label.FontSize, Brushes.White, 1.0);
            Rect ink = text.BuildGeometry(label.TranslatePoint(default, host)).Bounds;
            Int32Rect box = new((int)Math.Floor(ink.X), (int)Math.Floor(ink.Y), (int)Math.Ceiling(ink.Right) - (int)Math.Floor(ink.X), (int)Math.Ceiling(ink.Bottom) - (int)Math.Floor(ink.Y));
            label.Visibility = Visibility.Hidden;   // what is behind the name
            host.UpdateLayout();
            double brightest = 0;
            string px = string.Empty;
            // the Fuse light also at every sixteenth of a turn from there, at the last level (the sound may stop it anywhere)
            for (int step = 0; step < (tag == "fuse" ? 16 : 1); step++)
            {
                if (step > 0) ModeFx.Level(segment, levels[^1], 1 / 16.0 / (0.35 + (2.2 * levels[^1])));
                Brightest(Render(host, 62, 36), box, ref brightest, ref px);
            }

            where = $"behind the name {box.Width}x{box.Height} at {box.X},{box.Y}: luminance {brightest:0.000} at {px}";
            return 1.05 / (brightest + 0.05);
        }
        finally
        {
            ModeFx.ReducedMotionOverride = null;
        }
    }

    private static void Brightest(byte[] pixels, Int32Rect box, ref double brightest, ref string px)
    {
        for (int y = box.Y; y < box.Y + box.Height; y++)
        {
            for (int x = box.X; x < box.X + box.Width; x++)
            {
                int i = ((y * 62) + x) * 4;
                double l = Luminance(pixels[i + 2], pixels[i + 1], pixels[i]);
                if (l > brightest) px = $"{x},{y} #{pixels[i + 2]:X2}{pixels[i + 1]:X2}{pixels[i]:X2}";
                brightest = Math.Max(brightest, l);
            }
        }
    }

    private static byte[] Render(FrameworkElement element, int width, int height)
    {
        RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        byte[] pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    // the relative luminance of WCAG 2
    private static double Luminance(byte r, byte g, byte b)
    {
        static double Linear(byte c)
        {
            double v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linear(r)) + (0.7152 * Linear(g)) + (0.0722 * Linear(b));
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [GeneratedRegex("<Geometry x:Key=\"([A-Za-z]+)\">([^<]+)</Geometry>")]
    private static partial Regex Geometry();
}
