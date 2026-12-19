using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The life of a plugin session: a start does not block the set, a block in flight at the close does not bring a closed session back, a restart that fails keeps the session failed.</summary>
public sealed class PluginLifecycleTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static PluginSessionKey KeyOf(string block = "verb") => new("song", block, "vendor.reverb", "1.0", "in:2,out:2");

    private static JsonArray NoEvents() => [];

    // a plugin whose block waits for the test, then fails as a pipe does that was closed under it
    private sealed class GatedBlocks : IPluginEffectBlocks
    {
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim Entered { get; } = new(false);

        public bool ThrowOnState { get; init; }

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public void Release() => release.TrySetResult();

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            Entered.Set();
            await release.Task.ConfigureAwait(false);
            throw new IOException("the pipe was closed");
        }

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken) =>
            ThrowOnState ? throw new AmpleException("AMP5270", "The plugin failed: it stopped.") : Task.FromResult(true);

        public void Dispose() => Entered.Dispose();
    }

    // Pins: on main Acquire held the lock of the set while the plugin started, so Find and Count waited for seconds.
    [Fact]
    public async Task The_set_can_be_asked_while_a_plugin_starts_and_two_askers_of_one_key_still_start_one()
    {
        using PluginLiveSessions sessions = new();
        using ManualResetEventSlim started = new(false), go = new(false);
        int made = 0;
        FakePluginEffectBlocks Slow()
        {
            Interlocked.Increment(ref made);
            started.Set();
            go.Wait(Patience);
            return new FakePluginEffectBlocks(0);
        }

        Task<PluginLiveSession> first = Task.Factory.StartNew(() => sessions.Acquire(KeyOf(), Slow), TaskCreationOptions.LongRunning);
        Assert.True(started.Wait(Patience));
        Task<PluginLiveSession> second = Task.Factory.StartNew(() => sessions.Acquire(KeyOf(), Slow), TaskCreationOptions.LongRunning);

        Task<int> asked = Task.Run(() => sessions.Count + (sessions.Find("song", "verb") is null ? 0 : 100));
        Assert.True(await Task.WhenAny(asked, Task.Delay(Patience)) == asked, "Find and Count waited for the plugin to start");
        Assert.Equal(0, await asked);

        go.Set();
        PluginLiveSession a = await first, b = await second;
        Assert.Same(a, b);
        Assert.Equal(1, Volatile.Read(ref made));
    }

    [Fact]
    public async Task A_set_that_was_closed_while_a_plugin_started_ends_that_plugin()
    {
        PluginLiveSessions sessions = new();
        using ManualResetEventSlim started = new(false), go = new(false);
        FakePluginEffectBlocks fake = new(0);
        Task<PluginLiveSession> asking = Task.Factory.StartNew(() => sessions.Acquire(KeyOf(), () =>
        {
            started.Set();
            go.Wait(Patience);
            return fake;
        }), TaskCreationOptions.LongRunning);
        Assert.True(started.Wait(Patience));

        sessions.Dispose();
        go.Set();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => asking);
        Assert.True(fake.Disposed, "the plugin that started after the close was left running");
    }

    // Pins: on main Fail wrote Failed over Disposed, and the next TryRestartAsync started a new plugin for a session nobody owns.
    [Fact]
    public async Task A_block_in_flight_when_the_session_is_closed_does_not_bring_it_back_as_failed()
    {
        GatedBlocks gated = new();
        int restarts = 0;
        PluginLiveSession session = new(KeyOf(), gated, () =>
        {
            Interlocked.Increment(ref restarts);
            return new FakePluginEffectBlocks(0);
        });
        Task<float[]> block = session.ProcessAsync(512, NoEvents(), null, null, CancellationToken.None);
        Assert.True(gated.Entered.Wait(Patience));

        session.Dispose();
        gated.Release();
        await Assert.ThrowsAsync<IOException>(() => block);

        Assert.Equal(PluginSessionState.Disposed, session.State);
        Assert.False(await session.TryRestartAsync(CancellationToken.None));
        Assert.Equal(0, Volatile.Read(ref restarts));
    }

    // Pins: on main an exception of the state load escaped TryRestartAsync and left the new plugin as the blocks of a failed session without a word.
    [Fact]
    public async Task A_plugin_that_ends_while_it_takes_the_state_leaves_the_session_failed_and_says_why()
    {
        FakePluginEffectBlocks first = new(0) { State = [1, 2, 3] };
        using PluginLiveSession session = new(KeyOf(), first, () => new GatedBlocks { ThrowOnState = true });
        Assert.NotNull(await session.GetStateAsync(CancellationToken.None));
        first.BreakNext = true;
        await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(64, NoEvents(), null, null, CancellationToken.None));
        Assert.Equal(PluginSessionState.Failed, session.State);

        Assert.False(await session.TryRestartAsync(CancellationToken.None));

        Assert.Equal(PluginSessionState.Failed, session.State);
        Assert.Contains("did not start again", session.Failure, StringComparison.Ordinal);
    }

    // Pins: on main the sets were keyed by the folder text, so a trailing separator or a ".." part made a second set with its own plugin processes.
    [Fact]
    public void Two_spellings_of_one_project_folder_are_one_set_and_forgetting_one_forgets_it()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-lifecycle-" + Guid.NewGuid().ToString("N"));
        string other = Path.Combine(root, "sub", "..") + Path.DirectorySeparatorChar;
        try
        {
            PluginLiveSessions set = PluginLiveSessions.For(root);

            Assert.Same(set, PluginLiveSessions.For(other));

            PluginLiveSessions.Forget(other);
            Assert.NotSame(set, PluginLiveSessions.For(root));
        }
        finally
        {
            PluginLiveSessions.Forget(root);
        }
    }
}
