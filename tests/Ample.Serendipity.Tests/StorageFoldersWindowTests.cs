using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>SA-05: the question about folders outside a project, in its real window: what Save keeps, what closing keeps, and a picture in both themes.</summary>
public sealed class StorageFoldersWindowTests : IDisposable
{
    private const string Far = @"\\ample-test.invalid\music\takes";
    private readonly string folder = Directory.CreateTempSubdirectory("ample-folders-window-").FullName;
    private readonly string root;
    private readonly string mine;
    private readonly string archive;

    public StorageFoldersWindowTests()
    {
        root = Path.Combine(folder, "project");
        mine = Path.Combine(folder, "mine");
        archive = Path.Combine(folder, "Agjpqy ÉÅ archive");
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        Directory.CreateDirectory(archive);
        Assert.True(Ample.Audio.IO.Junction.TryCreate(Path.Combine(root, "old takes"), archive));
        string system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "takes");
        File.WriteAllText(Path.Combine(root, ".ample", "storage.json"), System.Text.Json.JsonSerializer.Serialize(
            new { dataPath = Far, archivePath = "old takes", movingFrom = new[] { system } }));
    }

    public void Dispose()
    {
        Directory.Delete(Path.Combine(root, "old takes"));   // the link itself, first
        Directory.Delete(folder, true);
    }

    [Fact]
    public void The_safe_answer_is_chosen_first_and_saving_it_uses_no_folder_outside()
    {
        bool saved = Show(window =>
        {
            Assert.Equal(3, All<RadioButton>(window).Count(r => r.IsChecked == true));
            Assert.All(All<RadioButton>(window).Where(r => r.IsChecked == true), r => Assert.NotEqual("Use this folder", Name(r)));
            Assert.Contains(All<TextBlock>(window), t => t.Text == "Link to " + archive);
            Assert.Single(All<RadioButton>(window), r => !r.IsEnabled);   // the system folder can never be accepted
            Press(window, "Save");
        });
        Assert.True(saved);
        Assert.False(StorageFolders.HasPending(root));
        StorageSettings now = StorageSettings.Load(root);
        Assert.Null(now.DataPath);
        Assert.Null(now.ArchivePath);
        Assert.Empty(now.MovingFrom);
    }

    [Fact]
    public void Another_folder_and_an_accepted_one_count_after_save()
    {
        bool saved = Show(window =>
        {
            All<RadioButton>(window).First(r => Name(r) == "Use another folder").IsChecked = true;
            Press(window, "Save");   // no folder filled in: the window says so and stays
            Assert.True(window.IsVisible);
            Assert.Contains(All<TextBlock>(window), t => t.IsVisible && t.Text == "Fill in the folder to use.");
            Assert.True(StorageFolders.HasPending(root));
            All<TextBox>(window).First(b => b.IsVisible).Text = mine;
            All<RadioButton>(window).Where(r => Name(r) == "Use this folder").ElementAt(1).IsChecked = true;
            Press(window, "Save");
        });
        Assert.True(saved);
        StorageSettings now = StorageSettings.Load(root);
        Assert.Equal(mine, now.DataPath);
        Assert.Equal(archive, now.ArchivePath);
        Assert.Empty(now.MovingFrom);
    }

    [Fact]
    public void Deciding_later_keeps_nothing_and_the_question_stays_open()
    {
        Assert.False(Show(window =>
        {
            All<RadioButton>(window).Where(r => Name(r) == "Use this folder").ElementAt(1).IsChecked = true;
            window.Close();
        }));
        Assert.True(StorageFolders.HasPending(root));
        Assert.Null(StorageSettings.Load(root).ArchivePath);
    }

    [ShotFact]
    public void The_question_is_drawn_in_both_themes_when_a_picture_folder_is_set()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        foreach (string theme in new[] { "dark", "light" })
        {
            Show(
                window =>
                {
                    All<RadioButton>(window).First(r => Name(r) == "Use another folder").IsChecked = true;
                    All<TextBox>(window).First(b => b.IsVisible).Text = @"D:\Agjpqy ÉÅ";
                    window.UpdateLayout();
                    FrameworkElement all = (FrameworkElement)window.Content;
                    DrawingVisual page = new();
                    using (DrawingContext draw = page.RenderOpen())
                    {
                        Rect box = new(0, 0, all.ActualWidth, all.ActualHeight);
                        draw.DrawRectangle(window.Background, null, box);
                        draw.DrawRectangle(new VisualBrush(all) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = box }, null, box);
                    }

                    RenderTargetBitmap bmp = new((int)(all.ActualWidth * 1.5), (int)(all.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                    bmp.Render(page);
                    PngBitmapEncoder png = new();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using FileStream stream = File.Create(Path.Combine(dir, $"storage-folders-{theme}.png"));
                    png.Save(stream);
                    window.Close();
                },
                theme);
        }
    }

    /// <summary>Shows the window as the Studio does (a dialog), lets a check act on it once it is loaded, and closes it whatever the check did.</summary>
    private bool Show(Action<Window> act, string theme = "dark")
    {
        bool saved = false;
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            StudioTheme.Apply(Application.Current.Resources, theme);
            StorageFoldersWindow window = new(root, StorageFolders.List(root)) { WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = false };
            window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                try
                {
                    act(window);
                }
                catch (Exception ex)
                {
                    failed = ex;
                }
                finally
                {
                    if (window.IsVisible) window.Close();
                }
            });
            try
            {
                saved = window.ShowDialog() == true;
            }
            finally
            {
                StudioTheme.Apply(Application.Current.Resources, "dark");
            }
        });
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
        return saved;
    }

    private static string Name(DependencyObject o) => AutomationProperties.GetName(o);

    // Click, not the peer's Invoke: that one comes a dispatcher turn later
    private static void Press(Window window, string label) =>
        All<Button>(window).Single(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static IEnumerable<T> All<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (T below in All<T>(child)) yield return below;
        }
    }
}
