using System.Text.Json.Nodes;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>
/// The edit instance of a plugin: a glue process that stays up while the plugin's own window is open. It does not render (what you hear changes after a
/// build); it reports what the person does in the window: edits of parameters (one gesture is one change of the song), a changed state, and the close.
/// </summary>
public sealed class PluginWindowSession : IDisposable
{
    private readonly PluginProcess process;
    private readonly CancellationTokenSource stop = new();
    private readonly object gate = new();
    private TaskCompletionSource<(PluginAnswer Answer, bool Busy)>? stateWait;
    private bool disposed, deaf;
    private volatile bool told;

    private PluginWindowSession(PluginProcess process, InstalledPlugin plugin)
    {
        this.process = process;
        Plugin = plugin;
    }

    private readonly SemaphoreSlim stateTurn = new(1, 1);
    private PluginLiveSession? live;
    private sealed record BlockRef(string Root, string Block);

    private BlockRef? followed;

    private PluginLiveSession? Lookup() => Volatile.Read(ref followed) is { } at ? PluginLiveSessions.FindFor(at.Root, at.Block) : null;

    /// <summary>
    /// Raised when a parameter was moved in the window: the plugin's key, the value in its unit (null when only the hand took it or let go), and begin or end of the
    /// gesture. Not on the UI thread.
    /// </summary>
    public event Action<string, double?, string>? Edited;

    /// <summary>Raised when the plugin says its state changed. Not on the UI thread.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the last size the window reported in pixels (the event may come before anyone listens), or null.</summary>
    public (int Width, int Height)? Size { get; private set; }

    /// <summary>Raised when the window opened or changed size: its width and height in pixels. Not on the UI thread.</summary>
    public event Action<int, int>? SizeChanged;

    /// <summary>Raised when the window was closed (by the person or the plugin). Not on the UI thread.</summary>
    public event Action? Closed;

    /// <summary>Gets a value indicating whether the window was closed: who listens a moment after the start asks here, after it began to listen.</summary>
    public bool HasClosed => told;

    /// <summary>Gets what the plugin says about its window.</summary>
    internal PluginWindowAnswer Window { get; } = new();

    /// <summary>Gets the plugin.</summary>
    public InstalledPlugin Plugin { get; }

    /// <summary>Starts the plugin and opens its window.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="setup">The set-up: the values and the state the block has.</param>
    /// <param name="title">The title of the window.</param>
    /// <param name="owner">The handle of the window that owns it (0: none), or with <paramref name="embedded"/> the window it is made in.</param>
    /// <param name="embedded">Whether the plugin window is a child of <paramref name="owner"/> without a frame (the Studio draws it).</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The running edit instance.</returns>
    public static async Task<PluginWindowSession> OpenAsync(InstalledPlugin plugin, PluginSetup setup, string title, long owner, bool embedded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin.Foreign is not { HasWindow: true }) throw new AmpleException("AMP5270", $"{plugin.Name} has no window of its own.");
        PluginProcess process = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
        PluginWindowSession session = new(process, plugin);
        await process.Session.SendAsync(new JsonObject { ["type"] = "gui.open", ["title"] = title, ["owner"] = owner, ["embed"] = embedded ? 1 : 0 }, cancellationToken).ConfigureAwait(false);
        PluginAside.Start(() => session.ListenAsync(session.stop.Token), "window of " + plugin.Id);
        return session;
    }

    /// <summary>
    /// Makes every edit of this window also go to the running plugin of the block (the one that plays it), as a queued change in front of its next events. Called by the
    /// code that opens the window, with <see cref="PluginLiveSessions.FindFor"/>; null ends it.
    /// </summary>
    /// <param name="session">The session that plays the block, or null.</param>
    internal void Follow(PluginLiveSession? session) => Volatile.Write(ref live, session);

    /// <summary>
    /// Follows the block of a project: each edit looks the session up again (in the one place that knows how), because the block may start playing after the window
    /// opened and stop before it closes.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block.</param>
    internal void FollowBlock(string projectRoot, string block) => Volatile.Write(ref followed, new BlockRef(projectRoot, block));

    /// <summary>Asks the plugin for its state (what the window made).</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The state, or null when the plugin has none.</returns>
    public async Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => (await AnswerAsync(cancellationToken).ConfigureAwait(false)).State;

    /// <summary>Gives the plugin what the song says after an Undo or a typed line.</summary>
    /// <param name="taken">The state and the values.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    internal async Task TakeAsync(PluginTaken taken, CancellationToken cancellationToken)
    {
        if (taken.State is { } state) await process.SetStateAsync(state, cancellationToken).ConfigureAwait(false);
        foreach ((string key, double value) in taken.Values) await process.SetParamAsync(key, value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>As <see cref="GetStateAsync"/>, with what every knob says.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The answer.</returns>
    internal async Task<PluginAnswer> AnswerAsync(CancellationToken cancellationToken)
    {
        // one question at a time: the song and the keys both ask, and an answer does not say to whom it is
        await stateTurn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                TaskCompletionSource<(PluginAnswer Answer, bool Busy)> wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (gate)
                {
                    if (deaf) return PluginAnswer.None;   // the plugin went away: nobody would read its answer
                    stateWait = wait;
                }

                await process.Session.SendAsync(new JsonObject { ["type"] = "state.get" }, cancellationToken).ConfigureAwait(false);
                (PluginAnswer answer, bool busy) = await wait.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
                if (!busy) return answer;
                await Task.Delay(PluginLiveSession.StateAgain, cancellationToken).ConfigureAwait(false);   // a menu of the plugin is open
            }
        }
        finally
        {
            stateTurn.Release();
        }
    }

    /// <summary>Closes the window and ends the plugin.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            process.Session.SendAsync(new JsonObject { ["type"] = "gui.close" }, CancellationToken.None).Wait(300);
        }
        catch (Exception ex) when (ex is AggregateException or AmpleException or IOException or ObjectDisposedException)
        {
            // already gone
        }

        stop.Cancel();
        process.Dispose();
        stop.Dispose();
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                (byte Kind, JsonObject? Message)? frame = await process.Session.ReadAnyAsync(cancellationToken).ConfigureAwait(false);
                if (frame is null) break;
                if (frame.Value.Message is not { } message) continue;
                string type = message["type"] is JsonValue t && t.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;
                Window.Hear(type);
                switch (type)
                {
                    case "edited":
                        string edited = Text(message, "id");
                        double? moved = message["value"] is JsonValue v && v.TryGetValue(out double d) ? d : null;
                        string gesture = Text(message, "gesture");
                        if ((Volatile.Read(ref live) ?? Lookup()) is { } playing) playing.WindowEdited(edited, moved, gesture);
                        else if (moved is { } turned && Volatile.Read(ref followed) is { } alone) PluginFollow.Turned(alone.Root, alone.Block, edited, turned);   // only the keys play it
                        Edited?.Invoke(edited, moved, gesture);
                        break;
                    case "stateDirty":
                        if (Volatile.Read(ref followed) is { } of) PluginFollow.StateChanged(of.Root, of.Block, GetStateAsync);
                        StateChanged?.Invoke();
                        break;
                    case "state":
                        TaskCompletionSource<(PluginAnswer Answer, bool Busy)>? wait;
                        lock (gate)
                        {
                            wait = stateWait;
                            stateWait = null;
                        }

                        PluginAnswer said = new(PluginState.DecodeFromPlugin(Text(message, "data")), PluginProcess.ValuesOf(message), PluginAnswer.None.Waiting);
                        wait?.TrySetResult((said, PluginProcess.IsBusy(message)));
                        break;
                    case "gui.size":
                        Size = ((int)Number(message, "width"), (int)Number(message, "height"));
                        SizeChanged?.Invoke(Size.Value.Width, Size.Value.Height);
                        break;
                    case "gui.closed":
                        TellClosed();   // the plugin still runs, and is asked for its state now
                        break;
                    case "error":
                        Gone();
                        return;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or AmpleException or IOException or ObjectDisposedException or FormatException)
        {
            // the plugin went away
        }

        Gone();
    }

    private void Gone()
    {
        lock (gate)
        {
            deaf = true;
            stateWait?.TrySetResult((PluginAnswer.None, false));
        }

        Window.Gone();
        TellClosed();
    }

    private void TellClosed()
    {
        if (told) return;
        told = true;
        Closed?.Invoke();
    }

    private static double Number(JsonObject o, string name) =>
        o[name] is not JsonValue v ? 0 : v.TryGetValue(out double d) ? d : v.TryGetValue(out int i) ? i : v.TryGetValue(out long l) ? l : 0;

    private static string Text(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;
}
