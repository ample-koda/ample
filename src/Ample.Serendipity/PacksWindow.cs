using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Audio.IO;
using Ample.Engine.Library;

namespace Ample.Serendipity;

/// <summary>
/// M8: Tools &gt; Get sound packs: the pack folders and the SoundFont, and a way to point the Studio at an existing audio-packs folder (it is never copied or changed). Below them the packs
/// of AMPLE's own list (issue 60), each with its size and licence before anything is fetched. Fetching is the one download of the program (<see cref="PackDownloads"/>), the same as on
/// the Studio page and of <c>ample packs install</c>; this window only shows it.
/// </summary>
public sealed class PacksWindow : Window
{
    private readonly StackPanel list = new() { Margin = new Thickness(12) };
    private readonly StackPanel offers = new() { Margin = new Thickness(12, 0, 12, 12) };
    private readonly List<Button> gets = [];
    private readonly string projectRoot;
    private readonly IReadOnlyList<PackNeed> needed;
    private readonly Func<IReadOnlyList<PackOffer>> offered;
    private readonly PackFetch fetch;
    private readonly Button install = new() { Content = "Install the General MIDI SoundFont", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 10, 0, 0) };
    private readonly Button stop = new() { Content = "Stop", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 10, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Controls.PathTextBlock progress = new() { Margin = new Thickness(12, 6, 12, 0), TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource? running;

    /// <summary>The packs of this computer were looked at again: one came, or another folder was chosen.</summary>
    internal event Action? PacksRead;

    /// <summary>Fetches one pack: its name, the AMPLE home, what is told of the progress, and the cancellation. Why it was not installed, or null.</summary>
    internal delegate Task<string?> PackFetch(string pack, string home, Action<int, string> progress, CancellationToken token);

    /// <summary>Initializes a new instance of the <see cref="PacksWindow"/> class.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="needed">The packs the open song misses: they come first.</param>
    /// <param name="offered">What the list holds, or null for the list of the program (a test gives its own).</param>
    /// <param name="fetch">What fetches a pack, or null for the download of the program (a test gives its own: no test uses the network).</param>
    internal PacksWindow(string projectRoot, IReadOnlyList<PackNeed>? needed = null, Func<IReadOnlyList<PackOffer>>? offered = null, PackFetch? fetch = null)
    {
        this.projectRoot = projectRoot;
        this.needed = needed ?? [];
        this.offered = offered ?? (() => PackDownloads.List(AmpleHome.DefaultPath(), StudioSession.FindAmpleRoot(), projectRoot));
        this.fetch = fetch ?? PackDownloads.InstallAsync;
        Title = "Sound packs";
        Width = 700;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        Button choose = new() { Content = "Use another packs folder…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(12, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        choose.Click += (_, _) => Choose();
        install.ToolTip = "Fetches MuseScore General (MIT, about 200 MB) into your AMPLE packs folder and checks its SHA-256; an existing file is verified and kept";
        install.Click += (_, _) => _ = InstallAsync();   // fire-and-forget-ok: InstallAsync catches what a download can throw and says it
        stop.Click += (_, _) => running?.Cancel();
        AutomationProperties.SetName(stop, "Stop the download");
        AutomationProperties.SetLiveSetting(progress, AutomationLiveSetting.Polite);
        progress.Text = (this.needed.Any(n => n.Id == PackNeeds.SoundFont) ? "This song plays the General MIDI SoundFont. It" : "The General MIDI SoundFont")
            + " is MuseScore General (MIT licence, about 200 MB).";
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
        StackPanel all = new() { Children = { list, offers } };
        root.Children.Add(new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        System.Windows.Automation.AutomationProperties.SetName(this, "Sound packs");
        Refresh();
    }

    /// <summary>Gets the number of lines shown.</summary>
    public int Rows => list.Children.Count;

    internal void Refresh()
    {
        PacksRead?.Invoke();
        list.Children.Clear();
        foreach (DoctorCheck c in PackReport.Here(projectRoot))
        {
            string mark = c.State == DoctorState.Ok ? "✔  " : "⚠  ";
            list.Children.Add(new TextBlock { Text = mark + c.Name + ": " + c.Detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
            if (c.Hint.Length > 0) list.Children.Add(new TextBlock { Text = c.Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 0, 0, 8), Opacity = 0.8 });
        }

        ShowOffers();
    }

    /// <summary>The packs of the list, the ones the song misses first.</summary>
    private void ShowOffers()
    {
        offers.Children.Clear();
        gets.Clear();
        IReadOnlyList<PackOffer> packs = offered();
        if (packs.Count == 0 && needed.All(n => n.Known)) return;
        offers.Children.Add(new TextBlock { Text = "Packs AMPLE can fetch", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });
        foreach (PackNeed unknown in needed.Where(n => !n.Known))
        {
            offers.Children.Add(new TextBlock
            {
                Text = $"{unknown.Id}: this song plays it, and it is not on AMPLE's own list. Use another packs folder that has it.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
            });
        }

        foreach (PackOffer pack in packs.OrderByDescending(p => Needs(p.Id))) offers.Children.Add(Row(pack));   // a stable sort: the list keeps its order
    }

    private bool Needs(string id) => needed.Any(n => n.Id == id);

    private DockPanel Row(PackOffer pack)
    {
        DockPanel row = new() { Margin = new Thickness(0, 0, 0, 8) };
        bool offer = !pack.Here || pack.Outdated;
        if (offer)
        {
            Button get = new() { Content = pack.Outdated ? "Update" : "Get", MinWidth = 70, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(12, 0, 0, 0) };
            get.VerticalAlignment = VerticalAlignment.Top;
            get.IsEnabled = running is null;
            AutomationProperties.SetName(get, (pack.Outdated ? "Update " : "Get ") + pack.Title);
            get.Click += (_, _) => _ = GetAsync(pack);   // fire-and-forget-ok: GetAsync catches what a download can throw and says it
            gets.Add(get);
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get);
        }

        StackPanel text = new();
        string state = pack.Outdated ? ", a newer one is on the list" : pack.Here ? ", on this computer" : string.Empty;
        text.Children.Add(new TextBlock { Text = $"{(offer ? string.Empty : "✔  ")}{pack.Title} ({Size(pack.Bytes)}{state})", TextWrapping = TextWrapping.Wrap });
        if (Needs(pack.Id) && !pack.Here) text.Children.Add(new TextBlock { Text = "This song plays it.", FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = LicenceLine(pack), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        row.Children.Add(text);
        return row;
    }

    /// <summary>The licence of a pack in one line, shown before it is fetched.</summary>
    /// <param name="pack">The pack.</param>
    /// <returns>The line.</returns>
    internal static string LicenceLine(PackOffer pack) =>
        $"Licence: {pack.LicenseLabel}. {pack.License.TrimEnd('.')}{(pack.Author.Length > 0 ? "; by " + pack.Author : string.Empty)}."
        + (pack.CreditRequired ? " A song made with it credits the author." : string.Empty);

    private static string Size(long bytes) => bytes < 1024 * 1024 ? "less than 1 MB" : $"{Math.Round(bytes / 1048576.0):0} MB";

    /// <summary>Fetches one pack of the list, with progress and Stop. One download runs at a time.</summary>
    /// <param name="pack">The pack.</param>
    internal async Task GetAsync(PackOffer pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (running is not null) return;
        using CancellationTokenSource cts = new();
        Busy(cts);
        progress.Text = "Starting…";
        string said;
        try
        {
            string home = AmpleHome.DefaultPath();
            string? problem = await Task.Run(() => fetch(pack.Id, home, Tell, cts.Token), cts.Token);
            said = problem is null ? $"{pack.Title} is installed and checked. Build the song again to hear it." : $"{pack.Title} is not installed: {problem}";
        }
        catch (OperationCanceledException)
        {
            said = "Stopped; nothing half-done was kept.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException)
        {
            said = $"{pack.Title} is not installed: {ex.Message}";
        }
        finally
        {
            Busy(null);
        }

        Refresh();
        // after what was still under way to the window: a last step of the download must not write over how it ended
        await Dispatcher.InvokeAsync(() => progress.Text = said);
    }

    private void Tell(int percent, string text) => Dispatcher.BeginInvoke(() => progress.Text = percent >= 0 ? $"{text} ({percent} %)" : text);

    private void Busy(CancellationTokenSource? cts)
    {
        running = cts;
        install.IsEnabled = cts is null;
        foreach (Button get in gets) get.IsEnabled = cts is null;
        stop.Visibility = cts is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Gets what the window says about the download.</summary>
    internal string Said => progress.Text;

    /// <summary>Gets the packs that can be fetched now, by the name of their button.</summary>
    internal IReadOnlyList<string> Gets => [.. gets.Select(g => AutomationProperties.GetName(g))];

    // M8: the same install as `ample packs install soundfont` (one function, Ample.Engine.Library.PackInstall), off the window's thread, with progress and Stop
    private async Task InstallAsync()
    {
        if (running is not null) return;
        using CancellationTokenSource cts = new();
        Busy(cts);
        progress.Text = "Starting…";
        StringWriter log = new();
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
            Busy(null);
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
        AmpleHome.UpdateSettings(home, now => now with { PacksFolder = Path.GetFullPath(dialog.FolderName) });
        Refresh();
    }
}
