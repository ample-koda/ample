using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Testing;
using Ample.Tracker;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>The tests that look at what the tracker keeps for the whole process.</summary>
[CollectionDefinition("Tracker cache (process-wide)", DisableParallelization = true)]
public sealed class TrackerCacheAlone;

/// <summary>
/// The reading and the keeping of tracker music when things happen at once: a file that grows, a load that everybody left, a sample that changes, the memory that is cleared, and
/// two projects or visitors with the same text.
/// </summary>
[Collection("Tracker cache (process-wide)")]
public sealed class TrackerCacheTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);
    private static readonly TrackerLoaded Tiny = TrackerSongs.Load("tiny");
    private readonly string root = Directory.CreateTempSubdirectory("ample-tracker-cache-").FullName;
    private readonly string key = "test\n" + Guid.NewGuid().ToString("N");

    public void Dispose() => Directory.Delete(root, true);

    private static byte[] Wav(short value) => Ample.Audio.Engine.Wav.Encode(Enumerable.Repeat(value, 300).ToArray(), 44100);

    // a load that gives music made from one sample with this hash
    private static TrackerLoadResult Made(string sha) =>
        new(Tiny with { Files = [new TrackerFile("s.wav", "s.wav", sha)], Missing = [] }, null, null, [], null, []);

    private static string Sha(TrackerLoadResult result) => result.Loaded!.Files[0].Sha256;

    private Task<TrackerLoadResult> Start(OneSample reader, Func<CancellationToken, TrackerLoadResult> load, CancellationToken token = default) => Task.Factory.StartNew(
        () => TrackerModuleCache.Get(key, reader, TrackerLimits.Default, load, token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_that_grows_or_is_replaced_while_it_is_read_is_never_read_past_the_limit(bool replaced)
    {
        const long huge = 256L << 20;
        string file = Path.Combine(root, "a.wav");
        File.WriteAllBytes(file, Wav(1));
        int opened = 0;
        TrackerFileReader.BeforeBytes.Value = full =>
        {
            if (++opened > 1) return;
            string target = replaced ? full + ".new" : full;
            using (FileStream grow = new(target, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite)) grow.SetLength(huge);
            if (!replaced) return;
            // as an editor saves on Windows: the open file (shared for delete) may be renamed, but not overwritten while it is open
            File.Move(full, full + ".old");
            File.Move(target, full);
        };
        try
        {
            TrackerFileReader reader = TrackerFileReader.Of(BuildFiles.Of(root, null));
            long before = GC.GetAllocatedBytesForCurrentThread();
            AmpleException refused = Assert.Throws<AmpleException>(() => reader.Read("a.wav", 100_000));
            long took = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal("AMP5810", refused.DiagnosticCode);
            Assert.Contains("100000", refused.Message, StringComparison.Ordinal);
            Assert.True(took < 1 << 20, $"{took} bytes were reserved for a file over the limit");
            Assert.Equal(1, opened);   // the second look sees the length
        }
        finally
        {
            TrackerFileReader.BeforeBytes.Value = null;
        }
    }

    [Fact]
    public void The_hash_of_a_file_over_the_limit_is_not_worked_out()
    {
        string file = Path.Combine(root, "a.mod");
        using (FileStream big = File.Create(file)) big.SetLength(300_000);
        TrackerFileReader reader = TrackerFileReader.Of(BuildFiles.Of(root, null));
        Assert.Equal("AMP5810", Assert.Throws<AmpleException>(() => reader.Hash("a.mod", 299_999)).DiagnosticCode);
        Assert.False(FileHashCache.Reads.ContainsKey(file));
        // it grows between the look at its length and the read
        void Grow(string path)
        {
            if (path != file) return;
            using FileStream more = new(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            more.SetLength(900_000);
        }

        FileHashCache.BeforeRead += Grow;
        try
        {
            Assert.Null(FileHashCache.Sha256Within(file, 300_000));
        }
        finally
        {
            FileHashCache.BeforeRead -= Grow;
        }
    }

    [FfmpegFact]
    public void A_small_packed_sound_that_unpacks_past_the_limit_is_refused()
    {
        byte[] flac = File.ReadAllBytes(Path.Combine(TrackerSongs.Folder, "samples", "tick.flac"));
        AmpleException refused = Assert.Throws<AmpleException>(() => AudioFile.DecodeWav(flac, "tick.flac", 100, CancellationToken.None));
        Assert.Contains("larger", refused.Message, StringComparison.Ordinal);
        Assert.True(AudioFile.DecodeWav(flac, "tick.flac", 1 << 20, CancellationToken.None).Length > 100);
        using CancellationTokenSource stop = new();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => AudioFile.DecodeWav(flac, "tick.flac", 1 << 20, stop.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_plan_of_other_limits_does_not_answer(bool strictFirst)
    {
        TrackerPlanCache.Clear();
        TrackerPlayOptions options = new();
        TrackerPlan Ask(TrackerLimits limits) => TrackerPlanCache.Get(Tiny, options, limits, CancellationToken.None);
        void Refuse() => Assert.Equal("AMP5813", Assert.Throws<AmpleException>(() => Ask(new TrackerLimits { MaxTicks = 4 })).DiagnosticCode);
        if (strictFirst) Refuse();
        TrackerPlan plan = Ask(TrackerLimits.Default);
        Assert.Equal(TrackerPlayer.Prepare(Tiny.Module, options, TrackerLimits.Default, CancellationToken.None).LengthFrames, plan.LengthFrames);
        Refuse();
        Assert.Same(plan, Ask(new TrackerLimits()));
    }

    [Fact]
    public void Every_limit_that_a_player_works_with_has_a_plan_of_its_own()
    {
        TrackerPlanCache.Clear();
        TrackerPlan Ask(TrackerLimits limits) => TrackerPlanCache.Get(Tiny, new TrackerPlayOptions(), limits, CancellationToken.None);
        TrackerPlan plan = Ask(TrackerLimits.Default);
        string[] reading = [nameof(TrackerLimits.MaxFileBytes), nameof(TrackerLimits.MaxSampleBytes), nameof(TrackerLimits.MaxCells)];   // the module is there already
        foreach (System.Reflection.PropertyInfo limit in typeof(TrackerLimits).GetProperties().Where(p => p.GetMethod is { IsStatic: false }))
        {
            TrackerLimits half = new();
            limit.SetValue(half, Convert.ChangeType(Convert.ToInt64(limit.GetValue(half), null) / 2, limit.PropertyType, null));
            TrackerPlan other = Ask(half);
            Assert.True(ReferenceEquals(plan, other) == reading.Contains(limit.Name), limit.Name);
            Assert.Same(other, Ask(half));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_load_that_everybody_left_is_not_kept(bool anotherFinishedFirst)
    {
        using Gated old = new("a");
        using CancellationTokenSource stop = new();
        OneSample reader = new() { Sha = "a" };
        Task<TrackerLoadResult> left = Start(reader, old.Load, stop.Token);
        old.Reading.Wait(Long);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        TrackerLoadResult? newer = anotherFinishedFirst ? await Start(reader, _ => Made("a")).WaitAsync(Long) : null;
        old.Go.Set();
        Assert.False(await old.Kept.Task.WaitAsync(Long));
        bool loaded = false;
        TrackerLoadResult now = await Start(reader, _ =>
        {
            loaded = true;
            return Made("a");
        }).WaitAsync(Long);
        Assert.Equal(!anotherFinishedFirst, loaded);
        if (newer is not null) Assert.Same(newer, now);
        Assert.NotSame(old.Result, now);
    }

    [Fact]
    public async Task Who_joins_a_load_after_a_sample_changed_gets_the_new_sample()
    {
        using Gated old = new("a");
        OneSample reader = new() { Sha = "a" };
        Task<TrackerLoadResult> first = Start(reader, old.Load);
        old.Reading.Wait(Long);
        reader.Sha = "b";
        int loads = 0;
        using ManualResetEventSlim joined = new();
        TrackerModuleCache.Waits.Value = joined.Set;
        Task<TrackerLoadResult> second = Start(reader, _ =>
        {
            loads++;
            return Made("b");
        });
        TrackerModuleCache.Waits.Value = null;
        Assert.True(joined.Wait(Long));
        old.Go.Set();
        Assert.Equal("a", Sha(await first.WaitAsync(Long)));    // it asked before the change
        Assert.Equal("b", Sha(await second.WaitAsync(Long)));
        Assert.Equal(1, loads);                                  // once more, not for ever
    }

    [Fact]
    public async Task Clearing_the_memory_while_a_load_runs_keeps_nothing_and_the_caller_gets_its_music()
    {
        using Gated old = new("a");
        OneSample reader = new() { Sha = "a" };
        Task<TrackerLoadResult> first = Start(reader, old.Load);
        old.Reading.Wait(Long);
        TrackerModuleCache.Clear();
        old.Go.Set();
        Assert.Same(old.Result, await first.WaitAsync(Long));
        Assert.False(await old.Kept.Task.WaitAsync(Long));
        Assert.NotSame(old.Result, await Start(reader, _ => Made("a")).WaitAsync(Long));
    }

    [Fact]
    public async Task One_that_gives_up_leaves_the_load_to_the_other()
    {
        using Gated old = new("a");
        using CancellationTokenSource stop = new();
        OneSample reader = new() { Sha = "a" };
        Task<TrackerLoadResult> gone = Start(reader, old.Load, stop.Token);
        old.Reading.Wait(Long);
        using ManualResetEventSlim joined = new();
        TrackerModuleCache.Waits.Value = joined.Set;
        Task<TrackerLoadResult> stays = Start(reader, _ => throw new InvalidOperationException("a second load"));
        TrackerModuleCache.Waits.Value = null;
        Assert.True(joined.Wait(Long));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        old.Go.Set();
        Assert.Same(old.Result, await stays.WaitAsync(Long));
        Assert.True(await old.Kept.Task.WaitAsync(Long));
    }

    [Fact]
    public void The_main_files_count_and_the_oldest_goes_first()
    {
        TrackerModuleCache.Clear();
        Assert.Equal(0, TrackerModuleCache.Bytes);
        string text = new('x', 1_000_000);
        TrackerModuleCache.MainFile Main(string path) =>
            TrackerModuleCache.MainOf("/project", path, "h", () => new TrackerModuleCache.MainFile(new TrackerFile(path, path, "h"), text));
        TrackerModuleCache.MainFile first = Main("0");
        Assert.InRange(TrackerModuleCache.Bytes, 2_000_000, 2_100_000);
        for (int i = 1; i < TrackerModuleCache.MostEntries; i++) Main(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Same(first, Main("0"));      // asked again, so 1 is the oldest now
        Main("one more");
        Assert.Same(first, Main("0"));
        bool again = false;
        TrackerModuleCache.MainOf("/project", "1", "h", () =>
        {
            again = true;
            return first;
        });
        Assert.True(again);
        TrackerModuleCache.Clear();
        Assert.Equal(0, TrackerModuleCache.Bytes);
    }

    [Fact]
    public void Sent_files_never_push_out_a_project()
    {
        TrackerKept<string> kept = new(8, 800);
        kept.Keep("project", "p", 500, sent: false);
        for (int i = 0; i < 20; i++) kept.Keep("sent " + i, "s", 90, sent: true);
        Assert.Equal("p", kept.Find("project"));
        Assert.Equal((3, 680L), (kept.Count, kept.Bytes));      // a quarter of the entries, a quarter of the bytes
        kept.Keep("sent large", "s", 201, sent: true);
        Assert.Null(kept.Find("sent large"));
        kept.Keep("project 2", "q", 400, sent: false);
        Assert.Null(kept.Find("project"));
        Assert.Equal("q", kept.Find("project 2"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_size_is_about_the_memory_it_takes(bool samples)
    {
        TrackerLoaded Make()
        {
            if (!samples) return TextOf(3000);
            TrackerSample wave = Tiny.Module.Samples[0];
            TrackerPattern pattern = new(64, 32, [.. new TrackerCell[64 * 32]]);
            return Tiny with
            {
                Text = new string('t', 2_000_000),
                Module = Tiny.Module with
                {
                    Samples = [.. Enumerable.Range(0, 20).Select(_ => wave with { Encoding = SampleEncoding.Pcm8, Frames = 1_000_000, Channels = 1, Data = new short[1_000_000] })],
                    Patterns = [.. Enumerable.Range(0, 200).Select(_ => pattern with { Cells = [.. new TrackerCell[64 * 32]] })],
                    Original = new byte[21_000_000],
                },
            };
        }

        long counted = 0;

        // a method of its own: a debug build keeps a local until its method ends, and the next measurement would start with it
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        long Once()
        {
            long before = Settled();
            TrackerLoaded loaded = Make();
            long taken = Settled() - before;
            counted = TrackerSize.Of(loaded);
            GC.KeepAlive(loaded);
            return taken;
        }

        // the middle one of five: what earlier tests of this process left behind can still go away during one of them, and that once made the measured memory negative
        _ = Make();
        List<long> all = [];
        for (int i = 0; i < 5; i++) all.Add(Once());

        long measured = all.Order().ElementAt(2);
        double ratio = (double)counted / measured;
        output.WriteLine(FormattableString.Invariant($"counted {counted}, measured {measured} of {string.Join(", ", all)}, ratio {ratio:0.000}"));
        Assert.InRange(ratio, samples ? 0.95 : 0.6, samples ? 1.05 : 1.6);
    }

    private static long Settled()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    // a text of many patterns, loaded as a file is
    private static TrackerLoaded TextOf(int patterns)
    {
        string text = TrackerSongs.Text("tiny");
        int at = text.IndexOf("\npattern ", StringComparison.Ordinal) + 1;
        string one = text[at..text.IndexOf("\nsequence ", StringComparison.Ordinal)], first = one[..one.IndexOf('\n', StringComparison.Ordinal)];
        StringBuilder all = new(text);
        for (int i = 100; i < 100 + (patterns / 20); i++)
        {
            all.Append('\n').Append(System.Text.RegularExpressions.Regex.Replace(first, @"^pattern \d+", "pattern " + i)).Append(one[first.Length..]);
        }

        TrackerLoadResult result = TrackerFiles.TryLoadText(
            BuildFiles.Of(TrackerSongs.Folder, null), all.ToString(), string.Empty, "none", null, TrackerLimits.Default with { MaxIssues = 199 }, CancellationToken.None);
        TrackerModuleCache.Clear();
        return result.Loaded ?? throw new InvalidOperationException(result.Message);
    }

    [Fact]
    public void Two_projects_with_the_same_text_keep_their_own_samples()
    {
        string one = Path.Combine(root, "one"), two = Path.Combine(root, "two");
        foreach ((string project, short value) in new[] { (one, (short)1000), (two, (short)2000) })
        {
            TrackerSongs.CopyTo(project, "tiny");
            File.WriteAllBytes(Path.Combine(project, "trackers", "samples", "tick.wav"), Wav(value));
        }

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal((1000, one), Sample(one));
            Assert.Equal((2000, two), Sample(two));
        }

        (int, string) Sample(string project)
        {
            TrackerLoaded loaded = TrackerFiles.TryLoadFile(
                BuildFiles.Of(project, null), "trackers/tiny.ampletracker", null, TrackerLimits.Default, CancellationToken.None).Loaded!;
            Assert.All(loaded.Files, f => Assert.StartsWith(project, f.Full, StringComparison.Ordinal));
            return (loaded.Module.Samples[2].Data.Span[50], project);
        }
    }

    [Fact]
    public void The_same_module_under_two_names_names_the_file_that_was_asked_for()
    {
        byte[] module = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.Mod);
        foreach (string name in new[] { "one.mod", "two.mod" }) File.WriteAllBytes(Path.Combine(root, name), module);
        foreach (string name in new[] { "one.mod", "two.mod", "one.mod" })
        {
            TrackerLoadResult result = TrackerFiles.TryLoad(
                BuildFiles.Of(root, null), TrackerSongs.Block(("file", name), ("samples", "shared")), TrackerLimits.Default, CancellationToken.None);
            Assert.NotNull(result.Loaded);
            Assert.Equal(name, result.Files[0].Path);
        }
    }

    [Fact]
    public void Two_visitors_never_get_a_sample_a_path_or_a_message_of_the_other()
    {
        BuildFiles alice = Visitor("alice", 1000), bob = Visitor("bob", 2000);
        for (int i = 0; i < 3; i++)
        {
            foreach ((BuildFiles files, string name, short value) in new[] { (alice, "alice", (short)1000), (bob, "bob", (short)2000) })
            {
                TrackerLoadResult result = TrackerFiles.TryLoadFile(files, "song.ampletracker", null, TrackerLimits.Default, CancellationToken.None);
                TrackerLoaded loaded = result.Loaded!;
                Assert.Equal(value, loaded.Module.Samples[2].Data.Span[50]);
                Assert.True(loaded.Sent);

                // the same text with a sample that is not there, and the same module under a name of their own
                TrackerLoadResult missing = TrackerFiles.TryLoadFile(files, name + "/gone.ampletracker", null, TrackerLimits.Default, CancellationToken.None);
                TrackerLoadResult module = TrackerFiles.TryLoadFile(files, name + "/song.mod", null, TrackerLimits.Default, CancellationToken.None);
                // the same music to the last sample, from a folder of their own: one plan would do for the sound
                TrackerLoaded own = TrackerFiles.TryLoadFile(files, name + "/own.ampletracker", null, TrackerLimits.Default, CancellationToken.None).Loaded!;
                Assert.NotNull(module.Loaded);
                TrackerPlan plan = TrackerPlanCache.Get(own, TrackerSongs.Settings(own, TrackerSongs.Block()).Options, TrackerLimits.Default, CancellationToken.None);
                string other = name == "alice" ? "bob" : "alice";
                IEnumerable<string> said = missing.Loaded!.Missing.Select(m => m.Sentence + m.Name + m.Folder)
                    .Concat(missing.Files.Concat(module.Files).Select(f => f.Path + f.Full))
                    .Concat(plan.Module.Samples.Select(s => s.TextPath))
                    .Append(module.Message ?? string.Empty);
                Assert.All(said, s => Assert.DoesNotContain(other, s, StringComparison.Ordinal));
                Assert.Contains(module.Files, f => f.Path == name + "/song.mod");
                Assert.Contains(plan.Module.Samples, s => s.TextPath.Contains(name, StringComparison.Ordinal));
            }
        }

        static BuildFiles Visitor(string name, short value)
        {
            byte[] module = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.Mod);
            string text = TrackerSongs.Text("tiny");
            byte[]? Read(string path)
            {
                if (path == "song.ampletracker") return Encoding.UTF8.GetBytes(text);
                if (path == name + "/gone.ampletracker") return Encoding.UTF8.GetBytes(text.Replace("samples/tick.wav", "samples/" + name + "-tick.wav", StringComparison.Ordinal));
                if (path == name + "/own.ampletracker") return Encoding.UTF8.GetBytes(text.Replace("samples/tick.wav", "samples/" + name + "/saw.wav", StringComparison.Ordinal));
                if (path == name + "/song.mod") return module;
                return path.EndsWith("tick.wav", StringComparison.Ordinal) && !path.Contains('-', StringComparison.Ordinal) ? Wav(value)
                    : path.EndsWith("pluck.wav", StringComparison.Ordinal) || path.EndsWith("saw.wav", StringComparison.Ordinal) ? Wav(5) : null;
            }

            return new BuildFiles(string.Empty, null, _ => null, Read);
        }
    }

    // a load that waits until the test lets it go, also after it was cancelled
    private sealed class Gated : IDisposable
    {
        public Gated(string sha)
        {
            Result = Made(sha);
        }

        public TrackerLoadResult Result { get; }

        public ManualResetEventSlim Reading { get; } = new();

        public ManualResetEventSlim Go { get; } = new();

        public TaskCompletionSource<bool> Kept { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TrackerLoadResult Load(CancellationToken token)
        {
            TrackerModuleCache.Decided.Value = kept => Kept.TrySetResult(kept);
            Reading.Set();
            Assert.True(Go.Wait(Long, CancellationToken.None));
            return Result;
        }

        public void Dispose()
        {
            Go.Set();
            Reading.Dispose();
        }
    }

    private sealed class OneSample : TrackerFileReader
    {
        private volatile string sha = string.Empty;

        public string Sha { get => sha; set => sha = value; }

        public override string Scope => "/test";

        public override string? Find(string path) => path;

        public override string? Hash(string path, long most) => sha;

        public override (byte[] Bytes, TrackerFile File)? Read(string path, long most) => null;

        public override byte[]? Decode(byte[] bytes, string name, long most, CancellationToken token) => null;
    }
}
