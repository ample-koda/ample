using System.Collections.Concurrent;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The one pass of Pulse belongs to a song and a text (review of #2888): the end of a pass of another song, or the notes it hands on, never touch the pass
/// that runs now, also when the two songs have the same text.
/// </summary>
public sealed class PulsePassIdentityTests
{
    private const string Text = "composition \"same\" { ample 3  tempo 120  master-seed 1 }\n";

    [Fact]
    public async Task The_end_of_a_cancelled_pass_of_another_song_leaves_the_early_ask_of_the_pass_now()
    {
        Passes inner = new();
        PulseProject pulse = new(inner);
        TaskCompletionSource<string> landed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pulse.Landed += what => landed.TrySetResult(what);
        _ = pulse.Prepare("a.amplet", Text, []);
        await inner.Started("a.amplet");
        Task b = pulse.Prepare("b.amplet", Text + "# b\n", []);   // another song: the pass of a is cancelled, it ends later
        await inner.Started("b.amplet");
        (byte[]? data, _, _) = await pulse.BuildBlockDataAsync("b.amplet", Text + "# b\n", "x", "notes");
        Assert.Null(data);   // b's tree asked before its pass was there
        inner.End("a.amplet", 1);   // the cancelled pass of a ends after b asked
        await WaitForTheContinuationOf(inner, "a.amplet");
        inner.End("b.amplet", 2);
        await b.WaitAsync(Passes.Limit);
        // before the fix the end of a cleared b's early ask, so nothing told b's branches that the pass had come
        Assert.Same(landed.Task, await Task.WhenAny(landed.Task, Task.Delay(TimeSpan.FromSeconds(10))));
    }

    [Fact]
    public async Task Two_songs_with_the_same_text_each_get_their_own_pass_and_notes()
    {
        Passes inner = new();
        PulseProject pulse = new(inner);
        _ = pulse.Prepare("a.amplet", Text, []);
        await inner.Started("a.amplet");
        Task b = pulse.Prepare("b.amplet", Text, []);   // the same text, another song (other samples, other folder): a pass of its own
        await inner.Started("b.amplet");
        Assert.Equal(2, pulse.PassesStarted);
        inner.Hand("a.amplet", "x.notes", 1);   // the old pass hands on its notes after b started
        (byte[]? handed, _, _) = await pulse.BuildBlockDataAsync("b.amplet", Text, "x", "notes");
        Assert.Null(handed);   // a's notes are not b's
        inner.End("a.amplet", 1);
        inner.End("b.amplet", 2);
        await b.WaitAsync(Passes.Limit);
        (byte[]? data, _, _) = await pulse.BuildBlockDataAsync("b.amplet", Text, "x", "notes");
        Assert.Equal([2], data);
    }

    [Fact]
    public async Task A_file_the_song_reads_that_changed_on_the_disk_makes_the_pass_again()
    {
        Passes inner = new();
        PulseProject pulse = new(inner);
        Task first = pulse.Prepare("a.amplet", Text, []);
        await inner.Started("a.amplet");
        inner.End("a.amplet", 1);
        await first.WaitAsync(Passes.Limit);
        Assert.Same(first, pulse.Prepare("a.amplet", Text, []));   // the same song and text: the pass it has
        inner.Forget("a.amplet");
        pulse.FilesChanged();   // a sample of the song changed: the text is the same, its notes and takes may not be
        Task again = pulse.Prepare("a.amplet", Text, []);
        Assert.NotSame(first, again);
        await inner.Started("a.amplet");
        inner.End("a.amplet", 2);
        await again.WaitAsync(Passes.Limit);
        (byte[]? data, _, _) = await pulse.BuildBlockDataAsync("a.amplet", Text, "x", "notes");
        Assert.Equal([2], data);
    }

    [Fact]
    public async Task A_file_that_changed_makes_the_song_read_again_once_and_a_read_of_before_is_not_kept()
    {
        Passes inner = new() { Reads = [] };
        PulseProject pulse = new(inner);
        AmpleDocument first = pulse.ParseForPlay(Text);
        Assert.Same(first, pulse.ParseForPlay(Text));
        pulse.FilesChanged();   // a component of the song changed: the text is the same, what it says is not
        AmpleDocument second = pulse.ParseForPlay(Text);
        Assert.NotSame(first, second);
        Assert.Same(second, pulse.ParseForPlay(Text));
        inner.FilesRevision++;   // a file the Studio wrote: the project says it, nobody calls
        using ManualResetEventSlim reading = new(), go = new();
        inner.OnRead = () =>
        {
            inner.OnRead = null;
            reading.Set();
            Assert.True(go.Wait(Passes.Limit));
        };
        Task<AmpleDocument> late = System.Threading.Tasks.Task.Run(() => pulse.ParseForPlay(Text));
        Assert.True(reading.Wait(Passes.Limit));
        pulse.FilesChanged();   // while the song is read
        AmpleDocument now = pulse.ParseForPlay(Text);   // does not wait for the read of before
        go.Set();
        Assert.NotSame(now, await late.WaitAsync(Passes.Limit));
        Assert.Same(now, pulse.ParseForPlay(Text));
        Assert.Equal(4, inner.Reads.Count);
    }

    [Fact]
    public void A_file_that_could_not_be_read_for_a_moment_is_read_again()
    {
        Passes inner = new() { Reads = [], OnRead = () => throw new IOException("in use") };
        PulseProject pulse = new(inner);
        Assert.Throws<IOException>(() => pulse.ParseForPlay(Text));
        inner.OnRead = null;
        Assert.NotNull(pulse.ParseForPlay(Text));
    }

    [Fact]
    public async Task A_take_that_was_looked_up_before_the_files_changed_is_not_kept()
    {
        TaskCompletionSource<WaveSource?> look = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Passes inner = new() { Look = _ => look.Task };
        PulseProject pulse = new(inner);
        Task<(WaveSource? Sound, string Message)> asked = pulse.BuildBlockAsync("a.amplet", Text, "x");
        pulse.FilesChanged();
        inner.Look = _ => System.Threading.Tasks.Task.FromResult<WaveSource?>(new WaveSource("x", "new"));
        Assert.Equal("new", (await pulse.BuildBlockAsync("a.amplet", Text, "x")).Sound!.DataId);
        look.SetResult(new WaveSource("x", "old"));
        await asked.WaitAsync(Passes.Limit);
        Assert.Equal("new", (await pulse.BuildBlockAsync("a.amplet", Text, "x")).Sound!.DataId);
    }


    // the saved file is read by the song that plays when it is a file the song names; one it does not name keeps the pass
    [Theory]
    [InlineData("bridge.amplet", "", false)]                                                          // another song nothing reads
    [InlineData("bridge.amplet", "import-amplet intro { file bridge }\n", true)]                          // a song it imports as a sound
    [InlineData("bridge.amplet", "import \"parts/lib.amplec\"\n", true)]                           // a song that a component file of it imports in turn (see the file below)
    [InlineData("sub/bridge.amplet", "import-amplet intro { file sub/bridge.amplet }\n", true)]
    [InlineData("BRIDGE.AMPLET", "import-amplet intro { file bridge }\n", true)]
    [InlineData("bridge.amplet", "import \".ample/lib.amplec\"\n", true)]                         // a name the path rule refuses is not followed: maybe
    [InlineData("kick.wav", "", true)]                                                           // a sample: always
    [InlineData("parts/lib.amplec", "", true)]                                                   // a component: always
    [InlineData("seq.ampleseq", "", true)]                                                       // a sequence: always
    public async Task A_saved_file_lets_go_of_the_pass_only_when_the_song_that_plays_can_read_it(string saved, string extra, bool lets)
    {
        string root = Path.Combine(Path.GetTempPath(), "pulse-reads-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "parts"));
        File.WriteAllText(Path.Combine(root, "parts", "lib.amplec"), "import-amplet again { file bridge }\n");
        try
        {
            Passes inner = new() { ProjectRoot = root };
            PulseProject pulse = new(inner);
            string text = Text + extra;
            Task first = pulse.Prepare(Path.Combine(root, "a.amplet"), text, []);
            await inner.Started(Path.Combine(root, "a.amplet"));
            inner.End(Path.Combine(root, "a.amplet"), 1);
            await first.WaitAsync(Passes.Limit);
            Assert.Equal(lets, pulse.FilesChanged([saved]));
            Assert.Equal(!lets, ReferenceEquals(first, pulse.Prepare(Path.Combine(root, "a.amplet"), text, [])));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task A_saved_file_that_is_not_known_lets_go_of_the_pass_and_the_song_of_the_pass_does_not()
    {
        Passes inner = new();
        PulseProject pulse = new(inner);
        string a = Path.Combine(Path.GetTempPath(), "a.amplet");
        Task first = pulse.Prepare(a, Text, []);
        await inner.Started(a);
        inner.End(a, 1);
        await first.WaitAsync(Passes.Limit);
        Assert.False(pulse.FilesChanged(["a.amplet"]));   // its own save: its editor follows it
        Assert.Same(first, pulse.Prepare(a, Text, []));
        Assert.True(pulse.FilesChanged(null));   // the files are not known
        Assert.NotSame(first, pulse.Prepare(a, Text, []));
    }

    // the continuation of a's pass runs on the pool after its task ends: wait for the task, then for a turn of the continuations
    private static async Task WaitForTheContinuationOf(Passes inner, string song)
    {
        await inner.Ended(song);
        TaskCompletionSource after = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = inner.Task(song).ContinueWith(_ => after.TrySetResult(), TaskScheduler.Default);
        await after.Task;
    }

    // a project whose passes end when the test says so, one per song; the notes of a song are one byte, its number
    private sealed class Passes : IFuseProject
    {
        public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);   // a pass that never starts or ends fails the test, it does not hang it

        private readonly ConcurrentDictionary<string, TaskCompletionSource<PulsePass?>> ends = new();
        private readonly ConcurrentDictionary<string, TaskCompletionSource<Action<string, byte[]>?>> starts = new();

        public string ProjectRoot { get; set; } = Path.GetTempPath();

        public SpecData Spec => throw new NotSupportedException();

        private static readonly SpecData Templates = Ample.Docs.SpecRoot.At(Ample.Testing.RepoRoot.Folder).LoadSpecData();

        public IReadOnlySet<string> StaleBlocks { get; } = new HashSet<string>();

        public Task<Action<string, byte[]>?> Started(string song) => Start(song).Task.WaitAsync(Limit);

        public Task<PulsePass?> Ended(string song) => End(song).Task.WaitAsync(Limit);

        public Task<PulsePass?> Task(string song) => End(song).Task;

        public void Forget(string song)
        {
            starts.TryRemove(song, out _);
            ends.TryRemove(song, out _);
        }

        public void Hand(string song, string key, byte value) => Start(song).Task.Result!(key, [value]);

        public void End(string song, byte value) =>
            End(song).TrySetResult(new PulsePass(new Dictionary<string, byte[]> { ["x.notes"] = [value] }, 1, (_, _) => null));

        public long FilesRevision { get; set; }

        public List<string>? Reads { get; init; }   // null: this test reads no song

        public Action? OnRead { get; set; }

        public Func<string, Task<WaveSource?>>? Look { get; set; }

        public AmpleDocument Parse(string text)
        {
            if (Reads is null) throw new NotSupportedException();
            lock (Reads) Reads.Add(text);
            OnRead?.Invoke();
            return Parser.Parse(text, Templates);
        }

        public Task<WaveSource?> CachedBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Look?.Invoke(block) ?? System.Threading.Tasks.Task.FromResult<WaveSource?>(null);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            System.Threading.Tasks.Task.FromResult<(WaveSource?, string)>((null, "none"));

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            System.Threading.Tasks.Task.FromResult<(byte[]?, int, string)>((null, 0, "none"));

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default)
        {
            Start(songPath).TrySetResult(ready);
            return End(songPath).Task;   // the cancel is not followed: the pass ends when the test says so, as a pass that was busy does
        }

        private TaskCompletionSource<Action<string, byte[]>?> Start(string song) =>
            starts.GetOrAdd(song, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

        private TaskCompletionSource<PulsePass?> End(string song) => ends.GetOrAdd(song, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }
}
