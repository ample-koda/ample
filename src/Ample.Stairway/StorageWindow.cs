using System.IO;
using Ample.Storage.Takes;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Stairway;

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
            $"Disk: {ReduxCleanup.Size(o.FreeBytes)} free of {ReduxCleanup.Size(o.TotalBytes)}" + (o.LowDisk ? " (low)" : string.Empty),
        ];
        if (o.OverLimit) lines.Add($"The takes are over the soft limit of {o.SoftLimitGb:0.#} GB: consider a clean-up.");
        lines.Add(plan.TakeIds.Count == 0 && plan.TempBytes == 0
            ? "A clean-up would remove nothing."
            : $"A clean-up would remove {plan.TakeIds.Count} take(s) and free {ReduxCleanup.Size(plan.Bytes + plan.TempBytes)}.");
        lines.AddRange(plan.ByReason.Select(r => $"    {r.Name}: {r.Takes} take(s), {ReduxCleanup.Size(r.Bytes)}"));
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
/// M5: Tools &gt; Project storage: what the takebank uses, a table per block, what a clean-up would free (the dry run), and Clean up now with progress and Stop (the
/// takes are made again by the next build); Compress (lossless, the dry run says how many plain takes) and Move take data to another folder or back.
/// </summary>
public sealed class StorageWindow : Window
{
    private readonly StudioSession session;
    private readonly Action stopPlayback;
    private readonly StackPanel list = new() { Margin = new Thickness(12) };
    private readonly Button clean = new() { Content = "Clean up now…", Padding = new Thickness(12, 3, 12, 3), IsEnabled = false };
    private readonly Button stop = new() { Content = "Stop", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ProgressBar bar = new() { Height = 6, Minimum = 0, Maximum = 1, Margin = new Thickness(12, 0, 12, 8), Visibility = Visibility.Collapsed };
    private readonly TextBlock status = new() { Margin = new Thickness(12, 0, 12, 8), TextWrapping = TextWrapping.Wrap };
    private readonly Button compress = new() { Content = "Compress takes…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly Button move = new() { Content = "Move take data…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
    private readonly ListView blocks = new() { Margin = new Thickness(12, 0, 12, 8), MaxHeight = 220 };
    private StorageDetails? details;
    private StorageCleanPlan? plan;
    private CancellationTokenSource? running;

    internal StorageWindow(StudioSession session, Action stopPlayback)
    {
        this.session = session;
        this.stopPlayback = stopPlayback;
        Title = "Project storage";
        Width = 620;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 8) };
        buttons.Children.Add(clean);
        buttons.Children.Add(compress);
        buttons.Children.Add(move);
        buttons.Children.Add(stop);
        compress.Click += async (_, _) => await CompressAsync();
        move.Click += async (_, _) => await MoveAsync();
        GridView columns = new();
        foreach ((string head, string path) in new[] { ("Block", "Block"), ("Takes", "Takes"), ("Size", "Size"), ("Protected", "Protected"), ("Could be freed", "Reclaimable") })
        {
            columns.Columns.Add(new GridViewColumn { Header = head, DisplayMemberBinding = new System.Windows.Data.Binding(path) });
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
        root.Children.Add(status);
        root.Children.Add(bar);
        DockPanel.SetDock(blocks, Dock.Bottom);
        root.Children.Add(blocks);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        System.Windows.Automation.AutomationProperties.SetName(this, "Project storage");
        Loaded += async (_, _) => await ReadAsync();
        Closed += (_, _) => running?.Cancel();
    }

    internal void Load((StorageOverview Overview, StorageCleanPlan Plan) read)
    {
        plan = read.Plan;
        status.Text = string.Empty;
        list.Children.Clear();
        foreach (string line in StorageReport.Lines(read.Overview, read.Plan)) list.Children.Add(new TextBlock { Text = line, Margin = new Thickness(0, 0, 0, 3), TextWrapping = TextWrapping.Wrap });
        clean.IsEnabled = read.Plan.TakeIds.Count > 0 || read.Plan.TempBytes > 0;
    }

    private async Task ReadAsync()
    {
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
        move.ToolTip = "The take data is in " + read.DataFolder;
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
