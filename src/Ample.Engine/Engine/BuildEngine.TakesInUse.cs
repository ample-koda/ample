namespace Ample.Engine.Engine;

/// <summary>
/// Keeps a clean-up that removes takes in use (Clear the takes of a song) away from the builds of this engine: a build or a dry run holds the takes while it
/// runs, the clean-up has them alone. Only newcomers wait, and only while takes are being removed, so a build that builds another song inside itself
/// (import-amplet) can never wait for itself.
/// </summary>
public sealed partial class BuildEngine
{
    private readonly Lock takesGate = new();
    private int takesInUse;
    private TaskCompletionSource? removing;   // set while takes are removed; done when that ends

    /// <summary>Gets the takes alone, to remove some: waits until no build holds them.</summary>
    /// <param name="wait">How long to wait for the running builds.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>Dispose it to let builds in again; null when a build still ran after the wait, or takes are being removed already.</returns>
    public async Task<IDisposable?> TryRemoveTakesAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            lock (takesGate)
            {
                if (removing is not null) return null;
                if (takesInUse == 0)
                {
                    removing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    return new Release(this, removes: true);
                }
            }

            if (waited.Elapsed >= wait) return null;
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IDisposable> UseTakesAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task ended;
            lock (takesGate)
            {
                if (removing is null)
                {
                    takesInUse++;
                    return new Release(this, removes: false);
                }

                ended = removing.Task;
            }

            await ended.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class Release(BuildEngine owner, bool removes) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            TaskCompletionSource? ended = null;
            lock (owner.takesGate)
            {
                if (removes) (ended, owner.removing) = (owner.removing, null);
                else owner.takesInUse--;
            }

            ended?.TrySetResult();
        }
    }
}
