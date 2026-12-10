using Ample.Plugins;

namespace Ample.Serendipity;

/// <summary>Security finding 81: what a project asks of this machine for its AI plugins is approved once by the person, when the project opens.</summary>
public partial class MainWindow
{
    // not in a picture run: no one would answer
    private void AskPluginApprovals(StudioSession opened)
    {
        if (PictureRun) return;
        _ = AskPluginApprovalsAsync(opened);
    }

    // the plugin folders are read off the UI thread (seconds on a busy machine at the start); the questions are asked on it once it is idle, as before
    private async Task AskPluginApprovalsAsync(StudioSession opened)
    {
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (!ReferenceEquals(opened, session)) return;
        IReadOnlyList<MachineRequest> pending = await ReadPendingApprovalsAsync(opened.PendingPluginApprovals);
        if (pending.Count == 0) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(opened, session)) return;
            foreach (MachineRequest request in pending)
            {
                string question = MachineSettings.Describe(request) + "\nOnly say yes when you know this project and these programs. Allow it on this computer?";
                bool allow = StudioMessage.Confirm(
                    this, "This project wants to start programs", question, kind: StudioMessageKind.Warning, defaultIsNo: true);
                if (allow) MachineSettings.Approve(opened.ProjectRoot, request);
            }
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Reads what a project asks of this machine on the thread pool, never on the calling thread (the plugin folders can take seconds on a busy machine).</summary>
    /// <param name="read">The read (the session's PendingPluginApprovals; a test gives its own).</param>
    /// <returns>The requests nobody approved yet.</returns>
    internal static Task<IReadOnlyList<MachineRequest>> ReadPendingApprovalsAsync(Func<IReadOnlyList<MachineRequest>> read) => Task.Run(() =>
    {
        using (StartupTrace.Phase("plugin approvals (the plugin folders read)")) return read();
    });
}
