using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Ample.Assistant.Codex;

/// <summary>
/// A client of the real <c>codex app-server</c> protocol: JSON-RPC messages, one per line, on the standard input and output of the Codex process. The Codex account and
/// configuration are chosen with <c>CODEX_HOME</c>: another folder is another identity, and its auth and configuration are not mixed with those of the user.
/// </summary>
public sealed class CodexRpc : IAsyncDisposable
{
    private readonly CodexHost host;
    private readonly Process process;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> pending = new();
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly StringBuilder stderr = new();
    private readonly Task reading;
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int closing;
    private long nextId;

    internal CodexRpc(CodexHost host, Process process, Action<string>? raw)
    {
        this.host = host;
        this.process = process;
        Raw = raw;
        reading = Task.Run(ReadLoopAsync);
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stderr)
            {
                if (stderr.Length < 8000) stderr.AppendLine(e.Data);
            }
        };
        process.BeginErrorReadLine();
    }

    /// <summary>Gets or sets what to do with a request that Codex sends to the client (an approval, a question). The returned value is the result.</summary>
    public Func<string, JsonObject, Task<JsonNode?>>? OnServerRequest { get; set; }

    /// <summary>Gets or sets what to do with a notification of Codex.</summary>
    public Action<string, JsonObject>? OnNotification { get; set; }

    /// <summary>Gets or sets a recorder of the raw messages (for the task log), without any token.</summary>
    public Action<string>? Raw { get; set; }

    /// <summary>The first part of what Codex wrote on its error output.</summary>
    public string Stderr { get { lock (stderr) { return stderr.ToString(); } } }

    /// <summary>Whether the process has ended.</summary>
    public bool Exited => process.HasExited;

    /// <summary>Ends when Codex has closed its output: the process stopped, by itself or because it was told to.</summary>
    public Task Ended => reading;

    /// <summary>For the tests: runs each time the process is about to be let go of.</summary>
    internal Action? BeforeLetGo { get; set; }

    /// <summary>What this process was started with, or null for a connection that is not for a conversation.</summary>
    public CodexAccess? Access { get; private set; }

    private bool ampleGiven;

    internal void Opened(CodexAccess access, bool withAmpleServer)
    {
        Access = access;
        ampleGiven = withAmpleServer;
    }

    /// <summary>
    /// Starts or resumes a thread with the sandbox and the approval policy of <see cref="Access"/>, and checks that it got no tool server but AMPLE's own.
    /// </summary>
    /// <param name="method"><c>thread/start</c> or <c>thread/resume</c>.</param>
    /// <param name="parameters">The other parameters; <c>sandbox</c> and <c>approvalPolicy</c> are written here.</param>
    /// <param name="ct">Ends the wait.</param>
    /// <returns>The id of the thread, or null when Codex named none.</returns>
    public async Task<string?> ThreadAsync(string method, JsonObject parameters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        CodexAccess access = Access ?? throw new InvalidOperationException("A conversation needs a connection of CodexHost.OpenAsync.");
        parameters["sandbox"] = access.Sandbox;
        parameters["approvalPolicy"] = access.Approval;
        JsonNode? answer = await RequestAsync(method, parameters, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        string? id = answer?["thread"]?["id"]?.GetValue<string>() ?? parameters["threadId"]?.GetValue<string>();
        if (id is not null && !access.OwnTools) await CodexGuard.CheckThreadAsync(host, this, id, ampleGiven, ct).ConfigureAwait(false);
        return id;
    }

    /// <summary>
    /// Waits for the end of a turn and looks every <paramref name="look"/> whether this process still may do what it was started with. When its own tools or its access to the
    /// computer were taken away the turn is interrupted and the process stopped: the conversation and the files it made stay.
    /// </summary>
    /// <param name="turn">Ends with the turn.</param>
    /// <param name="now">What is allowed now; read again at every look.</param>
    /// <param name="look">How often.</param>
    /// <param name="limit">How long to wait.</param>
    /// <param name="ids">The thread and the turn.</param>
    /// <param name="ct">Ends the wait.</param>
    /// <returns>How it ended.</returns>
    public async Task<CodexTurnEnd> WaitTurnAsync(Task turn, Func<CodexAccess> now, TimeSpan look, TimeSpan limit, (string Thread, string Turn) ids, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(now);
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            TimeSpan left = limit - Stopwatch.GetElapsedTime(start);
            if (left <= TimeSpan.Zero) return CodexTurnEnd.Waiting;
            if (await Task.WhenAny(turn, Task.Delay(left < look ? left : look, ct)).ConfigureAwait(false) == turn) return CodexTurnEnd.Done;
            ct.ThrowIfCancellationRequested();
            if (Access is { } access && !access.MustStop(now())) continue;
            try
            {
                // asked first, so that Codex writes the end of the turn into the thread
                JsonObject stop = new() { ["threadId"] = ids.Thread, ["turnId"] = ids.Turn };
                await RequestAsync("turn/interrupt", stop, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // it is stopped below in any case
            }

            StopNow();
            return CodexTurnEnd.Revoked;
        }
    }

    /// <summary>Does the handshake of the protocol: initialize, then the notification that confirms it.</summary>
    public async Task InitializeAsync(CancellationToken ct)
    {
        JsonObject client = new() { ["name"] = "ample", ["title"] = "AMPLE", ["version"] = "0.1.0" };
        JsonObject hello = new() { ["clientInfo"] = client, ["capabilities"] = new JsonObject { ["experimentalApi"] = true } };
        await RequestAsync("initialize", hello, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        Notify("initialized", new JsonObject());
    }

    /// <summary>Sends a request and waits for its answer.</summary>
    public async Task<JsonNode?> RequestAsync(string method, JsonObject? parameters, TimeSpan timeout, CancellationToken ct)
    {
        long id = Interlocked.Increment(ref nextId);
        TaskCompletionSource<JsonNode?> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = source;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            JsonObject message = new()
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters ?? new JsonObject(),
            };
            // A write to a pipe that the child does not read can block the calling thread without honouring a token,
            // so it runs on its own task and the deadline is awaited next to it.
            Task write = Task.Run(() => WriteAsync(message, limit.Token), CancellationToken.None);
            try
            {
                await write.WaitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The deadline (or the caller) gave up while the line was queued or half written:
                // such a line cannot be retried safely, so the connection is closed.
                // Closing also ends a write that is still blocked; its outcome is observed
                // so that it never surfaces as an unobserved task exception.
                StopNow();
                // fire-and-forget-ok: only observes the outcome of a write that was given up
                _ = write.ContinueWith(
                    static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                throw new TimeoutException($"Codex did not accept {method} in time.");
            }

            // the error output is read when the time is up, not before: what Codex wrote while it hung is the reason
            using (limit.Token.Register(() => source.TrySetException(new TimeoutException($"Codex did not answer {method} in time.{Tail(300)}"))))
            {
                return await source.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            pending.TryRemove(id, out _);
        }
    }

    /// <summary>Sends a notification (no answer).</summary>
    public void Notify(string method, JsonObject parameters)
    {
        JsonObject message = new() { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters };
        // fire-and-forget-ok: SendQuietlyAsync catches and records its own failure; a notification has nobody that waits for it
        _ = SendQuietlyAsync(message);
    }

    /// <summary>Immediately stops this task's Codex process and its descendants.</summary>
    public void StopNow()
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.NotSupportedException) { /* already stopped */ }
    }

    private async Task WriteAsync(JsonObject message, CancellationToken cancellationToken = default)
    {
        string line = message.ToJsonString();
        Raw?.Invoke(">> " + (line.Length > 4000 ? line[..4000] + "…" : line));
        await writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await process.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writer.Release();
        }
    }

    // a message nobody waits for: the process may be gone by now, which the read loop reports to every open request
    private async Task SendQuietlyAsync(JsonObject message)
    {
        try
        {
            await WriteAsync(message).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            Raw?.Invoke("!! " + ex.Message);
        }
    }

    private string Tail(int length)
    {
        string text = Stderr;
        return text.Length == 0 ? string.Empty : " " + text[..Math.Min(length, text.Length)];
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); } catch (System.Text.Json.JsonException) { continue; }
                if (node is not JsonObject message)
                {
                    continue;
                }

                Raw?.Invoke("<< " + (line.Length > 4000 ? line[..4000] + "…" : line));
                string? method = message["method"]?.GetValue<string>();
                JsonNode? id = message["id"];
                if (method is null && id is not null)
                {
                    if (pending.TryGetValue(id.GetValue<long>(), out TaskCompletionSource<JsonNode?>? source))
                    {
                        if (message["error"] is JsonNode error)
                        {
                            source.TrySetException(host.Error(CodexProblem.Refused, "Codex: " + (error["message"]?.GetValue<string>() ?? "the request failed")));
                        }
                        else
                        {
                            source.TrySetResult(message["result"]?.DeepClone());
                        }
                    }

                    continue;
                }

                if (method is null)
                {
                    continue;
                }

                JsonObject parameters = message["params"] as JsonObject ?? [];
                if (id is not null)
                {
                    JsonNode requestId = id.DeepClone();
                    // fire-and-forget-ok: a handler that fails is recorded and answered; SendQuietlyAsync catches a pipe that is gone
                    _ = Task.Run(async () =>
                    {
                        JsonNode? result = null;
                        try { result = OnServerRequest is null ? null : await OnServerRequest(method, parameters).ConfigureAwait(false); }
                        catch (Exception ex) when (ex is not OutOfMemoryException) { Raw?.Invoke("!! " + ex.Message); }
                        JsonObject answer = new() { ["jsonrpc"] = "2.0", ["id"] = requestId, ["result"] = result ?? new JsonObject() };
                        await SendQuietlyAsync(answer).ConfigureAwait(false);
                    });
                }
                else
                {
                    OnNotification?.Invoke(method, parameters);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // the process ended
        }
        finally
        {
            foreach (TaskCompletionSource<JsonNode?> source in pending.Values)
            {
                source.TrySetException(host.Error(CodexProblem.Stopped, "Codex stopped." + Tail(400)));
            }
        }
    }

    /// <summary>
    /// Stops Codex and lets go of the process, once. Whoever cancels a sign-in and whoever waits for it both come here, at the same moment: closing one
    /// <see cref="Process"/> from two threads can throw a NullReferenceException, so a second caller only waits until the first is done.
    /// </summary>
    /// <returns>When the process is let go of.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closing, 1) != 0)
        {
            await closed.Task.ConfigureAwait(false);
            return;
        }

        try
        {
            await CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            closed.TrySetResult();
        }
    }

    private async Task CloseAsync()
    {
        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(2000))
                {
                    process.Kill(true);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            // already gone
        }

        try
        {
            await reading.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            // the reader ends with the process
        }

        BeforeLetGo?.Invoke();
        process.Dispose();
    }
}
