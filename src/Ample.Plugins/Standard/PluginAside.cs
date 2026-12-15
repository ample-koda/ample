using System.Diagnostics;

namespace Ample.Plugins.Standard;

/// <summary>Starts background work of the plugins and notes a failure of it, so a task nobody awaits never loses its error without a trace.</summary>
public static class PluginAside
{
    private static string lastError = string.Empty;

    /// <summary>Gets the text of the last failure of background plugin work (empty when none).</summary>
    public static string LastError => Volatile.Read(ref lastError);

    /// <summary>Runs async work on the pool; a failure other than a cancel is noted.</summary>
    /// <param name="work">The work.</param>
    /// <param name="what">What the work is: the start of the error text.</param>
    public static void Start(Func<Task> work, string what)
    {
        ArgumentNullException.ThrowIfNull(work);
        Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // the work has no caller to tell: the failure is noted
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Note(what, ex);
            }
        });
    }

    /// <summary>Runs work on a thread of its own (it loops until the token is cancelled); a failure other than a cancel is noted.</summary>
    /// <param name="work">The work.</param>
    /// <param name="what">What the work is: the start of the error text.</param>
    /// <param name="token">The token that ends the work.</param>
    public static void StartLong(Action work, string what, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(work);
        Task.Factory.StartNew(
            () =>
            {
                try
                {
                    work();
                }
#pragma warning disable CA1031 // the work has no caller to tell: the failure is noted
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Note(what, ex);
                }
            },
            token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private static void Note(string what, Exception ex)
    {
        if (ex is OperationCanceledException) return;
        string text = what + ": " + ex.GetType().Name + ": " + ex.Message;
        Volatile.Write(ref lastError, text);
        Trace.WriteLine("Plugins " + text);
    }
}
