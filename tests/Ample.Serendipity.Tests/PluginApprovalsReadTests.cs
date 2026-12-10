using Ample.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>The plugin folders for the approval question (finding 81) are read off the UI thread: at the start they took up to 6 s on a busy machine.</summary>
public sealed class PluginApprovalsReadTests
{
    [Fact]
    public async Task The_read_runs_on_another_thread_and_the_caller_does_not_wait_for_it()
    {
        // the caller is a thread of its own, like the UI thread: a test that runs on the thread pool would be given the read back on the same worker once it awaits
        int caller = 0, reader = 0;
        bool completedAtOnce = true;
        using ManualResetEventSlim release = new();
        IReadOnlyList<MachineRequest> Read()
        {
            reader = Environment.CurrentManagedThreadId;
            release.Wait(TimeSpan.FromSeconds(5));   // a slow read: it ends when the test lets it
            return [];
        }

        Task<IReadOnlyList<MachineRequest>>? pending = null;
        Thread ui = new(() =>
        {
            caller = Environment.CurrentManagedThreadId;
            pending = MainWindow.ReadPendingApprovalsAsync(Read);
            completedAtOnce = pending.IsCompleted;
        })
        { IsBackground = true, Name = "stand-in for the UI thread" };
        ui.Start();
        ui.Join();
        Assert.False(completedAtOnce, "the caller waited for the read");
        release.Set();
        Assert.Empty(await pending!);
        Assert.NotEqual(caller, reader);
    }
}
