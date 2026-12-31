using Ample.Core.Abstractions;

namespace Ample.Engine.Engine;

/// <summary>
/// Keeps a clean-up that removes takes in use (Clear the takes of a song) away from builds: a build or a dry run holds the takes while it runs, the clean-up has
/// them alone. Only newcomers wait, and only while takes are being removed, so a build that builds another song inside itself (import-amplet) can never wait
/// for itself. Two layers: the counter of this engine, and under it the hold of the project (<see cref="Ample.Storage.Takes.TakeUse"/>), which every engine
/// and every program on the project shares: a second engine (the web Studio beside the Windows Studio, a session that was opened again, the command line)
/// waits and is waited for in the same way.
/// </summary>
public sealed partial class BuildEngine
{
    private readonly Lock takesGate = new();
    private int takesInUse;
    /// <summary>How long a build waits for a removal of another engine or program before it ends with a reason.</summary>
    internal TimeSpan TakesWait { get; set; } = TimeSpan.FromMinutes(10);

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
                    // and nobody else on the project: another engine or another program that builds holds it shared
                    IDisposable? project = Ample.Storage.Takes.TakeUse.TryAlone(projectRoot);
                    if (project is not null)
                    {
                        removing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        return new Release(this, removes: true, project);
                    }
                }
            }

            if (waited.Elapsed >= wait) return null;
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IDisposable> UseTakesAsync(CancellationToken cancellationToken)
    {
        System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Task ended;
            lock (takesGate)
            {
                if (removing is null)
                {
                    // null: another engine or another program removes takes in use now; it has the file for as long as that takes
                    IDisposable? project = Ample.Storage.Takes.TakeUse.TryShare(projectRoot);
                    if (project is not null)
                    {
                        takesInUse++;
                        return new Release(this, removes: false, project);
                    }

                    if (waited.Elapsed >= TakesWait)
                    {
                        throw new AmpleException(
                            "AMP5602",
                            "Another AMPLE is clearing takes of this project and did not finish in time, so the build did not start. Wait until it is done, then build again.");
                    }

                    ended = Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                }
                else
                {
                    ended = removing.Task;
                }
            }

            await ended.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class Release(BuildEngine owner, bool removes, IDisposable project) : IDisposable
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

            project.Dispose();   // first the project, then those who wait in this engine: they find it free
            ended?.TrySetResult();
        }
    }
}
