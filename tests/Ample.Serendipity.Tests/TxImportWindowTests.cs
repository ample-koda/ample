using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Storage.Package;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The import window asks where the samples of a package go, shows what that changes in the song as the web dialog does
/// (tiles, struck and new lines, a table of the files), and does it.
/// </summary>
public sealed class TxImportWindowTests
{
    private static readonly string[] Names = ["one", "two"];

    [Fact]
    public async Task The_window_asks_where_the_samples_go_and_shows_what_changes_first()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tximport-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            Directory.CreateDirectory(Path.Combine(session.ProjectRoot, "mine"));
            await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "mine", "first.wav"), Bytes(1));
            string package = Package(folder);
            WpfThread.Run(() =>
            {
                // the window goes on after its work on this thread, as in the Studio
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                TxImportWindow window = new(session, package, _ => { }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
                window.Show();
                try
                {
                    StackPanel samples = Of<StackPanel>(window, "samples");
                    TextBlock status = Of<TextBlock>(window, "status");
                    StackPanel plan = Of<StackPanel>(window, "plan"), changes = Of<StackPanel>(window, "changes");
                    TextBox into = Of<TextBox>(window, "samplesFolder");
                    Button check = Of<Button>(window, "check"), import = Of<Button>(window, "import");
                    Wait(() => samples.IsVisible && check.IsEnabled);   // a package from the viewer is read at once
                    Assert.Contains("The package has 2 samples (", Of<TextBlock>(window, "question").Text, StringComparison.Ordinal);
                    Assert.Equal("samples/pkg", into.Text);
                    Press(Of<RadioButton>(window, "inFolder"));
                    // the plan shows before the run ends: Check only counts again when it is enabled (on Windows the end comes a step later)
                    Wait(() => Text(changes).Contains("+ file samples/pkg/two.wav", StringComparison.Ordinal) && check.IsEnabled);
                    Assert.Contains("+ file mine/first.wav", Text(changes), StringComparison.Ordinal);   // the project has this one already
                    Assert.Contains("- file takes/two.wav", Text(changes), StringComparison.Ordinal);
                    TextBlock struck = Find<TextBlock>(changes).First(b => b.Text == "- file takes/two.wav");
                    Assert.Equal(TextDecorations.Strikethrough, struck.TextDecorations);
                    // Package, Identical already, Relinked, Extracted
                    UniformGrid tiles = Find<UniformGrid>(plan).Single();
                    Assert.Equal(["PACKAGE|Full", "IDENTICAL ALREADY|0", "RELINKED|1", "EXTRACTED|1"], tiles.Children.Cast<Border>().Select(Tile));
                    string files = Text(plan);
                    Assert.Contains("relinked (same SHA-256 elsewhere)", files, StringComparison.Ordinal);
                    Assert.Single(Find<TextBox>(plan), b => b.Text == "samples/pkg/two.wav");   // the place of an extraction can be changed
                    Assert.True(Of<RadioButton>(window, "convert").IsChecked);
                    Assert.True(import.IsEnabled);
                    Picture(window);
                    into.Text = "music/new";
                    Assert.False(import.IsEnabled);   // what is imported was shown first
                    Press(check);
                    // the step later counts here too: Import does nothing before Check is enabled again
                    Wait(() => Text(changes).Contains("+ file music/new/two.wav", StringComparison.Ordinal) && check.IsEnabled && import.IsEnabled);
                    Press(import);
                    Wait(() => status.Text.StartsWith("Imported into", StringComparison.Ordinal));
                }
                finally
                {
                    window.Close();
                }
            });
            Assert.True(File.Exists(Path.Combine(session.ProjectRoot, "music", "new", "two.wav")));
            Assert.False(File.Exists(Path.Combine(session.ProjectRoot, "music", "new", "one.wav")));
            Assert.Contains("file mine/first.wav", await File.ReadAllTextAsync(Path.Combine(session.ProjectRoot, "in.amplet")), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    // the plan on the screen is what is imported: a choice or a package that changes meanwhile is checked again first
    [Fact]
    public async Task What_changed_since_the_plan_is_not_imported_before_it_was_shown()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tximport-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            string package = Package(folder);
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                TxImportWindow window = new(session, package, _ => { }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
                window.Show();
                try
                {
                    TextBlock status = Of<TextBlock>(window, "status");
                    Button check = Of<Button>(window, "check"), import = Of<Button>(window, "import");
                    StackPanel body = Of<StackPanel>(window, "body");
                    Wait(() => check.IsEnabled && import.IsEnabled);
                    Press(check);
                    Assert.False(body.IsEnabled);   // nothing can be chosen while it reads
                    Of<TextBox>(window, "songName").Text = "other.amplet";   // and what changes all the same is not taken for what was checked
                    Wait(() => check.IsEnabled);
                    Assert.False(import.IsEnabled);
                    Assert.Contains("Check again", status.Text, StringComparison.Ordinal);
                    Press(check);
                    Wait(() => check.IsEnabled && import.IsEnabled);
                    Assert.True(body.IsEnabled);
                    File.Delete(package);
                    Package(folder, 7);   // another package with the same name
                    Press(import);
                    Wait(() => check.IsEnabled);
                    Assert.Contains("changed after the check", status.Text, StringComparison.Ordinal);
                    Assert.False(import.IsEnabled);
                    Assert.False(File.Exists(Path.Combine(session.ProjectRoot, "other.amplet")));
                    Press(check);
                    Wait(() => check.IsEnabled && import.IsEnabled);
                    Press(import);
                    Wait(() => status.Text.StartsWith("Imported into", StringComparison.Ordinal));
                }
                finally
                {
                    window.Close();
                }
            });
            Assert.Equal(Bytes(7), await File.ReadAllBytesAsync(Path.Combine(session.ProjectRoot, "takes", "one.wav")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private static T Of<T>(TxImportWindow window, string field) => (T)typeof(TxImportWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T hit) yield return hit;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }

    private static string Text(DependencyObject root) => string.Join("\n", Find<TextBlock>(root).Select(b => b.Text));

    private static string Tile(Border tile) => string.Join("|", Find<TextBlock>(tile).Take(2).Select(b => b.Text));

    private static void Press(ButtonBase button)
    {
        if (button is RadioButton radio) radio.IsChecked = true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Wait(Func<bool> done)
    {
        WpfThread.PumpUntil(done, 0, 20_000);
        Assert.True(done());
    }

    private static byte[] Bytes(byte value) =>
    [
        .. "RIFF"u8, 40, 0, 0, 0, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0,
        0x44, 0xAC, 0, 0, 0x88, 0x58, 1, 0, 2, 0, 16, 0, .. "data"u8, 4, 0, 0, 0, value, 0, value, 0,
    ];

    private static string Package(string folder, byte first = 1)
    {
        string song = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n"
            + string.Concat(Names.Select(n => $"import-audio {n} at 1 for 1 {{\n  file takes/{n}.wav\n}}\n"));
        TxSource[] files = [.. Names.Select((n, i) => new TxSource($"takes/{n}.wav", AmpleTx.Roles.Source, "audio/wav", n + ".wav", $"takes/{n}.wav", Bytes: Bytes((byte)(i + first))))];
        string path = Path.Combine(folder, "pkg.ampletx");
        TxWriter.Write(path, "full", (JsonObject)JsonNode.Parse("{}")!, [new TxSource("in.amplet", AmpleTx.Roles.Song, "text/plain", "in.amplet", "in.amplet", Text: song), .. files]);
        return path;
    }

    // a picture of the window, for a person (AMPLE_WINDOW_PICTURES=<folder>)
    private static void Picture(Window window)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_WINDOW_PICTURES") is not { Length: > 0 } to) return;
        window.UpdateLayout();
        RenderTargetBitmap shot = new((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        shot.Render(window);
        PngBitmapEncoder png = new() { Frames = { BitmapFrame.Create(shot) } };
        using FileStream file = File.Create(Path.Combine(to, "import-samples-studio.png"));
        png.Save(file);
    }
}
