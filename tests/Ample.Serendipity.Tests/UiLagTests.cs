using System.Diagnostics;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The UI never lags while Pulse plays a big song (UI-LAG, measured on Transcendence): a burst of events from the background is one refresh of the
/// window, the waves of a build only reload the board when a take is new, and the queue of the background builds parses the song once per text and
/// never while it holds the lock the UI thread reads the states under.
/// </summary>
public sealed class UiLagTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-uilag-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public void A_burst_of_events_is_one_flush_with_every_item_in_order()
    {
        List<Action> posted = [];
        List<IReadOnlyList<int>> flushed = [];
        Coalescer<int> gather = new(posted.Add, flushed.Add);
        for (int i = 0; i < 50; i++) gather.Add(i);
        Assert.Single(posted);   // 50 builds that came in: one refresh asked for
        posted[0]();
        Assert.Equal([.. Enumerable.Range(0, 50)], Assert.Single(flushed));
        gather.Add(99);   // after the flush, the next burst asks again
        Assert.Equal(2, posted.Count);
        posted[1]();
        Assert.Equal([99], flushed[1]);
    }

    [Fact]
    public void Waves_that_are_already_shown_do_not_reload_the_board()
    {
        Dictionary<string, WaveSource> shown = new(StringComparer.Ordinal);
        Assert.True(MainWindow.MergeWaves(shown, [new WaveSource("a", "1"), new WaveSource("b", "2")]));
        Assert.False(MainWindow.MergeWaves(shown, [new WaveSource("a", "1"), new WaveSource("b", "2")]));   // the same takes again: nothing to load
        Assert.True(MainWindow.MergeWaves(shown, [new WaveSource("a", "1"), new WaveSource("c", "3")]));    // a new block
        Assert.True(MainWindow.MergeWaves(shown, [new WaveSource("a", "9")]));                              // another take of a block
        Assert.Equal("9", shown["a"].DataId);
        Assert.Equal(3, shown.Count);
    }

    [Fact]
    public async Task The_queue_parses_the_song_once_for_many_missing_takes()
    {
        SlowParse slow = new(session!, 0);
        PulseProject pulse = new(slow);
        string text = File.ReadAllText(session!.FirstSong);
        foreach (string block in new[] { "a", "b", "c", "d", "e", "f" }) await pulse.BuildBlockAsync(session.FirstSong, text, block);
        Assert.Equal(1, slow.Parses);   // it parsed for each block (324 parses of Transcendence filled the heap)
        pulse.Cancel();
    }

    [Fact]
    public async Task The_states_are_read_while_the_queue_parses_the_song()
    {
        SlowParse slow = new(session!, 600);
        PulseProject pulse = new(slow);
        string text = File.ReadAllText(session!.FirstSong);
        Task building = Task.Run(() => pulse.BuildBlockAsync(session.FirstSong, text, "late"));
        Assert.True(slow.Parsing.Wait(TimeSpan.FromSeconds(10)));
        Stopwatch clock = Stopwatch.StartNew();
        _ = pulse.States();   // the UI thread reads the board states (it waited seconds while the parse ran inside the lock)
        Assert.True(clock.ElapsedMilliseconds < 300, $"States() waited {clock.ElapsedMilliseconds} ms");
        await building;
        pulse.Cancel();
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    // a project whose parse is slow and counted, with no takes in the cache and builds that never run (only the queue is looked at)
    private sealed class SlowParse(IFuseProject inner, int delayMs) : IFuseProject
    {
        private int parses;

        public int Parses => Volatile.Read(ref parses);

        public ManualResetEventSlim Parsing { get; } = new();

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text)
        {
            Interlocked.Increment(ref parses);
            Parsing.Set();
            if (delayMs > 0) Thread.Sleep(delayMs);
            return inner.Parse(text);
        }

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            Task.FromResult<(WaveSource?, string)>((null, "held"));

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<WaveSource?>(null);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);
    }
}
