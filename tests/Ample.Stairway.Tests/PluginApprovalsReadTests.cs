using Ample.Plugins;

namespace Ample.Stairway.Tests;

/// <summary>The plugin folders for the approval question (finding 81) are read off the UI thread: at the start they took up to 6 s on a busy machine.</summary>
public sealed class PluginApprovalsReadTests
{
    [Fact]
    public async Task The_read_runs_on_another_thread_and_the_caller_does_not_wait_for_it()
    {
        int caller = Environment.CurrentManagedThreadId;
        int reader = caller;
        using ManualResetEventSlim release = new();
        IReadOnlyList<MachineRequest> Read()
        {
            reader = Environment.CurrentManagedThreadId;
            release.Wait(TimeSpan.FromSeconds(5));   // a slow read: it ends when the test lets it
            return [];
        }

        Task<IReadOnlyList<MachineRequest>> pending = MainWindow.ReadPendingApprovalsAsync(Read);
        Assert.False(pending.IsCompleted, "the caller waited for the read");
        release.Set();
        Assert.Empty(await pending);
        Assert.NotEqual(caller, reader);
    }
}
