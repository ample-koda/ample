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

    /// <summary>Gets the state that was loaded into the plugin, or null.</summary>
    public byte[]? LoadedState { get; private set; }

    /// <inheritdoc/>
    public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => Task.FromResult(State);

    /// <inheritdoc/>
    public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken)
    {
        LoadedState = state;
        return Task.FromResult(true);
    }

    /// <summary>Gets or sets whether the next block's output holds a NaN.</summary>
    public bool BreakNext { get; set; }

    /// <summary>Gets or sets what the next block throws instead of an answer (once), or null.</summary>
    public Exception? ThrowNext { get; set; }

    /// <summary>Gets or sets a gate: while it is set and not completed, a block waits for it and ignores every cancellation (a plugin that hangs for good).</summary>
    public TaskCompletionSource? HangUntil { get; set; }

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

            if (HangUntil is { } gate) await gate.Task;
            await Task.Delay(1, cancellationToken);   // a block takes a moment: two at once would overlap here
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
        delay.Clear();
        foreach (float zero in Enumerable.Repeat(0f, latency * 2)) delay.Enqueue(zero);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose() => Interlocked.Exchange(ref disposed, 1);
}
