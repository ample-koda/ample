using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// A plugin instrument that crashes never stops playback (B7): the live signal fades out over a few milliseconds, one line says why, and the plugin is started again
/// after a growing pause. Each test fails on main: the producer ended for good at the first failure, and there was no message and no fade.
/// </summary>
public sealed class PluginInstrumentRobustnessTests
{
    private const long Length = 1 << 22;

    private static void WaitFor(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");

    [Fact]
    public void A_crash_gives_one_line_and_the_plugin_is_started_again_after_the_pause_not_in_a_loop()
    {
        ManualClock clock = new();
        using ManualResetEventSlim go = new(false);
        int opens = 0;
        IPluginBlocks Open(CancellationToken token)
        {
            int n = Interlocked.Increment(ref opens);
            if (n != 1) return new Scripted(frames => Task.FromResult(new float[frames * 2]));
            Assert.True(go.Wait(TimeSpan.FromSeconds(20), token));   // the test sets the clock first
            return new Scripted(_ => throw new IOException("the pipe closed"));
        }

        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", Open, [], Length);
        twin.RestartClock = clock;
        go.Set();
        WaitFor(() => twin.Failed && twin.Planned == 1);

        Assert.Equal("plugin stopped: the pipe closed", twin.Message);
        int turns = twin.WaitTurns;
        WaitFor(() => twin.WaitTurns >= turns + 2);   // the pause is not over: it looked at the clock and did nothing
        Assert.Equal(1, Volatile.Read(ref opens));
        clock.Advance(PluginRestartSchedule.First);
        WaitFor(() => twin.Restarts == 1);
        Assert.False(twin.Failed);
        Assert.Null(twin.Message);
        Assert.Equal(2, Volatile.Read(ref opens));
    }

    [Fact]
    public void The_live_signal_fades_out_over_a_few_milliseconds_when_the_plugin_stops()
    {
        int calls = 0;
        bool broken = false;
        IPluginBlocks Open(CancellationToken _) => new Scripted(frames =>
        {
            Interlocked.Increment(ref calls);
            if (Volatile.Read(ref broken)) throw new IOException("gone");
            float[] audio = new float[frames * 2];
            Array.Fill(audio, 0.5f);
            return Task.FromResult(audio);
        });

        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", Open, [], Length);
        twin.RestartClock = new ManualClock();   // never advanced: it stays stopped
        WaitFor(() => Volatile.Read(ref calls) >= 4);
        int[] before = new int[100 * 2];
        twin.Render(before, 100, 2);
        Volatile.Write(ref broken, true);
        WaitFor(() => twin.Failed);
        int[] after = new int[1000 * 2];

        twin.Render(after, 1000, 2);

        Assert.Equal(16384, before[0]);   // not failed: exactly the plugin
        Assert.InRange(after[0], 1, 16383);   // the first frame is not a jump to silence
        Assert.Equal(0, after[(PluginLiveEffectCore.CrossfadeFrames + 10) * 2]);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Volatile.Read(ref ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private sealed class Scripted(Func<int, Task<float[]>> process) : IPluginBlocks
    {
        public int Latency => 0;

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => process(frames);

        public void Dispose()
        {
            // nothing to end
        }
    }
}
