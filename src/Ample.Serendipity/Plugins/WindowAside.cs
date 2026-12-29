using System.Windows.Threading;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// Starts plugin work that nobody awaits and that touches a window. <see cref="PluginAside"/> runs its work on the pool, where a control may not be touched: the work failed there and
/// only a note was left. This one runs it on the thread of the window; what takes long goes off that thread inside the work.
/// </summary>
internal static class WindowAside
{
    /// <summary>Runs async work on the thread of a window; a failure is noted, and told when there is somebody to tell.</summary>
    /// <param name="window">What the work touches.</param>
    /// <param name="work">The work.</param>
    /// <param name="what">What the work is: the start of the error text.</param>
    /// <param name="failed">Shows a failure, on the same thread; null for the note alone.</param>
    public static void Start(DispatcherObject window, Func<Task> work, string what, Action<Exception>? failed = null)
    {
        PluginAside.Start(() => window.Dispatcher.InvokeAsync(RunAsync).Task.Unwrap(), what);

        async Task RunAsync()
        {
            // the way back after an await is this thread, also when the caller had no context
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                await work().ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && failed is not null)
            {
                failed(ex);
                throw;
            }
        }
    }
}
