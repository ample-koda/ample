using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// A plugin that crashes, hangs or gives a value that is not a number never stops playback (B7): the effect plays its delayed input with a short crossfade, says why in one
/// line, and the plugin is started again after a growing pause. Each test fails on main: none of this exists there (the pump ended for good at the first failure).
/// </summary>
[Collection("Plugin sessions (process-wide registry)")]
public sealed class PluginRobustnessTests
{
    private const int Latency = 100;

    private static PluginSessionKey KeyOf() => new("song", "verb", "vendor.reverb", "1.0", "in:2,out:2");

    private static float[] Constant(int frames, float value)
    {
        float[] audio = new float[frames * 2];
        Array.Fill(audio, value);
        return audio;
    }

    private static void WaitFor(Func<bool> done)
    {
        Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");
    }

    [Fact]
    public void The_pauses_grow_from_one_second_to_a_cap_of_thirty_and_start_again_after_a_minute_of_good_running()
    {
        ManualClock clock = new();
        PluginRestartSchedule schedule = new(clock);
        schedule.Started();

        int[] seconds = [.. Enumerable.Range(0, 7).Select(_ => (int)schedule.Stopped().TotalSeconds)];

        Assert.Equal([1, 2, 4, 8, 16, 30, 30], seconds);
        Assert.False(schedule.Due);
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(schedule.Due);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(schedule.Due);
        schedule.Started();
        clock.Advance(PluginRestartSchedule.GoodRun);
        Assert.Equal(1, (int)schedule.Stopped().TotalSeconds);
    }

    [Fact]
    public void A_plugin_that_stops_quickly_again_keeps_its_growing_pause()
    {
        ManualClock clock = new();
        PluginRestartSchedule schedule = new(clock);
        schedule.Started();
        schedule.Stopped();
        clock.Advance(TimeSpan.FromSeconds(1));
        schedule.Started();
        clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(2, (int)schedule.Stopped().TotalSeconds);
    }

    [Fact]
    public async Task A_call_that_does_not_answer_in_time_fails_the_session_with_one_line()
    {
        using PluginLiveSession session = new(KeyOf(), new ScriptedBlocks((_, token) => Task.Delay(Timeout.Infinite, token).ContinueWith(_ => new float[2], token)))
        {
            HangAfter = TimeSpan.FromMilliseconds(100),
        };

        AmpleException thrown = await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(16, [], new float[32], null, CancellationToken.None));

        Assert.Equal(PluginSessionState.Failed, session.State);
        Assert.Equal("plugin stopped: no answer in 100 ms", session.Failure);
        Assert.Equal("AMP5270", thrown.DiagnosticCode);
    }

    [Fact]
    public async Task A_cancel_of_the_caller_is_not_a_hang()
    {
        using PluginLiveSession session = new(KeyOf(), new ScriptedBlocks((_, token) => Task.Delay(Timeout.Infinite, token).ContinueWith(_ => new float[2], token)));
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ProcessAsync(16, [], new float[32], null, cancel.Token));

        Assert.NotEqual(PluginSessionState.Failed, session.State);
    }

    [Fact]
    public async Task A_process_that_ends_fails_the_session_with_the_reason_and_a_value_that_is_not_a_number_does_too()
    {
        using PluginLiveSession crashed = new(KeyOf(), new ScriptedBlocks((_, _) => throw new IOException("the pipe closed")));
        await Assert.ThrowsAsync<IOException>(() => crashed.ProcessAsync(16, [], new float[32], null, CancellationToken.None));
        Assert.Equal("plugin stopped: the pipe closed", crashed.Failure);

        using PluginLiveSession broken = new(KeyOf(), new FakePluginEffectBlocks(0) { BreakNext = true });
        await Assert.ThrowsAsync<AmpleException>(() => broken.ProcessAsync(16, [], new float[32], null, CancellationToken.None));
        Assert.Equal("plugin stopped: it gave a value that is not a number", broken.Failure);
    }

    [Fact]
    public async Task A_failed_session_starts_a_new_plugin_puts_the_last_values_in_front_and_ends_the_old_one()
    {
        FakePluginEffectBlocks first = new(0) { BreakNext = true };
        FakePluginEffectBlocks second = new(0);
        using PluginLiveSession session = new(KeyOf(), first, () => second);
        session.SetParam("mix", 0.3);
        session.SetParam("mix", 0.6);
        await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(16, [], new float[32], null, CancellationToken.None));

        bool restarted = await session.TryRestartAsync(CancellationToken.None);
        await session.ProcessAsync(16, [], new float[32], null, CancellationToken.None);

        Assert.True(restarted);
        Assert.Equal(PluginSessionState.Running, session.State);
        Assert.Null(session.Failure);
        Assert.True(first.Disposed);
        JsonArray events = second.Events[0];
        Assert.Equal("param", (string?)events[0]!["type"]);
        Assert.Equal("mix", (string?)events[0]!["id"]);
        Assert.Equal(0.6, (double?)events[0]!["value"]);
    }

    // Fails on main: the plugin came back with the state of the song and what the window made was lost.
    [Fact]
    public async Task A_restarted_plugin_gets_the_last_state_the_host_read_and_a_session_that_read_none_sends_none()
    {
        FakePluginEffectBlocks first = new(0) { BreakNext = true, State = [1, 2, 3] };
        FakePluginEffectBlocks second = new(0);
        using PluginLiveSession session = new(KeyOf(), first, () => second);
        Assert.Equal(new byte[] { 1, 2, 3 }, await session.GetStateAsync(CancellationToken.None));
        await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(16, [], new float[32], null, CancellationToken.None));

        Assert.True(await session.TryRestartAsync(CancellationToken.None));

        Assert.Equal(new byte[] { 1, 2, 3 }, second.LoadedState);

        FakePluginEffectBlocks other = new(0);
        using PluginLiveSession unread = new(KeyOf(), new FakePluginEffectBlocks(0) { BreakNext = true }, () => other);
        await Assert.ThrowsAsync<AmpleException>(() => unread.ProcessAsync(16, [], new float[32], null, CancellationToken.None));
        Assert.True(await unread.TryRestartAsync(CancellationToken.None));
        Assert.Null(other.LoadedState);
    }

    [Fact]
    public async Task A_session_that_cannot_be_started_again_or_is_not_failed_says_no()
    {
        using PluginLiveSession none = new(KeyOf(), new FakePluginEffectBlocks(0));
        Assert.False(none.CanRestart);
        Assert.False(await none.TryRestartAsync(CancellationToken.None));

        using PluginLiveSession fine = new(KeyOf(), new FakePluginEffectBlocks(0), () => new FakePluginEffectBlocks(0));
        Assert.False(await fine.TryRestartAsync(CancellationToken.None));

        using PluginLiveSession refused = new(KeyOf(), new FakePluginEffectBlocks(0) { BreakNext = true }, () => throw new IOException("no process"));
        await Assert.ThrowsAsync<AmpleException>(() => refused.ProcessAsync(16, [], new float[32], null, CancellationToken.None));
        Assert.False(await refused.TryRestartAsync(CancellationToken.None));
        Assert.Equal(PluginSessionState.Failed, refused.State);
        Assert.Equal("plugin stopped: it did not start again: no process", refused.Failure);
    }

    [Fact]
    public void The_effect_crossfades_into_the_delayed_input_says_why_and_comes_back_after_the_pause()
    {
        ManualClock clock = new();
        FakePluginEffectBlocks first = new(Latency) { BreakNext = true };
        using PluginLiveSession session = new(KeyOf(), first, () => new FakePluginEffectBlocks(Latency));
        using PluginLiveEffect effect = new(session, floats: true, clock: clock);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => effect.Failed);
        float[] second = Constant(1024, 0f);

        effect.ProcessFloat(second, 1024, 1024);

        Assert.StartsWith("plugin stopped:", effect.Message);
        Assert.NotEqual(0.8f, second[0]);   // the first frame is not a jump to the delayed input
        Assert.Equal(0.8f, second[(PluginLiveEffectCore.CrossfadeFrames + 10) * 2]);
        Assert.Equal(0, effect.Restarts);
        clock.Advance(PluginRestartSchedule.First);
        WaitFor(() => effect.Restarts == 1);
        Assert.False(effect.Failed);
        Assert.Null(effect.Message);
        Assert.True(first.Disposed);
    }

    [Fact]
    public void A_plugin_that_cannot_start_is_tried_with_growing_pauses_and_not_in_a_loop()
    {
        ManualClock clock = new();
        int tries = 0;
        FakePluginEffectBlocks first = new(Latency) { BreakNext = true };
        using PluginLiveSession session = new(KeyOf(), first, () =>
        {
            Interlocked.Increment(ref tries);
            throw new IOException("no process");
        });
        using PluginLiveEffect effect = new(session, floats: true, clock: clock);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => effect.Failed);

        // the pump looks at the clock twice with the first pause not over: no attempt (it counts its own turns, so no sleep is needed)
        int turns = effect.WaitTurns;
        WaitFor(() => effect.WaitTurns >= turns + 2);
        Assert.Equal(0, Volatile.Read(ref tries));
        clock.Advance(PluginRestartSchedule.First);
        WaitFor(() => Volatile.Read(ref tries) == 1 && effect.Planned == 2);   // the second pause is planned from this moment
        clock.Advance(TimeSpan.FromMilliseconds(1500));   // less than the pause of 2 s that follows
        turns = effect.WaitTurns;
        WaitFor(() => effect.WaitTurns >= turns + 2);
        Assert.Equal(1, Volatile.Read(ref tries));
        clock.Advance(TimeSpan.FromMilliseconds(600));
        WaitFor(() => Volatile.Read(ref tries) == 2);
        Assert.True(effect.Failed);
        Assert.StartsWith("plugin stopped:", effect.Message);
    }

    [Fact]
    public void Closing_every_project_ends_every_running_plugin()
    {
        string one = "close-all-" + Guid.NewGuid().ToString("N"), two = "close-all-" + Guid.NewGuid().ToString("N");
        FakePluginEffectBlocks a = new(0), b = new(0);
        try
        {
            PluginLiveSessions.For(one).Acquire(new PluginSessionKey(one, "verb", "vendor.reverb", "1.0", "in:2,out:2"), () => a);
            PluginLiveSessions.For(two).Acquire(new PluginSessionKey(two, "verb", "vendor.reverb", "1.0", "in:2,out:2"), () => b);

            PluginLiveSessions.CloseAll();

            Assert.True(a.Disposed);
            Assert.True(b.Disposed);
            Assert.Null(PluginLiveSessions.FindFor(one, "verb"));
        }
        finally
        {
            PluginLiveSessions.Forget(one);
            PluginLiveSessions.Forget(two);
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Volatile.Read(ref ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private sealed class ScriptedBlocks(Func<int, CancellationToken, Task<float[]>> process) : IPluginEffectBlocks
    {
        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => process(frames, cancellationToken);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken) =>
            process(frames, cancellationToken);

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
            // nothing to end
        }
    }
}
