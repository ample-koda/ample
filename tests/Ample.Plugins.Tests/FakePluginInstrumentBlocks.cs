using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// A plugin instrument that speaks the contract and nothing else: every frame it makes has a value that follows a counter, and bus n (out2 is 0) is that value times
/// <see cref="AuxGain"/> times n + 1. It counts the blocks it was asked for and the note-ons it was sent; gated, it holds each block until the test lets it go.
/// </summary>
internal sealed class FakePluginInstrumentBlocks(int auxCount, int latency = 0, bool gated = false) : IPluginEffectBlocks
{
    private readonly SemaphoreSlim gate = new(0);
    private readonly SemaphoreSlim entered = new(0);
    private float[][] lastAux = [];
    private long frame;
    private int blocks;
    private int noteOns;
    private int disposeCalls;
    private int failAt;

    /// <inheritdoc/>
    public int Latency => latency;

    /// <inheritdoc/>
    public int Tail => 0;

    /// <inheritdoc/>
    public bool SharedEditor => false;

    /// <inheritdoc/>
    public IReadOnlyList<float[]> LastAux => Volatile.Read(ref lastAux);

    /// <inheritdoc/>
    public int AuxBuses => auxCount;

    /// <summary>Gets or sets the level of out2 relative to the main output.</summary>
    public float AuxGain { get; set; } = 0.5f;

    /// <summary>Gets how many blocks were asked for.</summary>
    public int Blocks => Volatile.Read(ref blocks);

    /// <summary>Gets how many note-on events were sent.</summary>
    public int NoteOns => Volatile.Read(ref noteOns);

    /// <summary>Gets how many times the plugin was ended.</summary>
    public int DisposeCalls => Volatile.Read(ref disposeCalls);

    /// <summary>Gets a value indicating whether the plugin was ended.</summary>
    public bool Disposed => DisposeCalls > 0;

    /// <summary>Makes the next block fail as a plugin that stopped answering does.</summary>
    public void FailNext() => Volatile.Write(ref failAt, 1);

    /// <summary>Lets blocks go (a gated plugin only).</summary>
    /// <param name="count">How many.</param>
    public void Let(int count) => gate.Release(count);

    /// <summary>Waits until one more block has been asked for.</summary>
    /// <returns>False when none came in twenty seconds.</returns>
    public Task<bool> NextAskedAsync() => entered.WaitAsync(TimeSpan.FromSeconds(20));

    /// <inheritdoc/>
    public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) =>
        ProcessAsync(frames, events, null, null, cancellationToken);

    /// <inheritdoc/>
    public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref blocks);
        foreach (JsonNode? e in events)
        {
            if (e?["type"]?.GetValue<string>() == "on") Interlocked.Increment(ref noteOns);
        }

        entered.Release();
        if (gated) await gate.WaitAsync(cancellationToken);
        if (Interlocked.Exchange(ref failAt, 0) != 0) throw new InvalidOperationException("the plugin did not answer");
        float[] output = new float[frames * 2];
        float[][] aux = [.. Enumerable.Range(0, auxCount).Select(_ => new float[frames * 2])];
        for (int i = 0; i < frames; i++)
        {
            float value = (float)(((frame + i) % 4000) + 1) / 8000f;
            output[i * 2] = value;
            output[(i * 2) + 1] = -value;
            for (int b = 0; b < aux.Length; b++)
            {
                aux[b][i * 2] = value * AuxGain * (b + 1);
                aux[b][(i * 2) + 1] = -value * AuxGain * (b + 1);
            }
        }

        frame += frames;
        Volatile.Write(ref lastAux, aux);
        return output;
    }

    /// <inheritdoc/>
    public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public void Dispose() => Interlocked.Increment(ref disposeCalls);
}
