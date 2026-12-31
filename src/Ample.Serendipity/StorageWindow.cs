using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Core.Abstractions;
using Ample.Storage.Disks;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>One row of the storage summary.</summary>
/// <param name="Label">What it is.</param>
/// <param name="Value">The number, as people read it.</param>
/// <param name="Indent">True for a detail of the row above.</param>
public sealed record StorageRow(string Label, string Value, bool Indent = false);

/// <summary>M5: the lines of the storage window (no window): what is used, what could be given back, and what a clean-up would do.</summary>
public static class StorageReport
{
    /// <summary>Writes the overview and the dry run as lines of text.</summary>
    /// <param name="o">The overview.</param>
    /// <param name="plan">The dry run of a clean-up.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Lines(StorageOverview o, StorageCleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(plan);
        List<string> lines =
        [
            $"Takes: {o.Takes}, using {ReduxCleanup.Size(o.DataBytes)} of take data",
            $"Protected (a clean-up never touches it): {ReduxCleanup.Size(o.ProtectedBytes)}",
            $"Could be given back: {ReduxCleanup.Size(o.ReclaimableBytes)}",
            $"Assistant copies: {ReduxCleanup.Size(o.AiBytes)}; temporary files: {ReduxCleanup.Size(o.TmpBytes)}; history: {ReduxCleanup.Size(o.HistoryBytes)}",
            $"Disk {DriveName(o)}: {ReduxCleanup.Size(o.FreeBytes)} free of {ReduxCleanup.Size(o.TotalBytes)}" + (o.LowDisk ? " (low)" : string.Empty),
        ];
        if (o.OverLimit) lines.Add($"The takes are over the soft limit of {o.SoftLimitGb:0.#} GB: consider a clean-up.");
        lines.Add(plan.TakeIds.Count == 0 && plan.TempBytes == 0
            ? "A clean-up would remove nothing."
            : $"A clean-up would remove {plan.TakeIds.Count} take(s) and free {ReduxCleanup.Size(plan.Bytes + plan.TempBytes)}.");
        lines.AddRange(plan.ByReason.Select(r => $"    {r.Name}: {r.Takes} take(s), {ReduxCleanup.Size(r.Bytes)}"));
        return lines;
    }

    /// <summary>The drive the free space is read from (the drive of the take data), or "of the take data" when the folder has no drive letter.</summary>
    /// <param name="o">The overview.</param>
    /// <returns>The name, such as "F:".</returns>
    public static string DriveName(StorageOverview o)
    {
        ArgumentNullException.ThrowIfNull(o);
        string root = Path.GetPathRoot(o.DataFolder) ?? string.Empty;
        return root.Length >= 2 && root[1] == ':' ? root[..2] : "of the take data";
    }

    /// <summary>The overview as label and value rows (the numbers of the storage window), the clean-up preview by reason last.</summary>
    /// <param name="o">The overview.</param>
    /// <param name="plan">The dry run of a clean-up.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<StorageRow> Rows(StorageOverview o, StorageCleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(plan);
        List<StorageRow> rows =
        [
            new("Takes", o.Takes.ToString(CultureInfo.InvariantCulture)),
            new("Take data", ReduxCleanup.Size(o.DataBytes)),
            new("Protected", ReduxCleanup.Size(o.ProtectedBytes)),
            new("Could be given back", ReduxCleanup.Size(o.ReclaimableBytes)),
            new("Assistant copies", ReduxCleanup.Size(o.AiBytes)),
            new("Temporary files", ReduxCleanup.Size(o.TmpBytes)),
            new("History", ReduxCleanup.Size(o.HistoryBytes)),
            new($"Free on {DriveName(o)}", $"{ReduxCleanup.Size(o.FreeBytes)} of {ReduxCleanup.Size(o.TotalBytes)}"),
        ];
        rows.Add(new("A clean-up frees", plan.TakeIds.Count == 0 && plan.TempBytes == 0 ? "nothing" : ReduxCleanup.Size(plan.Bytes + plan.TempBytes)));
        rows.AddRange(plan.ByReason.Select(r => new StorageRow($"{r.Name}: {r.Takes} take(s)", ReduxCleanup.Size(r.Bytes), true)));
        return rows;
    }

    /// <summary>The warnings of the overview, one line each (empty when there is none).</summary>
    /// <param name="o">The overview.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Warnings(StorageOverview o)
    {
        ArgumentNullException.ThrowIfNull(o);
        List<string> lines = [];
        if (o.OverLimit) lines.Add($"The takes are over the soft limit of {o.SoftLimitGb:0.#} GB.");
        if (o.LowDisk) lines.Add($"Less than 5 GB free on {DriveName(o)}.");
        return lines;
    }

    /// <summary>The table per block: takes, bytes, protected and reclaimable bytes, the biggest block first (then by name).</summary>
    /// <param name="takes">The classified takes of the takebank.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<StorageBlockRow> ByBlock(IEnumerable<StorageTake> takes)
    {
        ArgumentNullException.ThrowIfNull(takes);
        Dictionary<string, (int Takes, long Bytes, long Protected)> rows = new(StringComparer.Ordinal);
        foreach (StorageTake t in takes)
        {
            string block = string.IsNullOrEmpty(t.Block) ? "(no block)" : t.Block;
            (int n, long bytes, long kept) = rows.GetValueOrDefault(block);
            long size = Math.Max(0, t.Bytes);
            rows[block] = (n + 1, bytes + size, kept + (t.Protected ? size : 0));
        }

        return
        [
            .. rows.Select(r => new StorageBlockRow(r.Key, r.Value.Takes, r.Value.Bytes, r.Value.Protected, r.Value.Bytes - r.Value.Protected))
                .OrderByDescending(r => r.Bytes).ThenBy(r => r.Block, StringComparer.Ordinal),
        ];
    }

    /// <summary>The choices of "Protect takes of the last": minutes, plus the value in the file when it is another one.</summary>
    /// <param name="current">The KeepMinutes of the project.</param>
    /// <returns>The choices, ascending.</returns>
    public static IReadOnlyList<int> KeepChoices(int current) => [.. new[] { 0, 15, 60, 240, current }.Distinct().Order()];

    /// <summary>The text of one choice.</summary>
    /// <param name="minutes">The minutes.</param>
    /// <returns>For example "15 min".</returns>
    public static string KeepLabel(int minutes) => minutes.ToString(CultureInfo.InvariantCulture) + " min";

    /// <summary>Saves the protection time in .ample/storage.json; the other options stay.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="minutes">The minutes.</param>
    public static void SaveKeepMinutes(string projectRoot, int minutes) =>
        (StorageSettings.LoadForChange(projectRoot) with { KeepMinutes = Math.Clamp(minutes, 0, 100_000) }).Save(projectRoot);

    /// <summary>The folder new take data goes to: the data path of the project, else <c>.ample/data</c>.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string TakeFolder(string projectRoot) =>
        StorageSettings.Load(projectRoot).DataPath is { Length: > 0 } p ? Path.GetFullPath(p) : Path.Combine(projectRoot, ".ample", "data");

    /// <summary>The disk of the take folder, said for the person (its key and kind), and the entry the writers are set on: a folder entry that holds it, else the disk.</summary>
    /// <param name="folder">The take folder.</param>
    /// <param name="writers">The person's writers per disk.</param>
    /// <param name="disk">The disk of a folder (a seam for tests).</param>
    /// <returns>The text, the entry and the writers it has now.</returns>
    public static (string Text, string Entry, int Writers) DiskLine(string folder, DiskWriters writers, Func<string, DiskInfo>? disk = null)
    {
        ArgumentNullException.ThrowIfNull(writers);
        DiskInfo info = (disk ?? DiskIdentity.Of)(folder);
        (string lane, int count) = writers.LaneOf(folder, disk);
        string kind = info.Kind == DiskKind.Unknown ? "kind unknown" : info.Kind.ToString().ToUpperInvariant();
        string entry = lane.StartsWith("folder:", StringComparison.Ordinal) ? lane["folder:".Length..] : info.Key;
        string text = entry == info.Key ? $"{info.Key}, {kind}" + (info.Sure ? string.Empty : ", may share a disk") : $"set for {entry}";
        return (text, entry, count);
    }

    /// <summary>The line about the extra take folders (plan D step 8), or null when there are none.</summary>
    /// <param name="roots">The extra folders of the project.</param>
    /// <param name="reachable">Whether a folder is there (a seam for tests).</param>
    /// <returns>For example "Extra take folders: D:\cache (cap 50 GB), E:\more (not reachable)".</returns>
    public static string? ExtraRootsLine(IReadOnlyList<DataRoot> roots, Func<string, bool>? reachable = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (roots.Count == 0) return null;
        Func<string, bool> there = reachable ?? Directory.Exists;
        IEnumerable<string> parts = roots.Select(r => r.Path + (!there(r.Path) ? " (not reachable)"
            : r.CapGb > 0 ? " (cap " + r.CapGb.ToString(CultureInfo.InvariantCulture) + " GB)" : string.Empty));
        return "Extra take folders: " + string.Join(", ", parts);
    }

    /// <summary>Says why a folder cannot take the take data, or null when it can (an empty target moves the data back into the project).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="target">The folder the person chose, or null or empty for the project's own folder.</param>
    /// <returns>The reason, or null.</returns>
    public static string? MoveTargetError(string projectRoot, string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        if (!Path.IsPathFullyQualified(target)) return "Give the whole path of the folder.";
        string relative = Path.GetRelativePath(Path.GetFullPath(projectRoot), Path.GetFullPath(target));
        bool inside = !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return inside ? "Take data that leaves .ample/data goes to a folder outside the project (leave it empty to move it back)." : null;
    }
}

/// <summary>
/// M5: Project &gt; Project storage: what the takebank uses, a table per block, what a clean-up would free (the dry run), and Clean up now with progress and Stop (the
/// takes are made again by the next build); Compress (lossless, the dry run says how many plain takes) and Move take data to another folder or back.
/// </summary>
public sealed class StorageWindow : Window
{
    private readonly StudioSession session;
    private readonly Action stopPlayback;
    private readonly Grid list = new() { Margin = new Thickness(12, 4, 12, 8), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 380 };
    private readonly StackPanel warnings = new() { Margin = new Thickness(12, 0, 12, 8) };
    private readonly Button clean = new() { Content = "Clean up now…", Padding = new Thickness(12, 3, 12, 3), IsEnabled = false };
    private readonly Button stop = new() { Content = "Stop", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ProgressBar bar = new() { Height = 6, Minimum = 0, Maximum = 1, Margin = new Thickness(12, 0, 12, 8), Visibility = Visibility.Collapsed };
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(12, 0, 12, 8), TextWrapping = TextWrapping.Wrap };
    private readonly Button compress = new() { Content = "Compress takes…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly Button move = new() { Content = "Move take data…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button folders = new() { Content = "Folders…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
    private readonly ListView blocks = new() { Margin = new Thickness(12, 0, 12, 8) };
    private readonly ComboBox keepBox = new() { MinWidth = 90, Padding = new Thickness(6, 2, 6, 2) };
    private readonly ComboBox writersBox = new() { MinWidth = 50, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock diskText = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly TextBlock extraText = new() { Margin = new Thickness(12, 0, 12, 4), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private string? writersEntry;
    private bool keepLoading;
    private StorageDetails? details;
    private StorageCleanPlan? plan;
    private CancellationTokenSource? running;

    internal StorageWindow(StudioSession session, Action stopPlayback)
    {
        this.session = session;
        this.stopPlayback = stopPlayback;
        Title = "Project storage";
        Width = 720;
        Height = 640;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 8) };
        buttons.Children.Add(clean);
        buttons.Children.Add(compress);
        buttons.Children.Add(move);
        folders.ToolTip = "The folders outside the project that it names, and what you decided about them on this computer";
        folders.Visibility = StorageFolders.List(session.ProjectRoot).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        folders.Click += async (_, _) => { if (StorageFoldersWindow.Ask(this, session.ProjectRoot, pendingOnly: false)) await ReadAsync(); };
        buttons.Children.Add(folders);
        buttons.Children.Add(stop);
        StackPanel keep = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 4) };
        keep.Children.Add(new TextBlock { Text = "Protect takes of the last", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        keep.Children.Add(keepBox);
        System.Windows.Automation.AutomationProperties.SetName(keepBox, "Protect takes of the last");
        keepBox.SelectionChanged += async (_, _) => await KeepChangedAsync();
        StackPanel disk = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 4) };
        disk.Children.Add(new TextBlock { Text = "Writers at once on the take disk", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        disk.Children.Add(writersBox);
        disk.Children.Add(diskText);
        writersBox.ItemsSource = Enumerable.Range(1, DiskWriters.Max).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToList();
        System.Windows.Automation.AutomationProperties.SetName(writersBox, "Writers at once on the take disk");
        writersBox.SelectionChanged += (_, _) => WritersChanged();
        compress.Click += async (_, _) => await CompressAsync();
        move.Click += async (_, _) => await MoveAsync();
        GridView columns = new();
        (string Head, string Path, bool Number, double Width)[] shown =
        [
            ("Block", "Block", false, 220),
            ("Takes", "Takes", true, 80),
            ("Size", "Size", true, 110),
            ("Protected", "Protected", true, 110),
            ("Could be freed", "Reclaimable", true, 130),
        ];
        foreach ((string head, string path, bool number, double width) in shown)
        {
            GridViewColumn column = new() { Header = head, Width = width };
            if (number)
            {
                FrameworkElementFactory cell = new(typeof(TextBlock));
                cell.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(path));
                cell.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
                cell.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
                column.CellTemplate = new DataTemplate { VisualTree = cell };
                Style header = new(typeof(GridViewColumnHeader), (Style)Application.Current.FindResource(typeof(GridViewColumnHeader)));
                header.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
                column.HeaderContainerStyle = header;
            }
            else
            {
                column.DisplayMemberBinding = new System.Windows.Data.Binding(path);
            }

            columns.Columns.Add(column);
        }

        blocks.View = columns;
        System.Windows.Automation.AutomationProperties.SetName(blocks, "Storage per block");
        clean.Click += async (_, _) => await CleanAsync();
        stop.Click += (_, _) => running?.Cancel();
        DockPanel root = new();
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(buttons);
        DockPanel.SetDock(keep, Dock.Top);
        root.Children.Add(keep);
        DockPanel.SetDock(disk, Dock.Top);
        root.Children.Add(disk);
        DockPanel.SetDock(extraText, Dock.Top);
        root.Children.Add(extraText);
        root.Children.Add(status);
        root.Children.Add(bar);
        DockPanel.SetDock(list, Dock.Top);
        DockPanel.SetDock(warnings, Dock.Top);
        root.Children.Add(list);
        root.Children.Add(warnings);
        root.Children.Add(blocks);   // the last child takes the rest of the window
        Content = root;
        System.Windows.Automation.AutomationProperties.SetName(this, "Project storage");
        Loaded += async (_, _) => await ReadAsync();
        Closed += (_, _) => running?.Cancel();
    }

    internal void Load((StorageOverview Overview, StorageCleanPlan Plan) read)
    {
        plan = read.Plan;
        status.Text = string.Empty;
        FillSummary(read.Overview, read.Plan);
        clean.IsEnabled = read.Plan.TakeIds.Count > 0 || read.Plan.TempBytes > 0;
    }

    private void FillSummary(StorageOverview overview, StorageCleanPlan cleanPlan)
    {
        list.Children.Clear();
        list.RowDefinitions.Clear();
        list.ColumnDefinitions.Clear();
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 140 });
        int row = 0;
        foreach (StorageRow r in StorageReport.Rows(overview, cleanPlan))
        {
            list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock label = new() { Text = r.Label, Margin = new Thickness(r.Indent ? 16 : 0, 1, 12, 1), TextWrapping = TextWrapping.Wrap };
            TextBlock value = new() { Text = r.Value, Margin = new Thickness(0, 1, 0, 1), TextAlignment = TextAlignment.Right, HorizontalAlignment = HorizontalAlignment.Right };
            if (r.Indent) { label.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); value.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); }
            Grid.SetRow(label, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            list.Children.Add(label);
            list.Children.Add(value);
            row++;
        }

        warnings.Children.Clear();
        foreach (string line in StorageReport.Warnings(overview))
        {
            TextBlock warning = new() { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
            warning.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            warnings.Children.Add(warning);
        }
    }

    private void ShowKeep()
    {
        int current = StorageSettings.Load(session.ProjectRoot).KeepMinutes;
        keepLoading = true;
        try
        {
            keepBox.ItemsSource = StorageReport.KeepChoices(current).Select(StorageReport.KeepLabel).ToList();
            keepBox.SelectedItem = StorageReport.KeepLabel(current);
        }
        finally
        {
            keepLoading = false;
        }
    }

    private void ShowWriters()
    {
        (string text, string entry, int count) = StorageReport.DiskLine(StorageReport.TakeFolder(session.ProjectRoot), DiskWriters.Load(Ample.Storage.Library.Library.DefaultHome()));
        keepLoading = true;
        try
        {
            writersEntry = entry;
            writersBox.SelectedItem = count.ToString(CultureInfo.InvariantCulture);
            diskText.Text = UserFolderText.InText(text);
            string? extras = StorageReport.ExtraRootsLine(StorageSettings.Load(session.ProjectRoot).ExtraRoots);
            extraText.Text = extras ?? string.Empty;
            extraText.Visibility = extras is null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            keepLoading = false;
        }
    }

    private void WritersChanged()
    {
        if (keepLoading || writersEntry is null || writersBox.SelectedItem is not string text
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count)) return;
        try
        {
            string home = Ample.Storage.Library.Library.DefaultHome();
            DiskWriters.Load(home).With(writersEntry, count).Save(home);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = "The setting could not be saved: " + ex.Message;
            ShowWriters();
        }
    }

    private async Task KeepChangedAsync()
    {
        if (keepLoading || keepBox.SelectedItem is not string text || !int.TryParse(text.Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)) return;
        try
        {
            StorageReport.SaveKeepMinutes(session.ProjectRoot, minutes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            status.Text = "The setting could not be saved: " + ex.Message;
            return;
        }

        await ReadAsync();
    }

    private async Task ReadAsync()
    {
        ShowKeep();
        ShowWriters();
        status.Text = "Reading the takebank…";
        try
        {
            Load(await session.StorageOverviewAsync(CancellationToken.None));
            ShowDetails(await session.StorageDetailsAsync(CancellationToken.None));
            status.Text = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = "The storage could not be read: " + ex.Message;
        }
    }

    internal void ShowDetails(StorageDetails read)
    {
        details = read;
        blocks.ItemsSource = read.Blocks.Select(b => new
        {
            b.Block,
            Takes = b.Takes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Size = ReduxCleanup.Size(b.Bytes),
            Protected = ReduxCleanup.Size(b.ProtectedBytes),
            Reclaimable = ReduxCleanup.Size(b.Reclaimable),
        }).ToList();
        compress.IsEnabled = read.PlainTakes > 0;
        compress.ToolTip = read.PlainTakes == 0 ? "Every take is already compressed." : $"{read.PlainTakes} plain WAV take(s), {ReduxCleanup.Size(read.PlainBytes)}";
        move.ToolTip = "The take data is in " + UserFolderText.Shown(read.DataFolder);
    }

    private async Task CompressAsync()
    {
        if (details is not { PlainTakes: > 0 } d) return;
        string message = $"{d.PlainTakes} take(s) are plain WAV ({ReduxCleanup.Size(d.PlainBytes)}). They are compressed losslessly in place; "
            + "the takes and their ids stay the same. No build runs meanwhile, and Stop keeps what was done.";
        if (ChoiceDialog.Ask(this, "Compress the takes", message, ["Compress " + d.PlainTakes + " take(s)", "Cancel"]) != 0) return;
        await RunAsync(token => session.CompressTakesAsync(Progress(), token), p => $"Compressed {p.Done} take(s).");
    }

    private async Task MoveAsync()
    {
        if (details is not { } d) return;
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose the folder for the take data (Cancel to move it back into the project)" };
        string? target = dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        if (StorageReport.MoveTargetError(session.ProjectRoot, target) is { } error) { status.Text = error; return; }
        string to = target ?? "the project (.ample/data)";
        string message = $"The take data moves from {d.DataFolder} to {to}. Each file is removed from the old place only after its copy is checked; "
            + "new takes go to the new place at once. A stopped move continues when it is run again.";
        if (ChoiceDialog.Ask(this, "Move the take data", message, ["Move to " + to, "Cancel"]) != 0) return;
        await RunAsync(token => session.MoveTakeDataAsync(target, Progress(), token), p => $"Moved {p.Done} file(s), {ReduxCleanup.Size(p.Bytes)}.");
    }

    private Progress<StorageProgress> Progress() => new(p => bar.Value = p.Total == 0 ? 0 : (double)p.Done / p.Total);

    // a long change of the store: off the window's thread, with progress and Stop, and the overview read again at the end
    private async Task RunAsync(Func<CancellationToken, Task<StorageProgress>> work, Func<StorageProgress, string> done)
    {
        stopPlayback();
        running = new CancellationTokenSource();
        clean.IsEnabled = compress.IsEnabled = move.IsEnabled = false;
        stop.Visibility = Visibility.Visible;
        bar.Visibility = Visibility.Visible;
        string result;
        try
        {
            result = done(await work(running.Token));
        }
        catch (OperationCanceledException)
        {
            result = "Stopped; what was done stays done.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            result = "It failed: " + ex.Message;
        }
        finally
        {
            stop.Visibility = Visibility.Collapsed;
            bar.Visibility = Visibility.Collapsed;
            running.Dispose();
            running = null;
            move.IsEnabled = true;
        }

        await ReadAsync();
        status.Text = result;
    }

    private async Task CleanAsync()
    {
        if (plan is null) return;
        if (!DryRunWindow.Confirm(this, DryRunPlan.ForProjectClean(plan))) return;   // M12: the dry run by reason, with the temporary folders
        stopPlayback();   // the playback reads these takes
        running = new CancellationTokenSource();
        clean.IsEnabled = false;
        stop.Visibility = Visibility.Visible;
        bar.Visibility = Visibility.Visible;
        Progress<StorageProgress> progress = new(p => bar.Value = p.Total == 0 ? 0 : (double)p.Done / p.Total);
        try
        {
            long freed = await session.CleanProjectAsync(plan, progress, running.Token);
            status.Text = $"Cleaned up: {ReduxCleanup.Size(freed)} freed.";
        }
        catch (OperationCanceledException)
        {
            status.Text = "Stopped; what was done stays done and the store is consistent.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = "The clean-up failed: " + ex.Message;
        }
        finally
        {
            stop.Visibility = Visibility.Collapsed;
            bar.Visibility = Visibility.Collapsed;
            running.Dispose();
            running = null;
            await ReadAsync();
        }
    }
}
