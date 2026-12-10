using System.Diagnostics;
using System.IO;
using System.Threading.Channels;

namespace Ample.Serendipity;

/// <summary>Where Redux records go: the journal of the project in production, a fake in a test.</summary>
public interface IReduxSink
{
    /// <summary>Writes a batch of records, in order. A failure leaves the batch to be tried again.</summary>
    /// <param name="batch">The records.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    ValueTask WriteAsync(IReadOnlyList<ReduxStep> batch, CancellationToken cancellationToken);
}

/// <summary>What <see cref="StudioRedux.Record"/> did with a step.</summary>
public enum ReduxRecordResult
{
    /// <summary>It is queued and will be written.</summary>
    Queued,

    /// <summary>The level that is set does not record this kind of step (nothing is lost that the person asked to keep).</summary>
    SkippedByLevel,

    /// <summary>The queue is full (the writer is far behind or the journal cannot be written): the step was not kept, and <see cref="StudioRedux.Dropped"/> says how many.</summary>
    QueueFull,

    /// <summary>The service is closed.</summary>
    Closed,
}

/// <summary>
/// AMPLE Redux for the native Studio (plan/native-studio-redux.md): the UI thread calls <see cref="Record"/>, which only puts the step on a bounded queue (no disk,
/// no hashing, no waiting), and one background writer drains the queue in batches into the sink. A failing sink is retried; nothing is dropped except when the
/// queue is full, and that is counted and reported. Dangerous moments call <see cref="FlushAsync"/> first (closing a changed file, replace all, a project switch).
/// </summary>
public sealed class StudioRedux : IAsyncDisposable
{
    private readonly IReduxSink sink;
    private readonly Channel<ReduxStep> queue;
    private readonly int batchSize;
    private readonly TimeSpan batchWait;
    private readonly TimeSpan retryWait;
    private readonly CancellationTokenSource stop = new();
    private readonly Task writer;
    private long pending;      // queued or being written, not yet written
    private long written;
    private long dropped;
    private volatile bool flushing;
    private volatile string? lastError;

    /// <summary>Initializes a new instance of the <see cref="StudioRedux"/> class and starts its writer.</summary>
    /// <param name="sink">Where the records go.</param>
    /// <param name="capacity">How many steps may wait in the queue.</param>
    /// <param name="batchSize">The most records one write takes.</param>
    /// <param name="batchWait">How long the writer waits for more records before it writes what it has (0 writes at once).</param>
    /// <param name="retryWait">How long the writer waits before it tries a failed batch again.</param>
    public StudioRedux(IReduxSink sink, int capacity = 2000, int batchSize = 50, TimeSpan? batchWait = null, TimeSpan? retryWait = null)
    {
        this.sink = sink ?? throw new ArgumentNullException(nameof(sink));
        this.batchSize = Math.Max(1, batchSize);
        this.batchWait = batchWait ?? TimeSpan.FromMilliseconds(200);
        this.retryWait = retryWait ?? TimeSpan.FromMilliseconds(500);
        queue = Channel.CreateBounded<ReduxStep>(new BoundedChannelOptions(Math.Max(1, capacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        writer = Task.Run(() => RunAsync(stop.Token));
    }

    /// <summary>Gets or sets how much is recorded.</summary>
    public ReduxLevel Level { get; set; } = ReduxLevel.Steps;

    /// <summary>Gets how many records were written to the sink.</summary>
    public long Written => Interlocked.Read(ref written);

    /// <summary>Gets how many steps were not kept because the queue was full.</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    /// <summary>Gets how many steps are waiting or being written.</summary>
    public long Pending => Interlocked.Read(ref pending);

    /// <summary>Gets the message of the last failed write, or null when the last write worked.</summary>
    public string? LastError => lastError;

    /// <summary>Raised on the writer's thread when a write fails (the message) and when it works again (null).</summary>
    public event Action<string?>? ProblemChanged;

    /// <summary>Puts a step on the queue. It does no I/O and never waits.</summary>
    /// <param name="step">The step.</param>
    /// <returns>What was done with it.</returns>
    public ReduxRecordResult Record(ReduxStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!ReduxPolicy.Records(Level, step.Kind)) return ReduxRecordResult.SkippedByLevel;
        Interlocked.Increment(ref pending);
        if (queue.Writer.TryWrite(step)) return ReduxRecordResult.Queued;
        Interlocked.Decrement(ref pending);
        if (queue.Reader.Completion.IsCompleted) return ReduxRecordResult.Closed;
        Interlocked.Increment(ref dropped);
        return ReduxRecordResult.QueueFull;
    }

    /// <summary>Waits until everything queued so far has been written, or the time is up. A moment that must not lose a step calls this first.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns>True when nothing is pending any more.</returns>
    public async Task<bool> FlushAsync(TimeSpan timeout)
    {
        flushing = true;
        try
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (Pending > 0 && clock.Elapsed < timeout) await Task.Delay(5).ConfigureAwait(false);
            return Pending == 0;
        }
        finally
        {
            flushing = false;
        }
    }

    /// <summary>Writes what is queued (for at most a few seconds) and stops the writer.</summary>
    /// <returns>A task that ends when the writer has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        _ = await FlushAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await writer.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // the writer was stopped while it waited
        }

        stop.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        List<ReduxStep> batch = [];
        while (true)
        {
            try
            {
                if (batch.Count == 0)
                {
                    if (!await queue.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return;   // closed and empty
                    // a short wait lets steps that follow each other go in one write, unless somebody wants the queue emptied now
                    if (!flushing && batchWait > TimeSpan.Zero) await Task.Delay(batchWait, cancellationToken).ConfigureAwait(false);
                }

                while (batch.Count < batchSize && queue.Reader.TryRead(out ReduxStep? step)) batch.Add(step);
                if (batch.Count == 0) continue;
                await sink.WriteAsync(batch, cancellationToken).ConfigureAwait(false);
                Interlocked.Add(ref written, batch.Count);
                Interlocked.Add(ref pending, -batch.Count);
                batch.Clear();
                if (lastError is not null)
                {
                    lastError = null;
                    ProblemChanged?.Invoke(null);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
            {
                // the journal cannot be written now (disk full, the project is open in a build): the batch stays and is tried again, nothing is lost
                lastError = ex.Message;
                ProblemChanged?.Invoke(ex.Message);
                try
                {
                    await Task.Delay(retryWait, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
