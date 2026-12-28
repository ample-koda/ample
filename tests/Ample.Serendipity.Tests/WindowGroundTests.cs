using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>Every window of the Studio has the ground of its theme, not the white one of Windows.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class WindowGroundTests
{
    [Fact]
    public void Every_window_says_its_own_ground()
    {
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        Regex window = new(@"class \w+(\([^)]*\))? : Window\b", RegexOptions.CultureInvariant);
        string[] made = [.. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => window.IsMatch(File.ReadAllText(f)) && Path.GetFileName(f) != "MainWindow.xaml.cs")];
        Assert.True(made.Length > 50, "the windows are found by their base class");
        string[] bare = [.. made.Where(f => !Regex.IsMatch(File.ReadAllText(f), @"BackgroundProperty|\bBackground = ")).Select(f => Path.GetFileName(f)!)];
        Assert.True(bare.Length == 0, "without a ground of the theme: " + string.Join(", ", bare));
    }

    private static IEnumerable<string> Texts(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if (child is TextBlock text) yield return text.Text;
            foreach (string inside in Texts(child)) yield return inside;
        }
    }

    [Theory]
    [InlineData("metal")]
    [InlineData("dark")]
    public void The_windows_that_record_are_drawn_on_the_ground_of_the_theme(string name) => WpfThread.Run(() =>
    {
        using InTheme theme = new(name == "metal" ? StudioTheme.Metal : StudioTheme.Dark);
        Color ground = ((SolidColorBrush)Application.Current.FindResource("Chrome")).Color;
        RecordAlong along = new(() => { }, () => { }, () => null);
        foreach ((string what, Window window) in new (string, Window)[]
            { ("recorder", new RecorderWindow(Path.GetTempPath(), string.Empty, along, "Record audio at bar 5")), ("hum", new HumWindow(120)) })
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -4000;
            window.Show();
            try
            {
                WpfThread.PumpUntil(() => window.IsLoaded, 600, 20_000);
                Assert.DoesNotContain(Texts(window), t => t.Contains("ecording…", StringComparison.Ordinal));   // nothing records yet
                RenderTargetBitmap drawn = new((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                drawn.Render(window);
                byte[] pixel = new byte[4];
                drawn.CopyPixels(new Int32Rect(drawn.PixelWidth - 6, drawn.PixelHeight - 6, 1, 1), pixel, 4, 0);
                if (Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR") is { Length: > 0 } dir)
                {
                    PngBitmapEncoder png = new();
                    png.Frames.Add(BitmapFrame.Create(drawn));
                    using FileStream file = File.Create(Path.Combine(dir, $"{what}-{name}.png"));
                    png.Save(file);
                }

                Assert.Equal((ground.R, ground.G, ground.B), (pixel[2], pixel[1], pixel[0]));
            }
            finally
            {
                window.Close();
            }
        }
    });
}
