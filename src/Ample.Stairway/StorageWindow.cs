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
}

/// <summary>
/// M5: Tools &gt; Project storage: what the takebank uses, what a clean-up would free (the dry
/// run), and Clean up now with progress and Stop. The takes are made again by the next build.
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
    private StorageCleanPlan? plan;
    private CancellationTokenSource? running;

    internal StorageWindow(StudioSession session, Action stopPlayback)
    {
        this.session = session;
        this.stopPlayback = stopPlayback;
        Title = "Project storage";
        Width = 620;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 8) };
        buttons.Children.Add(clean);
        buttons.Children.Add(stop);
        clean.Click += async (_, _) => await CleanAsync();
        stop.Click += (_, _) => running?.Cancel();
        DockPanel root = new();
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(status);
        root.Children.Add(bar);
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
            status.Text = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = "The storage could not be read: " + ex.Message;
        }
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
