using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The live twins of plugins survive what nobody planned for: an unexpected exception in the pump, a restart that throws, a plugin that hangs while the twin is disposed,
/// a program that cannot start, two twins of one block with other notes, and the extra outputs of the block that was asked for. Each test fails on the code before the
/// hardening (the thread ended in an exception nobody caught, or two pumps ran one plugin).
/// </summary>
[Collection("Plugin approvals (process-wide environment variable)")]
public sealed class PluginLiveHardeningTests
{
    private const int Latency = 100;

    private static PluginLiveSession SessionOf(IPluginEffectBlocks fake, Func<IPluginEffectBlocks>? restart = null) =>
        new(new PluginSessionKey("song", "hard-" + Guid.NewGuid().ToString("N"), "vendor.reverb", "1.0", "in:2,out:2"), fake, restart);

    private static float[] Constant(int frames, float value)
    {
        float[] audio = new float[frames * 2];
        Array.Fill(audio, value);
        return audio;
    }

    private static void WaitFor(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");

    [Fact]
    public void An_unexpected_exception_in_the_pump_fails_the_effect_and_the_delayed_input_plays()
    {
        FakePluginEffectBlocks fake = new(Latency) { ThrowNext = new DivideByZeroException("a bug in the plugin glue") };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => effect.Failed);
        float[] second = Constant(1024, 0f);

        effect.ProcessFloat(second, 1024, 1024);

        Assert.StartsWith("plugin stopped:", effect.Message);
        Assert.Equal(PluginSessionState.Failed, session.State);
        Assert.Equal(0.8f, second[(PluginLiveEffectCore.CrossfadeFrames + 10) * 2]);
    }

    [Fact]
    public void A_restart_that_throws_something_unexpected_keeps_the_effect_failed_and_the_process_alive()
    {
        ManualClock clock = new();
        int tries = 0;
        FakePluginEffectBlocks first = new(Latency) { ThrowNext = new AmpleException("AMP5270", "the plugin stopped") };
        using PluginLiveSession session = SessionOf(first, () =>
        {
            Interlocked.Increment(ref tries);
            throw new DivideByZeroException("a bug while starting");
        });
        using PluginLiveEffect effect = new(session, floats: true, clock: clock);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => effect.Failed);

        clock.Advance(PluginRestartSchedule.First);
        WaitFor(() => Volatile.Read(ref tries) >= 1);

        float[] second = Constant(1024, 0f);
        effect.ProcessFloat(second, 1024, 1024);   // still alive: an exception that escaped the thread would have ended the test run
        Assert.True(effect.Failed);
        Assert.Equal(0, effect.Restarts);
        Assert.Equal(0.8f, second[(PluginLiveEffectCore.CrossfadeFrames + 10) * 2]);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Disposing_while_the_plugin_hangs_keeps_the_handles_until_the_pump_has_left()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePluginEffectBlocks fake = new(Latency) { HangUntil = gate };
        using PluginLiveSession session = SessionOf(fake);
        PluginLiveEffect effect = new(session, floats: true);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => fake.MostAtOnce >= 1);

        effect.Dispose();   // the pump is inside the hung call: the join gives up

        Assert.False(effect.HandlesReleased);
        gate.SetResult();
        WaitFor(() => effect.HandlesReleased);
    }

    [Fact]
    public void A_twin_of_another_buffer_on_the_same_session_ends_the_core_of_the_older_one()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(Latency));
        using PluginLiveEffect normal = new(session, floats: true, jitterBlocks: PluginLiveEffect.JitterBlocks);
        Assert.False(normal.CoreEnded);

        using PluginLiveEffect safe = new(session, floats: true, jitterBlocks: PluginLiveEffect.SafeJitterBlocks);

        Assert.True(normal.CoreEnded);
        Assert.False(safe.CoreEnded);
    }

    [Fact]
    public async Task The_extra_outputs_come_with_the_block_that_was_asked_for_even_with_a_second_caller()
    {
        using PluginLiveSession session = SessionOf(new Marked());
        Task<bool>[] callers = [Caller(session, 1), Caller(session, 2)];

        bool[] results = await Task.WhenAll(callers);

        Assert.All(results, ok => Assert.True(ok));

        static async Task<bool> Caller(PluginLiveSession s, int who)
        {
            await Task.Yield();
            for (int i = 0; i < 300; i++)
            {
                (float[] audio, IReadOnlyList<float[]> aux) = await s.ProcessWithAuxAsync(8, [], null, null, CancellationToken.None);
                if (aux.Count != 1 || aux[0][0] != audio[0]) return false;   // the aux of another caller's block
            }

            return who > 0;
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_twins_of_one_session_only_the_newest_pumps_and_the_older_ends_without_failing()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 0, Latency);
        using PluginLiveSession session = new(new PluginSessionKey("song", "lead-" + Guid.NewGuid().ToString("N"), "vendor.synth", "1.0", "out:2"), fake);
        using PluginLiveInstrument older = PluginLiveInstrument.Over("fake", _ => new SessionBlocks(session), [], 1 << 22);
        WaitFor(() => older.ProducedFrames >= 2048);
        using PluginLiveInstrument newer = PluginLiveInstrument.Over("fake", _ => new SessionBlocks(session), [], 1 << 22);
        int[] buffer = new int[512 * 2];
        WaitFor(() => newer.ProducedFrames >= 2048);
        for (int i = 0; i < 400; i++)
        {
            newer.Render(buffer, 512, 2);   // the clock of the newest moves: it keeps producing
            SpinWait.SpinUntil(() => false, 2);
        }

        Assert.True(newer.ProducedFrames > 40000, "the newest twin did not keep producing");
        long before = older.ProducedFrames;
        for (int i = 0; i < 400; i++)
        {
            older.Render(buffer, 512, 2);
            SpinWait.SpinUntil(() => false, 2);
        }

        Assert.Equal(before, older.ProducedFrames);   // retired: it does not pump the plugin any more
        Assert.False(older.Failed);
        Assert.Null(older.Message);
        Assert.False(newer.Failed);
        Assert.NotEqual(PluginSessionState.Failed, session.State);   // the plugin itself was not failed or restarted
        Assert.False(fake.Disposed);
    }

    [Fact]
    public async Task A_program_that_does_not_exist_is_an_AmpleException_not_a_Win32Exception()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ample-hard-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            InstalledPlugin plugin = Missing(Path.Combine(folder, "gone.exe"), folder);
            using IDisposable open = PluginApprovals.AllowAllHere();

            AmpleException refused = await Assert.ThrowsAsync<AmpleException>(
                () => PluginProcess.StartAsync(plugin, Setup(), TimeSpan.FromSeconds(5), CancellationToken.None));

            Assert.Equal("AMP5270", refused.DiagnosticCode);
            Assert.Contains("gone.exe", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task A_state_that_a_busy_plugin_did_not_give_is_asked_for_again_and_a_block_plays_in_between()
    {
        FakePluginEffectBlocks fake = new(Latency) { State = [1, 2, 3], BusyAnswers = 1 };
        using PluginLiveSession session = SessionOf(fake);

        Task<byte[]?> asked = session.GetStateAsync(CancellationToken.None);
        WaitFor(() => fake.BusyAnswers == 0);
        await session.ProcessAsync(64, [], new float[128], null, CancellationToken.None);

        Assert.Equal(new byte[] { 1, 2, 3 }, await asked);
        Assert.Single(fake.Events);
        Assert.False(session.StateIsNew);
    }

    [Fact]
    public async Task A_file_that_is_not_a_program_is_an_AmpleException()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ample-hard-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string file = Path.Combine(folder, "plain.txt");
            File.WriteAllText(file, "not a program");   // no exec bit on Linux, not an executable on Windows
            InstalledPlugin plugin = Missing(file, folder);
            using IDisposable open = PluginApprovals.AllowAllHere();

            AmpleException refused = await Assert.ThrowsAsync<AmpleException>(
                () => PluginProcess.StartAsync(plugin, Setup(), TimeSpan.FromSeconds(5), CancellationToken.None));

            Assert.Equal("AMP5270", refused.DiagnosticCode);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void An_instrument_twin_whose_program_cannot_start_reports_failed()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ample-hard-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            InstalledPlugin plugin = Missing(Path.Combine(folder, "gone.exe"), folder);
            using IDisposable open = PluginApprovals.AllowAllHere();
            using PluginLiveInstrument twin = PluginLiveInstrument.Over(
                "fake", token => new ProcessBlocks(PluginProcess.StartAsync(plugin, Setup(), TimeSpan.FromSeconds(5), token).GetAwaiter().GetResult()), [], 1 << 22);
            twin.RestartClock = new ManualClock();

            WaitFor(() => twin.Failed);

            Assert.Contains("The plugin did not start", twin.Message, StringComparison.Ordinal);   // the wrapped AmpleException (AMP5270), not the raw Win32 text
            Assert.Contains("gone.exe", twin.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static PluginSetup Setup() => new(44100, 512, 120, 0UL, new Dictionary<string, double>(), null);

    private static InstalledPlugin Missing(string program, string? folder = null) =>
        new("x.y", "XY", "1.0.0", string.Empty, folder ?? Path.GetTempPath(), program, [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    // a plugin that numbers its blocks: the audio and the one extra output of block n both hold n
    private sealed class Marked : IPluginEffectBlocks
    {
        private int blocks;

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux { get; private set; } = [];

        public int AuxBuses => 1;

        public event Action<JsonObject>? Notice
        {
            add { }
            remove { }
        }

        public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            int n = Interlocked.Increment(ref blocks);
            await Task.Yield();
            LastAux = [Enumerable.Repeat((float)n, frames * 2).ToArray()];
            await Task.Yield();
            return Enumerable.Repeat((float)n, frames * 2).ToArray();
        }

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task CloseEditorAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);

        public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken) => Task.FromResult(true);

        public void Dispose()
        {
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Volatile.Read(ref ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }
}
