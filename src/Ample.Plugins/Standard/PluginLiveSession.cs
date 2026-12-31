using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Standard;

/// <summary>What a running plugin of a block is keyed by: the song, the block, the plugin, its version and its bus layout. A change of any part is another plugin.</summary>
/// <param name="Document">A stable identity of the song (not its open tab).</param>
/// <param name="Block">The name of the block.</param>
/// <param name="PluginId">The plugin.</param>
/// <param name="Version">Its version.</param>
/// <param name="Buses">Its bus layout as text (for example <c>in:2,out:2,out:2</c>).</param>
internal readonly record struct PluginSessionKey(string Document, string Block, string PluginId, string Version, string Buses)
{
    /// <summary>The key of a plugin that plays the notes of a block, for whoever asks for it: the song, the keys and the window of the block.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The name of the block.</param>
    /// <param name="plugin">Its plugin, with the host the block gets.</param>
    /// <returns>The key.</returns>
    public static PluginSessionKey OfInstrument(string projectRoot, string block, InstalledPlugin plugin) =>
        new(projectRoot, block, plugin.PrintName, plugin.Version, "out:2");
}

/// <summary>The states of a <see cref="PluginLiveSession"/>.</summary>
internal enum PluginSessionState
{
    /// <summary>Made, not asked for a block yet.</summary>
    Created,

    /// <summary>Set up and idle.</summary>
    Ready,

    /// <summary>Asked for blocks.</summary>
    Running,

    /// <summary>Paused by the host: no block is asked for until it is resumed.</summary>
    Suspended,

    /// <summary>The plugin crashed, hung or gave something that is not audio; the block plays its take.</summary>
    Failed,

    /// <summary>Closed.</summary>
    Disposed,
}

/// <summary>
/// The one owner of the running plugin of a block: whoever plays it (the instrument twin, the effect twin) or edits it (the window) borrows it. It has one processing
/// owner (blocks are asked for one at a time, in the order of the calls), one queue of parameter changes that every writer feeds (a knob, a mapped controller, automation,
/// the plugin's own window) and that goes into the next block as <c>param</c> events, and it tells the Studio about each edit of the window so the song gets the value at
/// the end of the gesture.
/// </summary>
internal sealed class PluginLiveSession : IDisposable
{
    /// <summary>How many blocks long a call to the plugin may take before the plugin counts as hung.</summary>
    public const int HangBlocks = 20;

    private static readonly TimeSpan HangFloor = TimeSpan.FromMilliseconds(500);

    private readonly SemaphoreSlim turn = new(1, 1);
    private readonly Func<IPluginEffectBlocks>? restart;
    private readonly KeptValues lastValues = new();
    private IPluginEffectBlocks blocks;
    private int state;
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(1);

    private TaskCompletionSource? closing;   // a window that was told to close and has not said that it did
    private int editorOpen;
    private PluginWindowAnswer window = new();
    private string? failure;
    private byte[]? lastState;
    private long driverClaim;
    private int stateIsNew;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> turnedAt = new(StringComparer.Ordinal);
    private readonly object sending = new();   // a value takes its place and goes to the plugin and to the copy for the keys in one go, so the last one there is the newest
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> setHere = new(StringComparer.Ordinal);   // the last value came from the Studio, not from the window

    /// <summary>Gets the notes that go to the plugin: those of the song and of the keys.</summary>
    public PluginNotes Notes { get; } = new();

    /// <summary>Whether a knob of the window moved less than a second ago.</summary>
    /// <param name="key">The parameter.</param>
    /// <returns>True when it did.</returns>
    public bool TurnedLately(string key) =>
        turnedAt.TryGetValue(key, out long at) && System.Diagnostics.Stopwatch.GetElapsedTime(at) < TimeSpan.FromSeconds(1);

    /// <summary>Whether the last state that was read from the plugin, or loaded into it, is this one.</summary>
    /// <param name="state">The state.</param>
    /// <returns>True when loading it changes nothing.</returns>
    public bool HasState(byte[] state) => Volatile.Read(ref lastState) is { } last && last.AsSpan().SequenceEqual(state) && !StateIsNew;

    /// <summary>Loads a state into the running plugin.</summary>
    /// <param name="state">The state.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public async Task LoadStateAsync(byte[] state, CancellationToken cancellationToken)
    {
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is PluginSessionState.Failed or PluginSessionState.Disposed) return;
            long before = lastValues.Mark();
            if (!await blocks.SetStateAsync(state, cancellationToken).ConfigureAwait(false)) return;   // not sent, or an exception: all stays as it was
            Volatile.Write(ref lastState, state);
            lastValues.StateGiven(before);
            Changes.DropBefore(before);
            try
            {
                // a value of before stays when the plugin still says it: its state does not carry that one. A plugin that is busy says it with the next state
                if (await blocks.GetStateAsync(cancellationToken).ConfigureAwait(false) is { Length: > 0 }) Heard(Changes.Waiting());
            }
            catch (Exception ex) when (ex is AmpleException or IOException or ObjectDisposedException)
            {
                // it stopped right after the state was sent: made again it gets that state. The next block says that it stopped
            }
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Gives the plugin what the song says after an Undo or a typed line, also while nobody asks for a block.</summary>
    /// <param name="taken">The state and the values.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public async Task TakeAsync(PluginTaken taken, CancellationToken cancellationToken)
    {
        if (taken.State is { } state) await LoadStateAsync(state, cancellationToken).ConfigureAwait(false);
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is PluginSessionState.Failed or PluginSessionState.Disposed) return;
            foreach ((string key, double value) in taken.Values)
            {
                if (await blocks.SetParamAsync(key, value, cancellationToken).ConfigureAwait(false)) Follow(key, value);
                else SetParam(key, value);
            }
        }
        finally
        {
            turn.Release();
        }
    }

    // the plugin has the value: it is kept for a restart, and a copy for the keys hears of it
    private void Follow(string key, double value)
    {
        lastValues.Set(key, value);
        PluginFollow.Turned(Key.Document, Key.Block, key, value);
    }

    /// <summary>The song is about to ask for a block.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>True when the keys had the plugin since the last one.</returns>
    public async Task<bool> SongInAsync(CancellationToken cancellationToken)
    {
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);   // not between the question of the keys and their block
        try
        {
            return Notes.SongIn();
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>A new twin of the song takes the plugin: it starts from silence, but a key that is down plays on.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public async Task SongStartsAsync(CancellationToken cancellationToken)
    {
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is PluginSessionState.Failed or PluginSessionState.Disposed) return;
            if (Notes.SongStarts()) await blocks.ResetAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Gives the keys a block, when the song asks for none and a key sounds.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The sound, or null when the keys need none here.</returns>
    public async Task<float[]?> KeysBlockAsync(int frames, CancellationToken cancellationToken)
    {
        if (Notes.InSong) return null;
        if (!Notes.KeysNeed && !Notes.Window)
        {
            Notes.Idle();
            return null;
        }

        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is not (PluginSessionState.Ready or PluginSessionState.Running or PluginSessionState.Created) || Notes.InSong) return null;
            if (!Notes.KeysWant() && !Notes.Window) return null;
            (float[] audio, _) = await ProcessInTurnAsync(frames, [], null, null, PluginDriver.Keys, cancellationToken).ConfigureAwait(false);
            Notes.Heard(audio);
            return audio;
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Gets a value indicating whether the state changed since it was last read (a preset of the window that the song does not have yet).</summary>
    public bool StateIsNew => Volatile.Read(ref stateIsNew) != 0;

    /// <summary>Initializes a new instance of the <see cref="PluginLiveSession"/> class.</summary>
    /// <param name="key">What it is keyed by.</param>
    /// <param name="blocks">The running plugin.</param>
    /// <param name="restart">Starts the plugin again with what the block was made with, or null when it cannot be started again.</param>
    public PluginLiveSession(PluginSessionKey key, IPluginEffectBlocks blocks, Func<IPluginEffectBlocks>? restart = null)
    {
        Key = key;
        this.blocks = blocks ?? throw new ArgumentNullException(nameof(blocks));
        this.restart = restart;
        state = (int)PluginSessionState.Ready;
        blocks.Notice += OnNotice;
    }

    /// <summary>Raised once when the plugin stopped ("plugin stopped: <c>reason</c>") and once when it runs again ("plugin restarted"). Not on the audio thread.</summary>
    public event Action<string>? Said;

    /// <summary>Raised when the window in the rendering process changed size: width and height in pixels. Not on the audio thread.</summary>
    public event Action<int, int>? EditorSized;

    /// <summary>Gets the size the open window last told, or null: a frame that listens a moment later asks here.</summary>
    public (int Width, int Height)? EditorSize { get; private set; }

    /// <summary>Raised when the plugin in the rendering process says its state changed (its window changed something). Not on the audio thread.</summary>
    public event Action? EditorStateChanged;

    /// <summary>Asks the plugin in the rendering process for its state (what the window made).</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The state, or null when the plugin has none.</returns>
    public async Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => (await StateForKeysAsync(cancellationToken).ConfigureAwait(false)).State;

    /// <summary>As <see cref="GetStateAsync"/>, with the parameters the state does not hold yet: set by the Studio, and waiting for the
    /// next block (while the song stands still nobody asks for one).</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The state and the keys.</returns>
    internal async Task<(byte[]? State, IReadOnlySet<string> Waiting)> StateForKeysAsync(CancellationToken cancellationToken)
    {
        PluginAnswer answer = await AnswerAsync(cancellationToken).ConfigureAwait(false);
        return (answer.State, answer.Waiting);
    }

    /// <summary>As the one above, with what every knob says.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The answer.</returns>
    internal async Task<PluginAnswer> AnswerAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (await StateOnceAsync(cancellationToken).ConfigureAwait(false) is { } answer) return answer;
            await Task.Delay(StateAgain, cancellationToken).ConfigureAwait(false);   // not while the turn is held: the blocks go on
        }
    }

    /// <summary>How long after a busy answer a plugin is asked for its state again.</summary>
    internal static readonly TimeSpan StateAgain = TimeSpan.FromSeconds(1);

    // the plugin gave its state and its values; what waits here or there is newer
    private void Heard(HashSet<string> untaken)
    {
        untaken.UnionWith(blocks.LastUntaken);
        IReadOnlyDictionary<string, double> said = blocks.LastValues;
        lastValues.Said(key => said.TryGetValue(key, out double value) ? value : null, untaken.Contains);
    }

    // null when the plugin is busy (a menu of it is open)
    private async Task<PluginAnswer?> StateOnceAsync(CancellationToken cancellationToken)
    {
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Volatile.Write(ref stateIsNew, 0);   // before the question: a change while it is answered counts again
            HashSet<string> waiting = Changes.Waiting();
            HashSet<string> untaken = [.. waiting];
            waiting.IntersectWith(setHere.Keys);   // a turn of its own window that waits is older than the preset the window chose
            byte[]? read = await blocks.GetStateAsync(cancellationToken).ConfigureAwait(false);
            if (blocks.StateBusy)
            {
                Volatile.Write(ref stateIsNew, 1);   // still not read
                return null;
            }

            if (read is { Length: > 0 })
            {
                Volatile.Write(ref lastState, read);   // kept for a restart: the state the window made comes back with the plugin
                untaken.UnionWith(Changes.Waiting());   // also what came while the plugin answered
                Heard(untaken);
            }

            return new PluginAnswer(read, blocks.LastValues, waiting);
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Raised when the window in the rendering process was closed (by the person, the plugin or a failed open). Not on the audio thread.</summary>
    public event Action? EditorClosed;

    /// <summary>Gets whether the plugin's window is open in the process that renders: its edits then reach the processor there and are only reported.</summary>
    public bool EditorInProcess => SharedEditor && Volatile.Read(ref editorOpen) != 0;

    /// <summary>
    /// Opens the plugin's own window in the process that renders. False when this plugin does not do that (the caller opens the window process); then nothing changed
    /// and the edits of that window are queued as before.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="owner">The owner window or the parent of an embedded window.</param>
    /// <param name="embedded">Whether the window is a child of the owner.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Whether the window opens in the rendering process.</returns>
    public async Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken)
    {
        if (!SharedEditor || State is PluginSessionState.Failed or PluginSessionState.Disposed) return false;
        // the window before this one is still closing: its last word must not be taken for one of the new window
        if (Volatile.Read(ref closing) is { } gone) await Task.WhenAny(gone.Task, Task.Delay(CloseWait, cancellationToken)).ConfigureAwait(false);
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EditorSize = null;
            Volatile.Write(ref window, new PluginWindowAnswer());   // before the question: the answer can come at once
            Volatile.Write(ref editorOpen, 1);   // before the question too: a window that closes at once is not open afterwards
            Notes.Window = true;
            if (await blocks.OpenEditorAsync(title, owner, embedded, cancellationToken).ConfigureAwait(false)) return true;
            NoEditor();
            return false;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or ObjectDisposedException)
        {
            NoEditor();
            return false;
        }
        finally
        {
            turn.Release();
        }

        void NoEditor()
        {
            Volatile.Write(ref editorOpen, 0);
            Notes.Window = false;
        }
    }

    /// <summary>Gets what the plugin says about the window it was last asked for.</summary>
    public PluginWindowAnswer Window => Volatile.Read(ref window);

    /// <summary>Closes the window of the rendering process.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public async Task CloseEditorAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref editorOpen, 0) == 0) return;
        Notes.Window = false;
        Volatile.Write(ref closing, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await blocks.CloseEditorAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or ObjectDisposedException)
        {
            // the process is gone, and its window with it
        }
        finally
        {
            turn.Release();
        }
    }

    // what the plugin says between two answers: the edits of its window and the life of it
    private void OnNotice(JsonObject notice)
    {
        string type = notice["type"] is JsonValue t && t.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;
        Window.Hear(type);
        switch (type)
        {
            case "edited":
                string id = notice["id"] is JsonValue i && i.TryGetValue(out string? text) ? text ?? string.Empty : string.Empty;
                double? value = notice["value"] is JsonValue v && v.TryGetValue(out double d) ? d : null;
                string gesture = notice["gesture"] is JsonValue g && g.TryGetValue(out string? how) ? how ?? string.Empty : string.Empty;
                WindowEdited(id, value, gesture);
                break;
            case "stateDirty":
                Volatile.Write(ref stateIsNew, 1);
                PluginFollow.StateChanged(Key.Document, Key.Block, StateForKeysAsync);
                EditorStateChanged?.Invoke();
                break;
            case "gui.size":
                (int Width, int Height) size = (Number(notice, "width"), Number(notice, "height"));
                EditorSize = size;
                EditorSized?.Invoke(size.Width, size.Height);
                break;
            case "gui.closed":
                Volatile.Write(ref editorOpen, 0);
                Notes.Window = false;
                Interlocked.Exchange(ref closing, null)?.TrySetResult();
                EditorClosed?.Invoke();
                break;
        }
    }

    private static int Number(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out double d) ? (int)d : 0;

    /// <summary>Gets or sets how long one call to the plugin may take before it counts as hung and the session fails.</summary>
    public TimeSpan HangAfter { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets whether the plugin can be started again after a failure.</summary>
    public bool CanRestart => restart is not null;

    /// <summary>The longest one call may take: <see cref="HangBlocks"/> blocks of audio, and never less than half a second (the first call of a plugin is slow).</summary>
    /// <param name="frames">The frames of a block.</param>
    /// <param name="sampleRate">The rate.</param>
    /// <returns>The limit.</returns>
    public static TimeSpan HangLimit(int frames, int sampleRate)
    {
        TimeSpan scaled = TimeSpan.FromSeconds((double)HangBlocks * frames / Math.Max(1, sampleRate));
        return scaled > HangFloor ? scaled : HangFloor;
    }

    /// <summary>Raised when the window moved a parameter: the key, the value in the plugin's unit and begin, change or end of the gesture. Not on the audio thread.</summary>
    public event Action<string, double?, string>? Edited;

    /// <summary>Gets what it is keyed by.</summary>
    public PluginSessionKey Key { get; }

    /// <summary>Gets the state.</summary>
    public PluginSessionState State => (PluginSessionState)Volatile.Read(ref state);

    /// <summary>Gets why the session failed, or null.</summary>
    public string? Failure => Volatile.Read(ref failure);

    /// <summary>Gets the frames the output is behind the input.</summary>
    public int Latency => blocks.Latency;

    /// <summary>Gets the frames of tail the plugin says it has.</summary>
    public int Tail => blocks.Tail;

    /// <summary>Gets whether the window is opened by the process that renders: its edits then reach the processor inside that process.</summary>
    public bool SharedEditor => blocks.SharedEditor;

    /// <summary>Gets the audio of the extra output buses of the last block.</summary>
    public IReadOnlyList<float[]> LastAux => blocks.LastAux;

    /// <summary>Gets how many extra output buses (out2 and on) the plugin has.</summary>
    public int AuxBuses => blocks.AuxBuses;

    /// <summary>Makes the caller the one driver that pumps this session: an older driver is retired (its next block is refused, it ends without failing).</summary>
    /// <returns>The number of the claim.</returns>
    public long ClaimDriver() => Interlocked.Increment(ref driverClaim);

    /// <summary>Gets whether a claim is still the newest (the driver of it may pump).</summary>
    /// <param name="claim">The number <see cref="ClaimDriver"/> gave.</param>
    /// <returns>True for the newest driver.</returns>
    public bool IsDriver(long claim) => Volatile.Read(ref driverClaim) == claim;

    /// <summary>Gets the queue of parameter changes that goes into the next block.</summary>
    public PluginParamChanges Changes { get; } = new();

    /// <summary>Queues the new value of a parameter from any thread.</summary>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value in the plugin's unit.</param>
    /// <returns>True: the newest value of a parameter is never dropped.</returns>
    public bool SetParam(string key, double value)
    {
        lock (sending) Send(key, value, lastValues.Set(key, value));
        return true;
    }

    /// <summary>Takes the next place in the order of values and states, for a value that waits until its session is known.</summary>
    /// <returns>The place.</returns>
    internal static long NextPlace() => Glue.KeptValues.Next();

    /// <summary>As the one above, for a value that was set before this session was known: it goes in at the place it had, so not over a newer value or a newer state.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <param name="place">What <see cref="NextPlace"/> gave when it was set.</param>
    internal void SetEarlier(string key, double value, long place)
    {
        lock (sending)
        {
            if (lastValues.SetEarlier(key, value, place)) Send(key, value, place);
        }
    }

    /// <summary>The plugin was started from the text of the song as it was at a place in the order: what was set before that is in it, or older.</summary>
    /// <param name="place">What <see cref="NextPlace"/> gave before the text was read.</param>
    internal void StartedFrom(long place)
    {
        lastValues.StateGiven(place);
        Changes.DropBefore(place);
    }

    /// <summary>Gets or sets what runs between the place of a value and its way to the plugin (for the tests).</summary>
    internal Action? BeforeSend { get; set; }

    private void Send(string key, double value, long place)
    {
        BeforeSend?.Invoke();
        setHere[key] = 0;
        PluginFollow.Turned(Key.Document, Key.Block, key, value);
        Changes.Write(key, value, place);
    }

    /// <summary>
    /// Takes an edit of the plugin's own window. With a window in another process (<see cref="SharedEditor"/> false) the value is also queued for the processor; with the window
    /// in the process that renders, the plugin has already applied it there and queuing it again would apply it twice. Either way the Studio is told.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value, or null when only the hand took the knob or let it go: that says nothing about its place.</param>
    /// <param name="gesture">begin, change or end.</param>
    public void WindowEdited(string key, double? value, string gesture)
    {
        // an edit that comes after the end of the session is dropped: nobody plays it and nobody listens
        if (State is PluginSessionState.Disposed) return;
        if (value is { } place)
        {
            lock (sending)
            {
                long at = lastValues.Set(key, place, taken: EditorInProcess);
                BeforeSend?.Invoke();
                setHere.TryRemove(key, out _);
                turnedAt[key] = System.Diagnostics.Stopwatch.GetTimestamp();
                PluginFollow.Turned(Key.Document, Key.Block, key, place);
                if (!EditorInProcess) Changes.Write(key, place, at);
            }
        }

        Edited?.Invoke(key, value, gesture);
    }

    /// <summary>Stops asking for blocks until <see cref="Resume"/>.</summary>
    public void Suspend() => Move(PluginSessionState.Suspended, [PluginSessionState.Ready, PluginSessionState.Running]);

    /// <summary>Goes on asking for blocks.</summary>
    public void Resume() => Move(PluginSessionState.Ready, [PluginSessionState.Suspended]);

    /// <summary>Renders one block. One at a time: a second caller waits for the first. The waiting parameter changes go in front of the events, in the order they came.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="events">The events of the block (changes of parameters are put in front of them).</param>
    /// <param name="input">Interleaved stereo input, or null.</param>
    /// <param name="key">Interleaved stereo key, or null.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Interleaved stereo audio.</returns>
    public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        => (await ProcessWithAuxAsync(frames, events, input, key, cancellationToken).ConfigureAwait(false)).Audio;

    /// <summary>
    /// Renders one block like <see cref="ProcessAsync"/> and gives the extra outputs of that same block, read while this caller still holds the turn (a later caller of the
    /// session cannot have replaced them).
    /// </summary>
    /// <param name="frames">The frames.</param>
    /// <param name="events">The events of the block.</param>
    /// <param name="input">Interleaved stereo input, or null.</param>
    /// <param name="key">Interleaved stereo key, or null.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <param name="who">Who asks: the song or the keys; null when nobody shares the plugin.</param>
    /// <returns>The main audio and the audio of the extra outputs.</returns>
    public async Task<(float[] Audio, IReadOnlyList<float[]> Aux)> ProcessWithAuxAsync(
        int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken, PluginDriver? who = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ProcessInTurnAsync(frames, events, input, key, who, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    private async Task<(float[] Audio, IReadOnlyList<float[]> Aux)> ProcessInTurnAsync(
        int frames, JsonArray events, float[]? input, float[]? key, PluginDriver? who, CancellationToken cancellationToken)
    {
        PluginSessionState now = State;
        if (now == PluginSessionState.Failed) throw new AmpleException("AMP5270", Failure ?? "The plugin stopped.");
        if (now is PluginSessionState.Disposed or PluginSessionState.Suspended) throw new InvalidOperationException("The plugin session is not running.");
        TellTurns(events);
        if (who is { } driver) events = Notes.Merge(events, driver, frames);
        int at = 0;
        long begun = lastValues.Mark();
        while (Changes.TryRead(out string id, out double value)) events.Insert(at++, new JsonObject { ["at"] = 0, ["type"] = "param", ["id"] = id, ["value"] = value });
        Volatile.Write(ref state, (int)PluginSessionState.Running);
        float[] audio;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            Task<float[]> work = blocks.ProcessAsync(frames, events, input, key, limit.Token);
            if (!await AnsweredAsync(work, HangAfter).ConfigureAwait(false)) await limit.CancelAsync().ConfigureAwait(false);
            audio = await work.ConfigureAwait(false);
            lastValues.BlockRan(begun);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && limit.IsCancellationRequested)
        {
            Fail(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"plugin stopped: no answer in {(int)HangAfter.TotalMilliseconds} ms"));
            throw new AmpleException("AMP5270", Failure ?? "The plugin stopped.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // any other fault of the plugin (known or not) fails the session: the twins play their fallback and a restart can follow
            Fail("plugin stopped: " + ex.Message);
            throw;
        }

        // a value that is not a number means the plugin is broken: the block plays its take
        foreach (float sample in audio)
        {
            if (float.IsFinite(sample)) continue;
            Fail("plugin stopped: it gave a value that is not a number");
            throw new AmpleException("AMP5270", Failure ?? "The plugin stopped.");
        }

        return (audio, blocks.LastAux);
    }

    // The answer of a plugin is read on the thread pool. When AMPLE keeps all its threads busy the answer waits there, and that is not the plugin's fault: the patience is
    // counted in small steps that need the pool as well, so a pool that is late makes the count late
    private const int PatienceSteps = 20;

    internal static async Task<bool> AnsweredAsync(Task work, TimeSpan patience)
    {
        if (work.IsCompleted) return true;
        for (int i = 0; i < PatienceSteps; i++)
        {
            if (await Task.WhenAny(work, Task.Delay(patience / PatienceSteps)).ConfigureAwait(false) == work) return true;
            await Task.Yield();
        }

        return work.IsCompleted;
    }

    // a knob of the Studio comes with the events of the twin of the song: a copy for the keys hears of it too
    private void TellTurns(JsonArray events)
    {
        foreach (JsonNode? e in events)
        {
            if (e is not JsonObject turn || turn["type"] is not JsonValue type || !type.TryGetValue(out string? what) || what != "param") continue;
            if (turn["id"] is not JsonValue id || !id.TryGetValue(out string? key) || key is null) continue;
            if (turn["value"] is JsonValue value && value.TryGetValue(out double to)) PluginFollow.Turned(Key.Document, Key.Block, key, to);
        }
    }

    /// <summary>Tells the plugin to forget what rings (a seek, a stop). Waits for the block in hand.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is PluginSessionState.Failed or PluginSessionState.Disposed) return;
            await blocks.ResetAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>
    /// Starts the plugin again after a failure (a new process made the way the first one was), puts the last values of its parameters in front of the next block and goes
    /// on. The last state the host read (<see cref="GetStateAsync"/>) is loaded into it first; what the window made after that read is lost.
    /// </summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>True when it runs again; false when it cannot be started (the reason is in <see cref="Failure"/>) or was not failed.</returns>
    public async Task<bool> TryRestartAsync(CancellationToken cancellationToken)
    {
        if (restart is null) return false;
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State != PluginSessionState.Failed) return false;
            IPluginEffectBlocks fresh;
            try
            {
                fresh = await Task.Run(restart, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Volatile.Write(ref failure, "plugin stopped: it did not start again: " + ex.Message);
                return false;
            }

            IPluginEffectBlocks old = Interlocked.Exchange(ref blocks, fresh);
            old.Notice -= OnNotice;
            fresh.Notice += OnNotice;
            Volatile.Write(ref editorOpen, 0);   // the window of the old process went with it
            old.Dispose();
            // the state the window made after the block was set up goes in first, then the last values (they are newer than what the state holds)
            if (Volatile.Read(ref lastState) is { } kept)
            {
                try
                {
                    await fresh.SetStateAsync(kept, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is AmpleException or IOException or ObjectDisposedException)
                {
                    // the new plugin ended while it took the state: the session stays failed and the next try replaces it
                    Volatile.Write(ref failure, "plugin stopped: it did not start again: " + ex.Message);
                    return false;
                }
            }

            lastValues.Again();
            foreach ((string id, double value) in lastValues.Now) Changes.Write(id, value, lastValues.Mark());
            if (Interlocked.CompareExchange(ref state, (int)PluginSessionState.Ready, (int)PluginSessionState.Failed) != (int)PluginSessionState.Failed)
            {
                fresh.Dispose();   // the session was closed while the plugin started
                return false;
            }

            Volatile.Write(ref failure, null);
            Said?.Invoke("plugin restarted");
            return true;
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Ends the plugin.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref state, (int)PluginSessionState.Disposed) == (int)PluginSessionState.Disposed) return;
        blocks.Dispose();
        Window.Gone();
    }

    private void Fail(string why)
    {
        // a block that was in flight when the session was closed ends with an error: that must not bring a closed session back as failed (it would be started again)
        int seen;
        do
        {
            seen = Volatile.Read(ref state);
            if (seen == (int)PluginSessionState.Disposed) return;
        }
        while (Interlocked.CompareExchange(ref state, (int)PluginSessionState.Failed, seen) != seen);
        Volatile.Write(ref failure, why);
        Window.Gone();
        Said?.Invoke(why);
    }

    private void Move(PluginSessionState to, PluginSessionState[] from)
    {
        int now = Volatile.Read(ref state);
        if (from.Any(s => (int)s == now)) Interlocked.CompareExchange(ref state, (int)to, now);
    }
}

/// <summary>A session as the blocks of a pump that does not own it (the instrument twin): a block is a block of the session, and ending the pump leaves the plugin running.</summary>
/// <param name="Session">The borrowed session.</param>
internal sealed record SessionBlocks(PluginLiveSession Session) : IPluginBlocks
{
    /// <inheritdoc/>
    public int Latency => Session.Latency;

    /// <inheritdoc/>
    public async Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken)
    {
        if (Retired) throw new OperationCanceledException("a newer twin pumps this plugin");
        (float[] audio, IReadOnlyList<float[]> aux) = await Session.ProcessWithAuxAsync(frames, events, null, null, cancellationToken, PluginDriver.Song).ConfigureAwait(false);
        LastAux = aux;   // read under the turn: the extra outputs of this block, not of a block another caller of the session made after it
        return audio;
    }

    /// <summary>Gets the number of this pump's claim on the session (one driver at a time).</summary>
    public long Claim { get; } = Session.ClaimDriver();

    /// <summary>Gets whether a newer twin took over the session: this pump ends.</summary>
    public bool Retired => !Session.IsDriver(Claim);

    /// <summary>Gets the extra outputs of the last block this pump made.</summary>
    public IReadOnlyList<float[]> LastAux { get; private set; } = [];

    /// <inheritdoc/>
    public void Dispose()
    {
        // borrowed: the set of sessions ends the plugin
        if (!Retired) Session.Notes.SongOut();
    }
}

/// <summary>
/// The sessions of one open project (made by its host, never a static: another project has its own set). A block gets one session at a time: asking for another plugin,
/// version or bus layout of the same block closes the old one, and so does removing the block or closing the song.
/// </summary>
internal sealed class PluginLiveSessions : IDisposable
{
    // The running plugins of each open project, by its folder. A set of resources, not a policy: nothing in it changes how a project plays (Safe mode is read from the
    // project each time a twin is made), and the host of a closed project ends its sessions with Forget.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PluginLiveSessions> Projects = new(StringComparer.OrdinalIgnoreCase);

    private readonly object gate = new();
    private readonly object startGate = new();
    private readonly Dictionary<(string Document, string Block), PluginLiveSession> open = [];
    private bool disposed;
    private int watched;

    /// <summary>Ends the running plugins of every open project (the program closes).</summary>
    public static void CloseAll()
    {
        foreach (string root in Projects.Keys.ToList()) Forget(root);
    }

    /// <summary>Gets the sessions of a project (made at the first ask).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The set.</returns>
    public static PluginLiveSessions For(string projectRoot) => Projects.GetOrAdd(Normal(projectRoot), _ => new PluginLiveSessions());

    // two spellings of one folder (a trailing separator, a "." or ".." part) are one project: one set of plugins, closed once
    private static string Normal(string projectRoot) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));

    /// <summary>Ends the running plugins of a project (it was closed).</summary>
    /// <param name="projectRoot">The project folder.</param>
    public static void Forget(string projectRoot)
    {
        if (Projects.TryRemove(Normal(projectRoot), out PluginLiveSessions? sessions)) sessions.Dispose();
    }

    /// <summary>
    /// The one place where a window finds the session of its block: the running plugin of that block in that project, or null when nothing plays it. The window of
    /// a block borrows nothing and starts nothing; it only reports its edits to what is already there.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The name of the block.</param>
    /// <returns>The session, or null.</returns>
    public static PluginLiveSession? FindFor(string projectRoot, string block) =>
        Projects.TryGetValue(Normal(projectRoot), out PluginLiveSessions? set) ? set.Find(projectRoot, block) : null;

    /// <summary>Finds the open session of a block (the song is keyed by the project folder), or null.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The session, or null.</returns>
    public PluginLiveSession? Find(string document, string block)
    {
        lock (gate) return open.TryGetValue((document, block), out PluginLiveSession? have) ? have : null;
    }

    /// <summary>Raised with the block and one line when a plugin of the project stopped or runs again. Not on the audio thread.</summary>
    public event Action<string, string>? Said;

    /// <summary>Says one line about a plugin of the project.</summary>
    /// <param name="block">The block.</param>
    /// <param name="line">The line.</param>
    public void Say(string block, string line) => Said?.Invoke(block, line);

    /// <summary>Marks the set as listened to by the host (the first call says true), so a host that asks again does not subscribe twice.</summary>
    /// <returns>True the first time.</returns>
    public bool TryWatch() => Interlocked.Exchange(ref watched, 1) == 0;

    /// <summary>Gets how many sessions are open.</summary>
    public int Count
    {
        get
        {
            lock (gate) return open.Count;
        }
    }

    /// <summary>Finds the session of a key, or makes it (the plugin starts only for a key nobody has open).</summary>
    /// <param name="key">What it is keyed by.</param>
    /// <param name="make">Starts the plugin; called under the lock of the set, so two askers never start two.</param>
    /// <returns>The session, shared with whoever else asked for the same key.</returns>
    public PluginLiveSession Acquire(PluginSessionKey key, Func<IPluginEffectBlocks> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        PluginLiveSession? replaced;
        PluginLiveSession session;
        (string, string) at = (key.Document, key.Block);
        // starting a plugin takes seconds: starts are one at a time (two askers of one key never start two), but the lock that Find, Count and Close take is not held meanwhile
        lock (startGate)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (open.TryGetValue(at, out PluginLiveSession? have) && have.Key == key && have.State is not (PluginSessionState.Failed or PluginSessionState.Disposed)) return have;
            }

            IPluginEffectBlocks made = make();
            lock (gate)
            {
                if (disposed)
                {
                    made.Dispose();
                    throw new ObjectDisposedException(nameof(PluginLiveSessions));
                }

                open.TryGetValue(at, out replaced);
                session = new PluginLiveSession(key, made, make);
                string block = key.Block;
                session.Said += line => Said?.Invoke(block, line);
                open[at] = session;
            }
        }

        replaced?.Dispose();
        return session;
    }

    /// <summary>Closes the session of a block (it was removed).</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    public void Close(string document, string block)
    {
        PluginLiveSession? gone;
        lock (gate)
        {
            if (!open.Remove((document, block), out gone)) return;
        }

        gone.Dispose();
    }

    /// <summary>Closes every session of a song (it was closed).</summary>
    /// <param name="document">The song.</param>
    public void CloseDocument(string document)
    {
        List<PluginLiveSession> gone;
        lock (gate)
        {
            gone = [.. open.Where(p => p.Key.Document == document).Select(p => p.Value)];
            foreach ((string, string) at in open.Keys.Where(k => k.Document == document).ToList()) open.Remove(at);
        }

        foreach (PluginLiveSession session in gone) session.Dispose();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        List<PluginLiveSession> gone;
        lock (gate)
        {
            disposed = true;
            gone = [.. open.Values];
            open.Clear();
        }

        foreach (PluginLiveSession session in gone) session.Dispose();
    }
}
