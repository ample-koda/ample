using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The pages of the start as they are drawn: no text is cut and every control has a name. With AMPLE_SHOTS_DIR set, a picture of each in three themes at 100 % and 150 %. The window
/// has its own colours, so one process draws all themes. It stays beside the screens.
/// </summary>
public sealed class StartPageTests
{
    private const string Letters = "Agjpqy ÉÅ";   // deep and high letters

    private static readonly double[] Scales = [1.0, 1.5];

    private static readonly string[] PageNames =
    [
        "word-begins", "word-draws", "word-whole", "koda-hops", "koda-home", "chooser", "chooser-empty", "load-blocks", "load-notes", "load-keys", "load-list", "failed",
    ];

    /// <summary>Every page and look.</summary>
    /// <returns>The names.</returns>
    public static TheoryData<string> Pages() => [.. PageNames];

    [Theory]
    [MemberData(nameof(Pages))]
    public void No_text_is_cut(string page) => WpfThread.Run(() =>
    {
        StartWindow window = Make(StudioTheme.Metal, page);
        try
        {
            Assert.Empty(CutText.Of((FrameworkElement)window.Content));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Every_control_of_the_list_can_be_reached_and_says_what_it_is() => WpfThread.Run(() =>
    {
        StartWindow window = Make(StudioTheme.Metal, "chooser");
        try
        {
            Control[] all = [.. DialogParts.All<Control>(window).Where(c => c is Button or CheckBox or ListBox or ListBoxItem)];
            Assert.All(all, c => Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c).GetName()), c.GetType().Name + " has no name"));
            Assert.All(all.Where(c => c is not ListBox), c => Assert.True(c.Focusable && c.IsTabStop));
            Assert.Contains(all, c => AutomationProperties.GetName(c).StartsWith("Remove Copper", StringComparison.Ordinal));
            Assert.Equal("Always reopen the last project", DialogParts.All<CheckBox>(window).Single().Content);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData("load-blocks")]
    [InlineData("load-notes")]
    [InlineData("load-keys")]
    [InlineData("load-list")]
    public void Every_picture_of_a_load_says_the_same_steps(string page) => WpfThread.Run(() =>
    {
        StartWindow window = Make(StudioTheme.Metal, page);
        try
        {
            string said = AutomationProperties.GetName(DialogParts.All<LoadPicture>(window).Single());
            Assert.Equal("Project folder: done, Project panels: done, Song tabs 3 of 4: now, Song check: to do, Block board: to do", said);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData("load-blocks")]
    [InlineData("load-notes")]
    [InlineData("load-keys")]
    [InlineData("load-list")]
    public void The_lines_around_the_picture_stand_still_when_the_load_comes(string page) => WpfThread.Run(() =>
    {
        StartWindow word = Make(StudioTheme.Metal, "word-whole"), load = Make(StudioTheme.Metal, page);
        try
        {
            Assert.Equal(new Size(word.ActualWidth, word.ActualHeight), new Size(load.ActualWidth, load.ActualHeight));
            Assert.Equal(CornerOf(word, t => t.Text.StartsWith("Version", StringComparison.Ordinal)), CornerOf(load, t => t.Text.StartsWith("Version", StringComparison.Ordinal)));
            Assert.Equal(CornerOf(word, IsStep), CornerOf(load, IsStep));
        }
        finally
        {
            word.Close();
            load.Close();
        }
    });

    private static bool IsStep(TextBlock text) => AutomationProperties.GetLiveSetting(text) == AutomationLiveSetting.Polite;

    private static Point CornerOf(StartWindow window, Func<TextBlock, bool> which) => DialogParts.All<TextBlock>(window).Single(which).TranslatePoint(default, window);

    [ShotFact]
    public void Every_page_is_drawn_in_every_theme() => WpfThread.Run(() =>
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;
        Directory.CreateDirectory(dir);
        foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon, StudioTheme.Metal })
        {
            foreach (string page in PageNames)
            {
                StartWindow window = Make(theme, page);
                try
                {
                    foreach (double scale in Scales) Draw(window, scale, Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"start-{theme}-{page}-{scale * 100:0}.png")));
                }
                finally
                {
                    window.Close();
                }
            }
        }
    });

    // a window that stands at one moment of a start
    private static StartWindow Make(string theme, string page)
    {
        double now = 0;
        bool koda = page.StartsWith("koda", StringComparison.Ordinal) || page == "load-keys";
        LoadLook load = page switch
        {
            "load-notes" => LoadLook.Notes,
            "load-keys" => LoadLook.Keys,
            "load-list" => LoadLook.List,
            _ => LoadLook.Blocks,
        };
        StartFlow flow = new(koda ? StartLook.Koda : StartLook.Letters, still: load == LoadLook.List);
        StartWindow window = new(StartColours.Of(theme), flow, load, () => now)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -9000,
            Top = -9000,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        flow.Seen(0);
        switch (page)
        {
            case "word-begins":
                break;
            case "word-draws":
                flow.Done(StartStep.Theme, 0);
                flow.Done(StartStep.Window, 1000);
                now = 1150;   // the L draws itself
                break;
            case "koda-hops":
                flow.Done(StartStep.Theme, 0);
                now = 600;   // over the third letter
                break;
            default:
                flow.Done(StartStep.AudioAndLayout, 0);
                now = 1900;   // whole, and not long enough yet
                break;
        }

        window.Turn(stir: true);
        if (page.StartsWith("load", StringComparison.Ordinal))
        {
            window.LoadStarts("Night Drive " + Letters, 0);
            window.CancelWith(() => { });
            flow.Load.Reach(LoadStep.Tabs, 3, 4, 2000);
            now = 5000;
        }
        else if (page.StartsWith("chooser", StringComparison.Ordinal))
        {
            ChooserModel model = new(page == "chooser" ? Recent() : [], reopen: false);
            window.Ask(model, folder => !folder.Contains("Copper", StringComparison.Ordinal));
            WpfThread.PumpUntil(() => model.Rows.All(r => r.State != FolderState.Looking), 0, 20_000, "the folders");
            now = 5000;
        }
        else if (page == "failed")
        {
            window.LoadStarts("Night Drive " + Letters, 0);
            window.Fail("Access to the path is denied.", "C:\\Music\\AMPLE\\Night Drive " + Letters);
        }

        window.Turn(stir: true);
        window.UpdateLayout();
        return window;
    }

    private static RecentRow[] Recent() =>
    [
        new("C:\\Music\\AMPLE\\Night Drive " + Letters, "Today"),
        new("C:\\Music\\AMPLE\\Copper Rain", "Yesterday"),
        new("D:\\Songs of a long summer\\with a folder in a folder in a folder in a folder\\and one more\\Paper Planes", "31 December 2025"),
        new("C:\\Music\\AMPLE\\First song", string.Empty),
    ];

    private static void Draw(StartWindow window, double scale, string path)
    {
        FrameworkElement content = (FrameworkElement)window.Content;
        Rect all = new(0, 0, content.ActualWidth, content.ActualHeight);
        DrawingVisual drawing = new();
        using (DrawingContext context = drawing.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, all);
            context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all }, null, all);   // the whole box: without it only what is drawn
        }

        RenderTargetBitmap picture = new((int)(all.Width * scale), (int)(all.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(drawing);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(picture));
        using FileStream file = File.Create(path);
        png.Save(file);
    }
}
