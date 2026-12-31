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

    // the place typed back is the first place again: the change before it is gone (found in a review under Wine, 2026-12-30)
    [Fact]
    public Task A_place_that_is_typed_back_is_not_kept_as_changed() => InWindowAsync((w, _) =>
    {
        string first = w.Place.Text;
        w.Leave("takes/elsewhere.wav");
        Assert.Equal(["takes/elsewhere.wav"], w.Changed.Values);
        Assert.False(w.Import.IsEnabled);
        w.Leave(first);
        Assert.Empty(w.Changed);
        Assert.False(w.Import.IsEnabled);   // what is on the screen was checked with the other place
        w.Check();
        Assert.Equal(first, w.Place.Text);
        // an empty box is the first place too, and shows it
        w.Leave("takes/elsewhere.wav");
        w.Leave("  ");
        Assert.Empty(w.Changed);
        Assert.Equal(first, w.Place.Text);
        // leaving the box without a change asks for no new check
        w.Check();
        w.Leave(first);
        Assert.True(w.Import.IsEnabled);
    });

    // The plan gives back the place with the change in it. The box held that for the first place, so a visit without a change took the change away (review of #3659)
    [Fact]
    public Task A_changed_place_stays_over_checks_and_over_a_visit_without_a_change() => InWindowAsync((w, _) =>
    {
        w.Leave("takes/elsewhere.wav");
        for (int round = 1; round <= 3; round++)
        {
            w.Check();
            Assert.Equal("takes/elsewhere.wav", w.Place.Text);
            w.Leave(w.Place.Text);
            Assert.Equal(["takes/elsewhere.wav"], w.Changed.Values);
            Assert.True(w.Import.IsEnabled, $"a visit without a change asked for a new check, round {round}");
        }
    });

    [Fact]
    public Task The_first_place_typed_back_after_a_check_takes_the_change_away() => InWindowAsync((w, _) =>
    {
        string first = w.Place.Text;
        w.Leave("takes/elsewhere.wav");
        w.Check();
        w.Leave(first);
        Assert.Empty(w.Changed);
        Assert.False(w.Import.IsEnabled);
        w.Check();
        Assert.Equal(first, w.Place.Text);
        Assert.Empty(w.Changed);
    });

    [Fact]
    public Task An_empty_box_after_a_check_gives_the_first_place() => InWindowAsync((w, _) =>
    {
        string first = w.Place.Text;
        w.Leave("takes/elsewhere.wav");
        w.Check();
        w.Leave("  ");
        Assert.Equal(first, w.Place.Text);
        Assert.Empty(w.Changed);
        w.Check();
        Assert.Equal(first, w.Place.Text);
    });

    // another file is at the place that was asked for: the plan puts the file beside it, the box shows where, and that is where it is written
    [Fact]
    public async Task A_place_that_the_plan_moved_is_shown_and_a_visit_changes_nothing()
    {
        string moved = string.Empty, root = string.Empty;
        await InWindowAsync(
            (w, session) =>
            {
                root = session.ProjectRoot;
                w.Leave("busy.wav");
                w.Check();
                moved = w.Place.Text;
                Assert.NotEqual("busy.wav", moved);
                w.Leave(moved);
                Assert.Equal(["busy.wav"], w.Changed.Values);
                Assert.True(w.Import.IsEnabled);
                w.Check();
                Assert.Equal(moved, w.Place.Text);
                w.ImportIt();
                Assert.Equal(Bytes(9), File.ReadAllBytes(Path.Combine(root, "busy.wav")));
                Assert.Equal(Bytes(1), File.ReadAllBytes(Path.Combine(root, moved)));
            },
            project => File.WriteAllBytes(Path.Combine(project, "busy.wav"), Bytes(9)));
    }

    [Fact]
    public Task The_file_goes_where_the_last_checked_plan_says() => InWindowAsync((w, session) =>
    {
        string first = w.Place.Text;
        w.Leave("takes/elsewhere.wav");
        w.Check();
        w.Leave(w.Place.Text);
        w.ImportIt();
        Assert.Equal(Bytes(1), File.ReadAllBytes(Path.Combine(session.ProjectRoot, "takes", "elsewhere.wav")));
        Assert.False(File.Exists(Path.Combine(session.ProjectRoot, first)));
    });

    // review of #3659: the places are forgotten, and the plan on the screen was made with them
    [Fact]
    public Task A_plan_is_not_kept_for_an_import_when_its_places_are_forgotten() => InWindowAsync((w, _) =>
    {
        w.Leave("takes/elsewhere.wav");
        w.Check();
        Of<TextBox>(w.Window, "samplesFolder").Text = string.Empty;
        w.Check(ready: false);
        Assert.False(w.Import.IsEnabled);
        Press(Of<RadioButton>(w.Window, "asPackage"));
        w.Wait();
        w.Leave("takes/elsewhere.wav");
        w.Check();
        Press(Of<RadioButton>(w.Window, "inFolder"));   // no folder is given: nothing is read, and the places are gone
        Assert.Empty(w.Changed);
        Assert.False(w.Import.IsEnabled);
    });

    // another way of importing or another project folder can give a file another standard place: the one of before is not used for a file with a change
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_standard_place_is_asked_again_after_another_way_of_importing(bool folder) => InWindowAsync((w, _) =>
    {
        string first = w.Place.Text;
        w.Leave("takes/elsewhere.wav");
        w.Check();
        if (folder) Of<TextBox>(w.Window, "newFolder").Text = "elsewhere";
        else Press(Of<RadioButton>(w.Window, Of<RadioButton>(w.Window, "anyway").IsChecked == true ? "convert" : "anyway"));
        Assert.Empty(Of<Dictionary<string, string>>(w.Window, "standard"));
        Assert.Equal(["takes/elsewhere.wav"], w.Changed.Values);
        w.Leave(first);   // not known to be the standard place now: asked for as typed
        Assert.Equal([first], w.Changed.Values);
        w.Leave("  ");   // an empty box asks the plan for its own place
        Assert.Empty(w.Changed);
        w.Check();
        Assert.Equal(first, w.Place.Text);
        Assert.Empty(w.Changed);
    });

    // Enter, an access key or automation presses Import while the box still has the focus: what was typed is not dropped without a word
    [Fact]
    public Task A_place_that_was_typed_and_not_left_is_not_dropped_by_an_import() => InWindowAsync((w, session) =>
    {
        string first = w.Place.Text;
        w.Place.Text = "takes/elsewhere.wav";
        Press(w.Import);
        Assert.Equal(["takes/elsewhere.wav"], w.Changed.Values);
        Assert.False(w.Import.IsEnabled);
        Assert.Contains("Check again", Of<TextBlock>(w.Window, "status").Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(session.ProjectRoot, first)));
        // and Check reads it too
        w.Place.Text = "takes/third.wav";
        w.Check();
        Assert.Equal("takes/third.wav", w.Place.Text);
        w.ImportIt();
        Assert.Equal(Bytes(1), File.ReadAllBytes(Path.Combine(session.ProjectRoot, "takes", "third.wav")));
    });

    // A row of a plan that is not shown any more can still get an event (its box had the focus, a late event, automation that kept the element):
    // it changes nothing, and the plan that is shown stays the one an import does (independent review of #3659)
    [Fact]
    public Task A_row_of_an_older_plan_changes_nothing() => InWindowAsync((w, session) =>
    {
        string first = w.Place.Text;
        TextBox plain = w.Place;   // of the first plan
        w.Leave("takes/elsewhere.wav");
        w.Check();
        TextBox moved = w.Place;   // of the plan with the change
        // the row of the first plan, with another text
        plain.Text = "takes/stale.wav";
        plain.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Equal(["takes/elsewhere.wav"], w.Changed.Values);
        Assert.True(w.Import.IsEnabled);
        w.Leave(first);
        w.Check();
        Assert.Empty(w.Changed);
        // the row of the plan with the change, as it was: it would put the change back
        moved.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Empty(w.Changed);
        Assert.True(w.Import.IsEnabled);
        // and Check does not read them either
        w.Check();
        Assert.Equal(first, w.Place.Text);
        w.ImportIt();
        Assert.Equal(Bytes(1), File.ReadAllBytes(Path.Combine(session.ProjectRoot, first)));
        Assert.False(File.Exists(Path.Combine(session.ProjectRoot, "takes", "elsewhere.wav")));
        Assert.False(File.Exists(Path.Combine(session.ProjectRoot, "takes", "stale.wav")));
    });

    // the box has the keyboard focus for real when the plan is replaced: taking it out of the window is a loss of focus
    [Fact]
    public Task A_box_that_has_the_focus_when_its_plan_is_replaced_changes_nothing() => InWindowAsync((w, _) =>
    {
        w.Leave("takes/elsewhere.wav");
        w.Check();
        TextBox box = w.Place;
        box.Focus();
        System.Windows.Input.Keyboard.Focus(box);
        Of<TextBox>(w.Window, "songName").Text = "other.amplet";   // a choice elsewhere, with the keys: the focus is asked back below
        box.Focus();
        w.Check();
        Assert.Equal(["takes/elsewhere.wav"], w.Changed.Values);
        Assert.True(w.Import.IsEnabled);
        Assert.Equal("takes/elsewhere.wav", w.Place.Text);
    });

    [Fact]
    public Task A_row_changes_nothing_after_the_window_is_closed() => InWindowAsync((w, _) =>
    {
        TextBox box = w.Place;
        w.Window.Close();
        box.Text = "takes/stale.wav";
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Empty(w.Changed);
    });

    private sealed class Places(TxImportWindow window)
    {
        public TxImportWindow Window => window;

        public Button Import { get; } = Of<Button>(window, "import");

        public Dictionary<string, string> Changed { get; } = Of<Dictionary<string, string>>(window, "overrides");

        // the box of the first file, of the plan that is shown now
        public TextBox Place => Find<TextBox>(window).First(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Where to extract ", StringComparison.Ordinal));

        public void Leave(string text)
        {
            TextBox box = Place;
            box.Text = text;
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        }

        public void Check(bool ready = true)
        {
            Press(Of<Button>(window, "check"));
            Wait(ready);
        }

        public void Wait(bool ready = true)
        {
            Button check = Of<Button>(window, "check");
            TxImportWindowTests.Wait(() => check.IsEnabled && (Import.IsEnabled || !ready));
        }

        public void ImportIt()
        {
            TextBlock status = Of<TextBlock>(window, "status");
            Press(Import);
            TxImportWindowTests.Wait(() => status.Text.StartsWith("Imported into", StringComparison.Ordinal));
        }
    }

    private static async Task InWindowAsync(Action<Places, StudioSession> body, Action<string>? before = null)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tximport-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            before?.Invoke(session.ProjectRoot);
            string package = Package(folder);
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                TxImportWindow window = new(session, package, _ => { }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
                window.Show();
                try
                {
                    Places places = new(window);
                    Wait(() => Of<Button>(window, "check").IsEnabled && places.Import.IsEnabled);
                    body(places, session);
                }
                finally
                {
                    window.Close();
                }
            });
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
