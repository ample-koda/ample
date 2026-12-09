using System.Diagnostics;
using System.Text;
using Ample.Language;
using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>
/// A Remix build answers as soon as its master is kept; the copy of its blocks into the shared cache and the deletion of its workspace run after the answer (LiteBuildTail), to their end,
/// within a time limit, and safely next to other builds.
/// </summary>
public sealed class LiteBuildTailTests : IDisposable
{
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-tail-" + Guid.NewGuid().ToString("N"));
    private readonly SpecData spec = Ample.Docs.SpecRoot.At(FindRoot()).LoadSpecData();

    private string Cache => LiteBuildCache.CacheFolder(home);

    public void Dispose()
    {
        try
        {
            Directory.Delete(home, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temp folder that is still open is left to the system
        }
    }

    [Fact]
    public async Task The_answer_comes_before_a_slow_copy_into_the_cache_and_the_cache_is_filled_afterwards()
    {
        string song = Song(4, 1);
        LiteBuildTail tail = new(_ => { });
        using ManualResetEventSlim open = new(false);
        LiteBuildCache.BeforeTake = () => open.Wait(TimeSpan.FromSeconds(60));
        Task<LiteBuildResult> build = LiteBuilder.BuildAsync(spec, home, "a.amplet", [new LiteFile("a.amplet", Encoding.UTF8.GetBytes(song))], LiteLimits.Default,
            new LiteOutputs(), CancellationToken.None, null, null, Cache, tail);
        LiteBuildCache.BeforeTake = null;
        try
        {
            // the copy waits for the test, so a build that waits for its copy never answers
            Task first = await Task.WhenAny(build, Task.Delay(TimeSpan.FromSeconds(40)));
            Assert.Same(build, first);
            LiteBuildResult result = await build;
            Assert.True(result.Ok, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
            Assert.False(tail.WhenIdleAsync().IsCompleted);
            // the tail owns the workspace until the copy is done: the takebank of the build is still there
            Assert.Single(Directory.GetDirectories(LiteWorkspace.WorkRoot(home)));
        }
        finally
        {
            open.Set();
        }

        await tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Empty(Directory.GetDirectories(LiteWorkspace.WorkRoot(home)));
        Assert.True(await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync() > 0);
        (LiteBuildResult again, List<string> log) = await Build(song, "b.amplet", new LiteBuildTail(_ => { }));
        Assert.True(again.Ok);
        Assert.Contains("s0: cached.", log);
        Assert.Contains("m0: cached.", log);
    }

    [Fact]
    public async Task Two_builds_at_once_both_answer_and_leave_a_cache_that_holds_both()
    {
        List<string> lines = [];
        LiteBuildTail tail = new(line => { lock (lines) lines.Add(line); });
        string one = Song(6, 1), two = Song(6, 2);
        (LiteBuildResult, List<string>)[] both = await Task.WhenAll(Build(one, "a.amplet", tail), Build(two, "b.amplet", tail), Build(one, "c.amplet", tail));
        Assert.All(both, b => Assert.True(b.Item1.Ok, string.Join("; ", b.Item1.Diagnostics.Select(d => d.Message))));
        await tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(90));
        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.StartsWith("Block cache: ", l, StringComparison.Ordinal));
        Assert.Empty(Directory.GetDirectories(LiteWorkspace.WorkRoot(home)));
        long counted = await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync();
        long onDisk = Directory.EnumerateFiles(Path.Combine(Cache, ".ample", "data"), "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
        Assert.True(counted >= onDisk * 9 / 10 && onDisk > 0, $"counted {counted}, on disk {onDisk}");
        foreach (string song in new[] { one, two })
        {
            (LiteBuildResult again, List<string> log) = await Build(song, "d.amplet", null);
            Assert.True(again.Ok);
            Assert.Equal(14, log.Count(l => l.EndsWith(": cached.", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task A_build_that_starts_while_a_copy_runs_reads_the_cache_between_two_takes()
    {
        string song = Song(8, 3);
        LiteBuildTail tail = new(_ => { });
        Stopwatch clock = Stopwatch.StartNew();
        Task<long>? reader = null;
        int takes = 0;
        long copyStarted = 0;
        LiteBuildCache.BeforeTake = () =>
        {
            int n = Interlocked.Increment(ref takes);
            if (n == 1) copyStarted = clock.ElapsedMilliseconds;
            if (n == 2)
            {
                reader = Task.Run(async () =>
                {
                    long asked = clock.ElapsedMilliseconds;
                    await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync();
                    return clock.ElapsedMilliseconds - asked;
                });
            }
            Thread.Sleep(80);
        };
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, "a.amplet", [new LiteFile("a.amplet", Encoding.UTF8.GetBytes(song))], LiteLimits.Default,
            new LiteOutputs(), CancellationToken.None, null, null, Cache, tail);
        LiteBuildCache.BeforeTake = null;
        Assert.True(result.Ok);
        await tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        long storeEnded = clock.ElapsedMilliseconds;
        Assert.NotNull(reader);
        long waited = await reader;
        // with the lock held for the whole copy (18 takes of at least 80 ms) the reader would wait for nearly all of it; one take at a time lets it in after a take or two
        long copy = storeEnded - copyStarted;
        Assert.True(waited < copy / 2, $"the reader waited {waited} ms of a copy of {copy} ms ({takes} takes)");
    }

    [Fact]
    public async Task A_stopped_build_hands_its_finished_blocks_to_the_tail_too()
    {
        string song = Song(12, 4);
        LiteBuildTail tail = new(_ => { });
        using CancellationTokenSource cancel = new();
        int rendered = 0;
        void Told(string text, double fraction)
        {
            if (text.EndsWith(": rendered.", StringComparison.Ordinal) && Interlocked.Increment(ref rendered) == 3) cancel.Cancel();
        }

        try
        {
            await LiteBuilder.BuildAsync(spec, home, "a.amplet", [new LiteFile("a.amplet", Encoding.UTF8.GetBytes(song))], LiteLimits.Default, new LiteOutputs(), cancel.Token,
                Told, null, Cache, tail);
        }
        catch (OperationCanceledException)
        {
            // the stop that was asked for (a build that still ends is fine too)
        }

        await tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync() > 0, "nothing was kept");
        Assert.Empty(Directory.GetDirectories(LiteWorkspace.WorkRoot(home)));
    }

    [Fact]
    public async Task A_piece_of_work_that_runs_past_the_limit_is_stopped_and_its_clean_up_still_runs()
    {
        List<string> lines = [];
        bool cleaned = false;
        LiteBuildTail tail = new(line => { lock (lines) lines.Add(line); }, TimeSpan.FromMilliseconds(200));
        Assert.True(tail.TryRun(async stop => { await Task.Delay(Timeout.Infinite, stop); return "never"; }, () => cleaned = true));
        Assert.True(tail.TryRun(_ => throw new IOException("disk"), null));
        await tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(cleaned);
        Assert.Contains(lines, l => l.StartsWith("Stopped after", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Failed after", StringComparison.Ordinal) && l.Contains("IOException", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_worker_that_hangs_after_its_answer_is_stopped_at_the_tail_limit_and_its_folder_is_gone()
    {
        string work = Path.Combine(home, "job-hangs");
        Directory.CreateDirectory(work);
        await File.WriteAllTextAsync(Path.Combine(work, "out.wav"), "x");
        using Process hanging = Hanging();
        int id = hanging.Id;
        LiteIsolation isolation = new("unused", "unused", TimeSpan.FromSeconds(1));
        Assert.True(isolation.HandOver(hanging, work, new CancellationTokenSource(), new CancellationTokenSource()));
        await isolation.Tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(Directory.Exists(work));
        Assert.True(Gone(id), "the worker still runs after the tail limit");
    }

    [Fact]
    public async Task At_most_four_workers_go_on_after_their_answer()
    {
        LiteIsolation isolation = new("unused", "unused", TimeSpan.FromSeconds(2));
        List<Process> started = [];
        List<int> ids = [];
        try
        {
            for (int i = 0; i < LiteIsolation.MaxAfterAnswer; i++)
            {
                Process p = Hanging();
                started.Add(p);
                ids.Add(p.Id);
                Assert.True(isolation.HandOver(p, Path.Combine(home, "job-" + i), new CancellationTokenSource(), new CancellationTokenSource()));
            }

            using Process extra = Hanging();
            Assert.False(isolation.HandOver(extra, Path.Combine(home, "job-x"), new CancellationTokenSource(), new CancellationTokenSource()));
            extra.Kill(entireProcessTree: true);
            await isolation.Tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));
            // the tail disposes the processes it ends, so their ids are read before the hand-over
            Assert.All(ids, id => Assert.True(Gone(id)));
        }
        finally
        {
            foreach (Process p in started) p.Dispose();
        }
    }

    [Fact]
    public async Task Builds_in_this_process_hold_at_most_the_cap_of_workspaces_after_their_answers()
    {
        // review P2-6: a slow copy (300 ms a take) and 9 builds one after another held up to 7 workspaces before the cap reached this path
        // (seeds 5 to 13 keep the pitches of Song within MIDI 0 to 127)
        List<string> lines = [];
        LiteBuildTail tail = new(line => { lock (lines) lines.Add(line); });
        int most = 0, mostActive = 0;
        using CancellationTokenSource stopWatching = new();
        string work = LiteWorkspace.WorkRoot(home);
        Task watcher = Task.Run(async () =>
        {
            while (!stopWatching.IsCancellationRequested)
            {
                int held = Directory.Exists(work) ? Directory.GetDirectories(work).Length : 0;
                most = Math.Max(most, held);
                mostActive = Math.Max(mostActive, tail.Active);
                await Task.Delay(10).ConfigureAwait(false);
            }
        });
        LiteBuildCache.BeforeTake = () => Thread.Sleep(300);
        try
        {
            for (int n = 1; n <= 9; n++)
            {
                LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, $"b{n}.amplet", [new LiteFile($"b{n}.amplet", Encoding.UTF8.GetBytes(Song(4, 4 + n)))],
                    LiteLimits.Default, new LiteOutputs(), CancellationToken.None, null, null, Cache, tail).WaitAsync(TimeSpan.FromSeconds(60));
                Assert.True(result.Ok, $"build {n}: " + string.Join("; ", result.Diagnostics.Select(d => d.Message)));
                // between two builds only the tails hold workspaces
                int held = Directory.GetDirectories(work).Length;
                Assert.True(held <= LiteBuildTail.MaxAfterAnswer, $"after build {n}: {held} workspaces held");
            }
        }
        finally
        {
            LiteBuildCache.BeforeTake = null;
        }

        await tail.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(120));
        await stopWatching.CancelAsync();
        await watcher;
        Assert.True(mostActive <= LiteBuildTail.MaxAfterAnswer, $"{mostActive} tails ran at once");
        // the build that runs holds one workspace of its own next to the tails
        Assert.True(most <= LiteBuildTail.MaxAfterAnswer + 1, $"{most} workspaces held at once");
        Assert.Contains(lines, l => l.StartsWith("Not kept in the block cache: ", StringComparison.Ordinal));
        Assert.Empty(Directory.GetDirectories(work));
        Assert.Equal(0, tail.Active);
    }

    // a program that runs for two minutes and writes a line now and then (no shell): stands for a worker that does not end after its answer
    private static Process Hanging()
    {
        ProcessStartInfo info = new(OperatingSystem.IsWindows() ? "ping" : "sleep") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        string[] arguments = OperatingSystem.IsWindows() ? ["-n", "120", "127.0.0.1"] : ["120"];
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new InvalidOperationException("no process");
    }

    // a killed child is reaped a moment after the kill (until then it is a zombie that still has a process id on Linux)
    private static bool Gone(int id) => SpinWait.SpinUntil(() => !IsRunning(id), TimeSpan.FromSeconds(5));

    private static bool IsRunning(int id)
    {
        try
        {
            using Process p = Process.GetProcessById(id);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [Theory]
    [InlineData("{\"t\":\"tail\",\"text\":\"Block cache: 3 of 4 takes added. (1.0 s)\"}", "Block cache: 3 of 4 takes added. (1.0 s)")]
    [InlineData("{\"t\":\"log\",\"text\":\"x\",\"fraction\":1}", null)]
    [InlineData("{\"t\":\"tail\",\"text\":5}", "")]
    [InlineData("not json", null)]
    [InlineData("[1]", null)]
    [InlineData("{\"t\":7,\"text\":\"x\"}", null)]
    [InlineData("{\"t\":\"tail\",\"text\":\"a\\nb\\u001bc\"}", "a b c")]
    public void Only_the_tail_lines_of_a_worker_reach_the_server_log(string line, string? expected) => Assert.Equal(expected, LiteIsolation.TailLine(line));

    [Fact]
    public void A_tail_line_is_cut_short() => Assert.Equal(300, LiteIsolation.TailLine("{\"t\":\"tail\",\"text\":\"" + new string('a', 5000) + "\"}")!.Length);

    // voices of one long note each, mixed; the seed makes the songs of two tests differ, so a test never finds blocks of another one
    private static string Song(int voices, int seed)
    {
        StringBuilder text = new(FormattableString.Invariant($"composition \"t\" {{ ample 1  tempo 120  master-seed {seed} }}\n\n"));
        for (int i = 0; i < voices; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"midi-clip m{i} at 1 for 1 {{\n  notes 1:0:1:{30 + (seed * 7) + i}:100\n}}\n\nsynth s{i} at 1 for 1 {{\n  from m{i}.notes -> notes\n}}\n\n");
        }

        text.Append("mixer mix {\n");
        for (int i = 0; i < voices; i++) text.Append(System.Globalization.CultureInfo.InvariantCulture, $"  from s{i}.audio -> audio{i + 1}\n");
        text.Append("}\n\nmaster out {\n  from mix.audio -> audio\n}\n");
        return text.ToString();
    }

    private async Task<(LiteBuildResult Result, List<string> Log)> Build(string song, string name, LiteBuildTail? tail)
    {
        List<string> log = [];
        object gate = new();
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, name, [new LiteFile(name, Encoding.UTF8.GetBytes(song))], LiteLimits.Default, new LiteOutputs(),
            CancellationToken.None, (t, _) => { lock (gate) log.Add(t); }, null, Cache, tail);
        return (result, log);
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("AMPLE root not found.");
    }
}
