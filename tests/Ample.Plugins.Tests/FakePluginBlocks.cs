using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>A transport for the pump of a live plugin that records every block it is asked for; gated, it holds each block until the test lets it go.</summary>
internal sealed class FakePluginBlocks(bool gated) : IPluginBlocks
{
    private readonly SemaphoreSlim gate = new(0);
    private readonly SemaphoreSlim entered = new(0);
    private readonly List<(int Frames, JsonArray Events)> calls = [];

    /// <inheritdoc/>
    public int Latency => 0;

    /// <summary>Gets a copy of the blocks asked for so far, in order.</summary>
    public IReadOnlyList<(int Frames, JsonArray Events)> Calls
    {
        get
        {
            lock (calls) return [.. calls];
        }
    }

    /// <summary>Lets blocks go (a gated transport only).</summary>
    /// <param name="count">How many.</param>
    public void Let(int count) => gate.Release(count);

    /// <summary>Waits until one more block has been asked for.</summary>
    /// <returns>False when none came in twenty seconds.</returns>
    public Task<bool> NextAskedAsync() => entered.WaitAsync(TimeSpan.FromSeconds(20));

    /// <inheritdoc/>
    public async Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken)
    {
        JsonArray copy = (JsonArray)JsonNode.Parse(events.ToJsonString())!;
        lock (calls) calls.Add((frames, copy));
        entered.Release();
        if (gated) await gate.WaitAsync(cancellationToken);
        return new float[frames * 2];
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        gate.Dispose();
        entered.Dispose();
    }
}

/// <summary>A clock a test moves by hand.</summary>
internal sealed class FakeClock : TimeProvider
{
    private long ticks;

    /// <inheritdoc/>
    public override long TimestampFrequency => 1000;

    /// <inheritdoc/>
    public override long GetTimestamp() => Interlocked.Read(ref ticks);

    /// <summary>Moves the clock on.</summary>
    /// <param name="span">By how much.</param>
    public void Advance(TimeSpan span) => Interlocked.Add(ref ticks, (long)span.TotalMilliseconds);
}
