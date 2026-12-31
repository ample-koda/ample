using System.Collections.Concurrent;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The notes of a song are made when it is opened or chosen (the one notes pass of Pulse), so Play in Pulse finds that pass instead of starting it;
/// choosing another song stops the pass of the song before, a new text of the same song does not.
/// </summary>
public sealed class PulseWarmNotesTests : IAsyncLifetime
{
    private const string Song = """
        composition "warm" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        master final {
          from lead.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pulsewarm-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        await File.WriteAllTextAsync(songPath, Song);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Play_in_Pulse_after_the_song_was_opened_finds_the_pass_of_the_open_and_starts_none()
    {
        Gated project = new(session!);
        FuseChainHost host = new(() => project, () => { });
        Task? warm = host.WarmNotes(songPath, Song);
        Assert.NotNull(warm);
        Assert.True(SpinWait.SpinUntil(() => project.Passes == 1, 10000), "the open did not start the notes pass");
        PulseProject held = Assert.IsType<PulseProject>(host.PulseNow);

        // what Play does: the same text gives the pass that runs
        AmpleDocument parsed = session!.ParseForPlay(Song);
        Task played = held.Prepare(songPath, Song, FuseChainHost.NotesOf(parsed));
        Assert.Equal(1, project.Passes);
        Assert.Equal(1, held.PassesStarted);

        project.Open();
        await played.WaitAsync(TimeSpan.FromSeconds(30));
        await warm!.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(1, project.Passes);
    }

    [Fact]
    public async Task Choosing_another_song_stops_the_pass_of_the_song_before()
    {
        Gated project = new(session!);
        PulseProject held = new(project);
        IReadOnlyCollection<(string Block, string Output)> notes = FuseChainHost.NotesOf(session!.ParseForPlay(Song));
        Task first = held.Prepare(songPath, Song, notes);
        Assert.True(SpinWait.SpinUntil(() => project.Passes == 1, 10000), "the first pass did not start");
        Task second = held.Prepare(Path.Combine(folder, "other.amplet"), Song + "\n", notes);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(30)));
        project.Open();
        await second.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(second.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task A_new_text_of_the_same_song_lets_the_pass_of_the_old_text_end()
    {
        // an edit while the notes are made: the old pass is not stopped, the takes it makes are found again by the next one
        Gated project = new(session!);
        PulseProject held = new(project);
        IReadOnlyCollection<(string Block, string Output)> notes = FuseChainHost.NotesOf(session!.ParseForPlay(Song));
        Task first = held.Prepare(songPath, Song, notes);
        Assert.True(SpinWait.SpinUntil(() => project.Passes == 1, 10000), "the first pass did not start");
        Task second = held.Prepare(songPath, Song + "\n", notes);
        Assert.False(first.IsCanceled);

        project.Open();
        await first.WaitAsync(TimeSpan.FromSeconds(30));
        await second.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(first.IsCompletedSuccessfully);
        Assert.Equal(2, project.Passes);
    }

    [Fact]
    public void Pulse_parses_a_text_for_play_once_for_the_open_the_options_and_the_tree()
    {
        Gated project = new(session!);
        PulseProject held = new(project);
        Assert.Null(held.KnownParse(Song));   // never parses on its own: the UI thread asks it
        AmpleDocument first = held.ParseForPlay(Song);
        AmpleDocument again = held.ParseForPlay(Song);
        Assert.Same(first, again);
        Assert.Same(first, held.KnownParse(Song));
        Assert.Equal(1, project.Parses);
        held.ParseForPlay(Song + "\n");   // a new text is parsed again
        Assert.Equal(2, project.Parses);
        Assert.Null(held.KnownParse(Song));
    }

    // a run that nobody ended stays the build of the status bar for as long as the Studio is open
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_build_beside_the_song_that_an_edit_stops_or_that_fails_ends_its_run(bool fails)
    {
        Stuck project = new(session!, fails);
        ConcurrentQueue<BuildRun> runs = new();
        PulseProject held = new(project)
        {
            OpenRun = block =>
            {
                BuildRun made = new BuildLog().Begin(block, "Pulse", DateTimeOffset.UnixEpoch);
                runs.Enqueue(made);
                return made;
            },
        };
        await held.BuildBlockAsync(songPath, Song, "lead");
        await project.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        if (!fails)
        {
            Assert.False(runs.First().Ended);
            await held.BuildBlockAsync(songPath, Song.Replace("tempo 120", "tempo 121", StringComparison.Ordinal), "lead");
        }

        Assert.True(SpinWait.SpinUntil(() => runs.First().Ended, 30000), "the run of a build that is over stays open");
        held.Cancel();
    }

    // a project whose first build beside the song fails, or goes on until it is stopped; the ones after it find no sound
    private sealed class Stuck(IFuseProject inner, bool fails) : IFuseProject
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            if (!Started.TrySetResult()) return (null, "none");
            if (fails) throw new InvalidOperationException("planted");
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return (null, "none");
        }

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<WaveSource?>(null);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) => Task.FromResult<(byte[]?, int, string)>((null, 0, "none"));

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // a project whose notes pass waits until the test opens it (and ends early when it is stopped)
    private sealed class Gated(IFuseProject inner) : IFuseProject
    {
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int passes;
        private int parses;

        public int Passes => Volatile.Read(ref passes);

        public void Open() => open.TrySetResult();

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public int Parses => Volatile.Read(ref parses);

        public AmpleDocument Parse(string text)
        {
            Interlocked.Increment(ref parses);
            return inner.Parse(text);
        }

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref passes);
            await open.Task.WaitAsync(cancellationToken);
            return null;
        }
    }
}
