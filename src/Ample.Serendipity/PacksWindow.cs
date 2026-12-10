using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>M8: what the sound packs look like on this machine (no window): the folders in lookup order and whether the General MIDI SoundFont is found.</summary>
public static class PackReport
{
    /// <summary>The SoundFont that instruments need, as a path below a pack folder.</summary>
    public const string SoundFont = "licensed/musescore-general/MuseScore_General.sf2";

    /// <summary>The command that installs it.</summary>
    public const string InstallCommand = "ample packs install soundfont";

    /// <summary>Describes the pack folders and the SoundFont.</summary>
    /// <param name="folders">The folders in lookup order.</param>
    /// <param name="exists">Whether a folder exists.</param>
    /// <param name="soundFontPath">Where the SoundFont was found, or null.</param>
    /// <returns>The check of the SoundFont, then one line per folder.</returns>
    public static IReadOnlyList<DoctorCheck> Checks(IReadOnlyList<string> folders, Func<string, bool> exists, string? soundFontPath)
    {
        string hint = "Install it in Tools > Sound packs (Install the General MIDI SoundFont) or with: " + InstallCommand + ", or point the Studio at an existing audio-packs folder there.";
        List<DoctorCheck> checks =
        [
            soundFontPath is not null
                ? new DoctorCheck("SoundFont (General MIDI)", DoctorState.Ok, soundFontPath, string.Empty)
                : new DoctorCheck("SoundFont (General MIDI)", DoctorState.Warn, "not found in any pack folder", hint),
        ];
        checks.AddRange(folders.Select(f => new DoctorCheck(
            "Pack folder",
            DoctorState.Ok,
            exists(f) ? f : f + " (does not exist yet; it is only looked in when it does)",
            string.Empty)));
        return checks;
    }

    /// <summary>Reads the machine.</summary>
    /// <param name="projectRoot">The project folder (a pack folder may sit above it).</param>
    /// <param name="deep">Also open the SoundFont and look through the pack folders for damaged ones (the Doctor; slow, never on the window's thread).</param>
    /// <returns>The checks.</returns>
    public static IReadOnlyList<DoctorCheck> Here(string projectRoot, bool deep = false)
    {
        string home = AmpleHome.DefaultPath();
        IReadOnlyList<string> folders = AmpleHome.PackFolders(home, null, projectRoot);
        PackLookup found = AmpleHome.LookupPackFile(home, null, projectRoot, SoundFont);
        IReadOnlyList<DoctorCheck> checks = Checks(folders, Directory.Exists, found.Path);
        if (!deep) return checks;
        string? problem = found.Path is { } path ? DoctorPacks.SoundFontProblem(path) : null;
        return [DoctorPacks.SoundFont(checks[0], problem), .. checks.Skip(1), .. DoctorPacks.Scan(folders, DoctorPacks.SoundFontProblem)];
    }
}

/// <summary>M8: Tools &gt; Sound packs: the pack folders and the SoundFont, and a way to point the Studio at an existing audio-packs folder (it is never copied or changed).</summary>
public sealed class PacksWindow : Window
{
    private readonly StackPanel list = new() { Margin = new Thickness(12) };
    private readonly string projectRoot;
    private readonly Button install = new() { Content = "Install the General MIDI SoundFont", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 10, 0, 0) };
    private readonly Button stop = new() { Content = "Stop", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 10, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock progress = new() { Margin = new Thickness(12, 6, 12, 0), TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource? running;

    internal PacksWindow(string projectRoot)
    {
        this.projectRoot = projectRoot;
        Title = "Sound packs";
        Width = 700;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        Button choose = new() { Content = "Use another packs folder…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(12, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        choose.Click += (_, _) => Choose();
        install.ToolTip = "Fetches MuseScore General (MIT, about 200 MB) into your AMPLE packs folder and checks its SHA-256; an existing file is verified and kept";
        install.Click += (_, _) => _ = InstallAsync();
        stop.Click += (_, _) => running?.Cancel();
        System.Windows.Automation.AutomationProperties.SetName(install, "Install the General MIDI SoundFont");
        progress.SetResourceReference(ForegroundProperty, "Text");
        Closed += (_, _) => running?.Cancel();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 0) };
        buttons.Children.Add(choose);
        buttons.Children.Add(install);
        buttons.Children.Add(stop);
        DockPanel root = new();
        DockPanel.SetDock(buttons, Dock.Top);
        root.Children.Add(buttons);
        DockPanel.SetDock(progress, Dock.Top);
        root.Children.Add(progress);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        System.Windows.Automation.AutomationProperties.SetName(this, "Sound packs");
        Refresh();
    }

    /// <summary>Gets the number of lines shown.</summary>
    public int Rows => list.Children.Count;

    internal void Refresh()
    {
        list.Children.Clear();
        foreach (DoctorCheck c in PackReport.Here(projectRoot))
        {
            string mark = c.State == DoctorState.Ok ? "✔  " : "⚠  ";
            list.Children.Add(new TextBlock { Text = mark + c.Name + ": " + c.Detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
            if (c.Hint.Length > 0) list.Children.Add(new TextBlock { Text = c.Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 0, 0, 8), Opacity = 0.8 });
        }
    }

    // M8: the same install as `ample packs install soundfont` (one function, Ample.Engine.Library.PackInstall), off the window's thread, with progress and Stop
    private async Task InstallAsync()
    {
        if (running is not null) return;
        using CancellationTokenSource cts = new();
        running = cts;
        install.IsEnabled = false;
        stop.Visibility = Visibility.Visible;
        progress.Text = "Starting…";
        StringWriter log = new();
        void Tell(int percent, string text) => Dispatcher.BeginInvoke(() => progress.Text = percent >= 0 ? $"{text} ({percent} %)" : text);
        int result;
        try
        {
            string home = AmpleHome.DefaultPath();
            result = await Task.Run(() => Ample.Engine.Library.PackInstall.SoundFontAsync(log, home, null, cts.Token, Tell), cts.Token);
        }
        catch (OperationCanceledException)
        {
            result = -1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            log.WriteLine(ex.Message);
            result = 1;
        }
        finally
        {
            running = null;
            install.IsEnabled = true;
            stop.Visibility = Visibility.Collapsed;
        }

        string last = log.ToString().Trim().Split('\n').LastOrDefault()?.Trim() ?? string.Empty;
        progress.Text = result switch
        {
            0 => "The SoundFont is installed and checked. " + last,
            -1 => "Stopped; nothing half-done was kept.",
            _ => "Not installed: " + last,
        };
        Refresh();
    }

    // the folder is written into the user settings of AMPLE (PacksFolder): every project then looks in it too, as `ample` does; nothing is copied
    private void Choose()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose an existing audio-packs folder" };
        if (dialog.ShowDialog(this) != true || !Directory.Exists(dialog.FolderName)) return;
        string home = AmpleHome.DefaultPath();
        AmpleSettings now = AmpleHome.ReadSettings(home);
        AmpleHome.WriteSettings(home, now with { PacksFolder = Path.GetFullPath(dialog.FolderName) });
        Refresh();
    }
}
