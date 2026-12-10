using System.Diagnostics;

namespace Ample.Server.Lite;

/// <summary>
/// The work of a Remix build that comes after its answer: the finished blocks go to the shared block cache and the workspace is deleted while the page already plays the song. Each piece runs
/// to its end in the background, within a time limit; what it did and any fault is reported on the server side only (a fault of the cache is never a build error). At most
/// <see cref="MaxAfterAnswer"/> pieces run at once (each holds a workspace or a worker); the place is counted under one lock before the piece starts.
/// </summary>
public sealed class LiteBuildTail
{
    /// <summary>The longest one piece of work may run before it is stopped.</summary>
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMinutes(10);

    /// <summary>The most pieces of work that run at once after their answers (each holds a workspace, or a worker process with its folder).</summary>
    public const int MaxAfterAnswer = 4;

    private readonly Action<string> report;
    private readonly TimeSpan limit;
    private readonly object gate = new();
    private readonly List<Task> running = [];
    private int active;

    /// <summary>Creates a tail.</summary>
    /// <param name="report">Told one line per piece of work (what it did and how long it took, or why it stopped); null for the server console.</param>
    /// <param name="limit">The time limit of one piece; null for <see cref="DefaultLimit"/>.</param>
    public LiteBuildTail(Action<string>? report = null, TimeSpan? limit = null)
    {
        this.report = report ?? (line => Console.WriteLine("[AMPLE] remix: " + line));
        this.limit = limit ?? DefaultLimit;
    }

    /// <summary>
    /// Starts a piece of work in the background when fewer than <see cref="MaxAfterAnswer"/> run. The place is taken under the lock before the work starts and given back after
    /// <paramref name="after"/> ran. When there is no place nothing starts, a "not kept" line is reported, and the caller cleans up at once.
    /// </summary>
    /// <param name="work">The work: it gets a token that is cancelled at the time limit, and returns the line to report.</param>
    /// <param name="after">Runs when the work has ended, whatever happened (deletes what the work used); its faults are reported too.</param>
    /// <returns>True when the work started; false when <see cref="MaxAfterAnswer"/> pieces run already (neither the work nor <paramref name="after"/> runs then).</returns>
    public bool TryRun(Func<CancellationToken, Task<string>> work, Action? after = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (gate)
        {
            if (active >= MaxAfterAnswer)
            {
                Report($"Not kept in the block cache: {MaxAfterAnswer} builds are still storing.");
                return false;
            }

            active++;
        }

        Task task = Task.Run(async () =>
        {
            Stopwatch clock = Stopwatch.StartNew();
            try
            {
                using CancellationTokenSource stop = new(limit);
                string line = await work(stop.Token).ConfigureAwait(false);
                Report($"{line} ({clock.Elapsed.TotalSeconds:0.0} s)");
            }
            catch (OperationCanceledException)
            {
                Report($"Stopped after {clock.Elapsed.TotalSeconds:0.0} s: the time limit is {limit.TotalSeconds:0} s.");
            }
            catch (Exception ex)
            {
                Report($"Failed after {clock.Elapsed.TotalSeconds:0.0} s: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                try
                {
                    after?.Invoke();
                }
                catch (Exception ex)
                {
                    Report($"Clean-up failed: {ex.GetType().Name}: {ex.Message}");
                }
                finally
                {
                    lock (gate) active--;
                }
            }
        });
        lock (gate)
        {
            running.RemoveAll(t => t.IsCompleted);
            running.Add(task);
        }

        return true;
    }

    /// <summary>Gets how many pieces of work run now (each holds a workspace or a worker).</summary>
    public int Active
    {
        get
        {
            lock (gate) return active;
        }
    }

    /// <summary>Waits until every piece started so far has ended.</summary>
    /// <returns>A task that ends when nothing runs any more.</returns>
    public Task WhenIdleAsync()
    {
        lock (gate) return Task.WhenAll(running.ToArray());
    }

    private void Report(string line)
    {
        try
        {
            report(line);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // the place the lines go to is closed: the work itself is done all the same
        }
    }
}
