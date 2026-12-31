using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// A plugin effect that speaks the contract and nothing else: its output is its input times <see cref="Gain"/>, <see cref="Latency"/> frames late, with a tail and an editor
/// flag it reports. It records the events, the keys and the resets it was given, and how many blocks ran at once.
/// </summary>
internal sealed class FakePluginEffectBlocks(int latency, double gain = 0.5, bool sharedEditor = false, int tail = 0) : IPluginEffectBlocks
{
    private readonly Queue<float> delay = new(Enumerable.Repeat(0f, latency * 2));
    private readonly List<JsonArray> events = [];
    private readonly List<float[]> keys = [];
    private float[][] lastAux = [];
    private int running;
    private int resets;
    private int mostAtOnce;
    private int disposed;

    /// <inheritdoc/>
    public int Latency => latency;

    /// <inheritdoc/>
    public int Tail => tail;

    /// <inheritdoc/>
    public bool SharedEditor => sharedEditor;

    /// <inheritdoc/>
    public IReadOnlyList<float[]> LastAux => Volatile.Read(ref lastAux);

    /// <summary>Gets or sets how many extra output buses the plugin has. Bus n (out2 is 1) gives the delayed input times <see cref="AuxGain"/> times n.</summary>
    public int AuxCount { get; set; }

    /// <summary>Gets or sets the level of the first extra output relative to the delayed input.</summary>
    public double AuxGain { get; set; } = 0.25;

    /// <inheritdoc/>
    public int AuxBuses => AuxCount;

    /// <summary>Gets or sets the output times this.</summary>
    public double Gain { get; set; } = gain;

    /// <inheritdoc/>
    public event Action<JsonObject>? Notice;

    /// <summary>Gets or sets whether the plugin refuses to open its window in this process.</summary>
    public bool RefuseEditor { get; set; }

    /// <summary>Sends a notice as the glue would between two answers.</summary>
    /// <param name="notice">The message.</param>
    public void Say(JsonObject notice) => Notice?.Invoke(notice);

    /// <inheritdoc/>
    public Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken) => Task.FromResult(sharedEditor && !RefuseEditor);

    /// <inheritdoc/>
    public Task CloseEditorAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Gets or sets the state the plugin gives when it is asked for one.</summary>
    public byte[]? State { get; set; }

    /// <summary>Gets or sets what every knob says when the plugin is asked for its state.</summary>
    public Dictionary<string, double> Says { get; set; } = [];

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, double> LastValues => Says;

    /// <summary>Gets the state that was loaded into the plugin, or null.</summary>
    public byte[]? LoadedState { get; private set; }

    /// <inheritdoc/>
    public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken)
    {
        StateBusy = BusyAnswers > 0;
        if (StateBusy) BusyAnswers--;
        return Task.FromResult(StateBusy ? null : State);
    }

    /// <summary>Gets or sets how many questions for the state still find the plugin busy.</summary>
    public int BusyAnswers { get; set; }

    /// <inheritdoc/>
    public bool StateBusy { get; private set; }

    /// <inheritdoc/>
    public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken)
    {
        LoadedState = state;
        return Task.FromResult(true);
    }

    /// <summary>Gets or sets whether the plugin takes a value without a block.</summary>
    public bool TakesParams { get; set; }

    /// <summary>Gets what it took without a block, in order.</summary>
    public List<(string Key, double Value)> Taken { get; } = [];

    /// <inheritdoc/>
    public Task<bool> SetParamAsync(string key, double value, CancellationToken cancellationToken)
    {
        if (TakesParams) Taken.Add((key, value));
        return Task.FromResult(TakesParams);
    }

    /// <summary>Gets or sets whether the next block's output holds a NaN.</summary>
    public bool BreakNext { get; set; }

    /// <summary>Gets or sets what the next block throws instead of an answer (once), or null.</summary>
    public Exception? ThrowNext { get; set; }

    /// <summary>Gets or sets a gate: while it is set and not completed, a block waits for it and ignores every cancellation (a plugin that hangs for good).</summary>
    public TaskCompletionSource? HangUntil { get; set; }

    /// <summary>Gets what is done when a block that waits for <see cref="HangUntil"/> is cancelled.</summary>
    public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets or sets how often an answer goes through the thread pool, as one of a real plugin does when it is read.</summary>
    public int Hops { get; set; }

    /// <summary>Gets or sets the latency it says when it got other values; null: it cannot say it.</summary>
    public int? SettledLatency { get; set; }

    /// <summary>Gets the resets and the other values it got, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Gets the values it got while it played on, in order.</summary>
    public List<Dictionary<string, double>> Settled { get; } = [];

    /// <inheritdoc/>
    public Task<int?> SettleAsync(IReadOnlyDictionary<string, double> values, bool unplayed, CancellationToken cancellationToken)
    {
        Settled.Add(new(values));
        Calls.Add(unplayed ? "settle at its start" : "settle");
        return Task.FromResult(SettledLatency);
    }

    /// <summary>Gets how many resets were asked for.</summary>
    public int Resets => Volatile.Read(ref resets);

    /// <summary>Gets the most blocks that ran at the same moment.</summary>
    public int MostAtOnce => Volatile.Read(ref mostAtOnce);

    /// <summary>Gets whether the plugin was ended.</summary>
    public bool Disposed => Volatile.Read(ref disposed) != 0;

    /// <summary>Gets a copy of the events of every block, in order.</summary>
    public IReadOnlyList<JsonArray> Events
    {
        get
        {
            lock (events) return [.. events.Select(e => (JsonArray)JsonNode.Parse(e.ToJsonString())!)];
        }
    }

    /// <summary>Gets a copy of the key of every block that had one.</summary>
    public IReadOnlyList<float[]> Keys
    {
        get
        {
            lock (keys) return [.. keys];
        }
    }

    // a block takes a moment, on a thread of its own: on the shared pool a busy test run is late with it, and the session then calls this plugin hung (PLA-1)
    private static Task MomentAsync(CancellationToken cancellationToken) =>
        Task.Factory.StartNew(() => Thread.Sleep(1), cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);   // test-pattern-ok: how long a block takes, not a wait for a result

    /// <inheritdoc/>
    public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

    /// <inheritdoc/>
    public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
    {
        int now = Interlocked.Increment(ref running);
        int seen;
        while (now > (seen = Volatile.Read(ref mostAtOnce)) && Interlocked.CompareExchange(ref mostAtOnce, now, seen) != seen)
        {
            // another thread raised it first: look again
        }

        try
        {
            lock (this.events) this.events.Add((JsonArray)JsonNode.Parse(events.ToJsonString())!);
            if (key is not null)
            {
                lock (keys) keys.Add((float[])key.Clone());
            }

            if (ThrowNext is { } boom)
            {
                ThrowNext = null;
                throw boom;
            }

            if (HangUntil is { } gate)
            {
                await using CancellationTokenRegistration told = cancellationToken.Register(() => Cancelled.TrySetResult());
                await gate.Task;
            }

            for (int i = 0; i < Hops; i++)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
            }

            await MomentAsync(cancellationToken).ConfigureAwait(false);   // two at once would overlap here
            float[] output = new float[frames * 2];
            float[][] aux = [.. Enumerable.Range(0, AuxCount).Select(_ => new float[frames * 2])];
            for (int i = 0; i < frames * 2; i++)
            {
                delay.Enqueue(input?[i] ?? 0f);
                float late = delay.Dequeue();
                output[i] = (float)(late * Gain);
                for (int b = 0; b < aux.Length; b++) aux[b][i] = (float)(late * AuxGain * (b + 1));
            }

            Volatile.Write(ref lastAux, aux);

            if (BreakNext)
            {
                BreakNext = false;
                output[0] = float.NaN;
            }

            return output;
        }
        finally
        {
            Interlocked.Decrement(ref running);
        }
    }

    /// <inheritdoc/>
    public Task ResetAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref resets);
        Calls.Add("reset");
        delay.Clear();
        foreach (float zero in Enumerable.Repeat(0f, latency * 2)) delay.Enqueue(zero);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose() => Interlocked.Exchange(ref disposed, 1);
}
