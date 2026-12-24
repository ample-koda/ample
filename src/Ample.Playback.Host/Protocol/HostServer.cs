namespace Ample.Playback.Host.Protocol;

/// <summary>Where connections come from (a named pipe in the host program, a fake in tests).</summary>
public interface IConnectionSource : IDisposable
{
    /// <summary>Waits for the next connection.</summary>
    /// <param name="token">Stops the wait.</param>
    /// <returns>The stream of the connection, or null when no more will come.</returns>
    Task<Stream?> AcceptAsync(CancellationToken token);
}

/// <summary>
/// One host for every song of a player process (plan/vlc/PLAN.md, "One host per VLC"): each connection is one song (a play, a scan of a playlist, the next
/// song of a cross-fade while the last one ends), served at the same time. The host ends after its keep-alive time without connections; the plugin starts
/// a new one when it needs one.
/// </summary>
public sealed class HostServer
{
    private readonly IConnectionSource source;
    private readonly Func<Stream, Task> serve;
    private readonly Func<TimeSpan> keepAlive;
    private readonly Action<string> log;
    private int served;

    /// <summary>Initializes a new instance of the <see cref="HostServer"/> class.</summary>
    /// <param name="source">The connections.</param>
    /// <param name="serve">Serves one connection until it closes (a <see cref="HostConnection"/>).</param>
    /// <param name="keepAlive">How long to stay without a connection; asked each time the last one closes, so a changed setting counts.</param>
    /// <param name="log">Diagnostics.</param>
    public HostServer(IConnectionSource source, Func<Stream, Task> serve, Func<TimeSpan> keepAlive, Action<string> log)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.serve = serve ?? throw new ArgumentNullException(nameof(serve));
        this.keepAlive = keepAlive ?? throw new ArgumentNullException(nameof(keepAlive));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Gets how many connections were served.</summary>
    public int Served => Volatile.Read(ref served);

    /// <summary>Serves connections until the keep-alive time passes with none, the source ends, or the token stops.</summary>
    /// <param name="token">Stops it.</param>
    /// <returns>A task.</returns>
    public async Task RunAsync(CancellationToken token)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        List<Task> running = [];
        Task<Stream?> accept = source.AcceptAsync(stop.Token);
        try
        {
            while (!token.IsCancellationRequested)
            {
                running.RemoveAll(t => t.IsCompleted);
                using CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                Task? delay = null;
                if (running.Count == 0)
                {
                    TimeSpan wait = keepAlive();
                    delay = Task.Delay(wait < TimeSpan.Zero ? TimeSpan.Zero : wait, idle.Token);
                }

                Task other = delay ?? Task.WhenAny(running);

                Task done = await Task.WhenAny(accept, other).ConfigureAwait(false);
                await idle.CancelAsync().ConfigureAwait(false);
                if (done == accept || accept.IsCompleted)
                {
                    Stream? stream = await accept.ConfigureAwait(false);
                    if (stream is null) break;
                    Interlocked.Increment(ref served);
                    running.Add(ServeQuietly(stream));
                    accept = source.AcceptAsync(stop.Token);
                    continue;
                }

                // a connection ended (the loop starts the keep-alive wait when it was the last), or the keep-alive time passed with none
                if (ReferenceEquals(done, delay) && delay.IsCompletedSuccessfully)
                {
                    log("no connection for the keep-alive time: the host ends");
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // the host is stopping
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                Stream? late = await accept.ConfigureAwait(false);
                if (late is not null) await late.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // the wait was stopped
            }

            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    // a failure of one song never ends the host for the others
    private async Task ServeQuietly(Stream stream)
    {
        await Task.Yield();
        try
        {
            await using (stream.ConfigureAwait(false))
            {
                await serve(stream).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log("connection: " + e.Message);
        }
    }
}
