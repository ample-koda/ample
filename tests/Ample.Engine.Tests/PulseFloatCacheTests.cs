using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>The float segment cache is bounded like the 16-bit one: it only writes where the 16-bit disk is used, stays under its byte limit, and its memory budget adds up.</summary>
[Trait("Category", "Engine")]
public sealed class PulseFloatCacheTests(ITestOutputHelper output)
{
    private const string Song = "composition \"fc\" { ample 3  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "piano keys at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "delay fx {\n  time 300 ms\n  feedback 40 %\n  from keys.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    private static float[][] Segment(int frames, float v) => [Enumerable.Repeat(v, frames).ToArray(), Enumerable.Repeat(-v, frames).ToArray()];

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "float-cache-" + Guid.NewGuid().ToString("N"));

    private async Task<int> FilesAfterPlaying(bool keep)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using PulseSession session = await PulseSession.OpenAsync(
            rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(Song), rig.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Exact, Keep = keep }, output.WriteLine);
        short[] left = new short[4096], right = new short[4096];
        long got = 0;
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0 && session.TailEnd is not null && got >= session.TailEnd) break;
            if (n == 0) await Task.Delay(5);
            got += n;
        }

        string folder = Path.Combine(rig.ProjectRoot, ".ample", "pulse-float");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.amfs").Length : 0;
    }

    [Fact]
    public async Task Keep_off_writes_no_float_segment_file_and_Keep_on_does()
    {
        Assert.True(await FilesAfterPlaying(keep: true) > 0, "with Keep the float segments are written (so the check below can fail)");
        Assert.Equal(0, await FilesAfterPlaying(keep: false));
    }

    [Fact]
    public void The_folder_stays_under_its_limit_and_the_oldest_segments_go_first()
    {
        string dir = TempDir();
        try
        {
            const int Frames = 1000;
            long one = 28 + (4L * Frames * 2) + 32;
            FloatSegmentStore store = new(dir, 1L << 30, 5 * one);
            for (int i = 0; i < 40; i++)
            {
                store.Put("k", i * Frames, (i + 1) * Frames, Segment(Frames, i + 1));
                string newest = Directory.GetFiles(dir, "*.amfs").OrderByDescending(f => new FileInfo(f).CreationTimeUtc).First();
                File.SetLastWriteTimeUtc(newest, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
                Assert.True(Directory.GetFiles(dir, "*.amfs").Sum(f => new FileInfo(f).Length) <= 5 * one, "over the limit after put " + i);
                Assert.Equal(Math.Min(i + 1, 5), Directory.GetFiles(dir, "*.amfs").Length);   // only the oldest goes, never the whole folder
            }

            FloatSegmentStore fresh = new(dir, 1L << 30, 5 * one);   // a new run: what is on disk is what was kept
            Assert.Equal(5, Directory.GetFiles(dir, "*.amfs").Length);
            for (int i = 0; i < 35; i++) Assert.False(fresh.TryGet("k", i * Frames, (i + 1) * Frames, out _), "segment " + i + " is the oldest and was evicted");
            for (int i = 35; i < 40; i++) Assert.True(fresh.TryGet("k", i * Frames, (i + 1) * Frames, out _), "segment " + i + " is the newest and stays");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Sessions_that_share_a_folder_keep_it_near_its_limit_together()
    {
        string dir = TempDir();
        try
        {
            const int Frames = 1000, Sessions = 4, Limit = 64;
            long one = 28 + (4L * Frames * 2) + 32;
            FloatSegmentStore[] stores = [.. Enumerable.Range(0, Sessions).Select(_ => new FloatSegmentStore(dir, 1L << 30, Limit * one))];
            for (int i = 0; i < Limit; i++)
            {
                for (int s = 0; s < Sessions; s++) stores[s].Put("session " + s, i * Frames, (i + 1) * Frames, Segment(Frames, i + 1));
                int files = Directory.GetFiles(dir, "*.amfs").Length;
                // each session measures the folder again after a sixteenth of the limit (4 files, and the one that goes over it)
                Assert.True(files <= Limit + (Sessions * 5), $"{files} files after round {i}, the limit is {Limit}");
            }
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_memory_budget_equals_the_held_segments_after_concurrent_puts_and_holds()
    {
        string dir = TempDir();
        try
        {
            const int Frames = 100;
            long one = 4L * Frames * 2;
            FloatSegmentStore store = new(dir, 7 * one, 1L << 30);   // the memory budget resets every 7 segments
            Task[] tasks = [.. Enumerable.Range(0, 8).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < 200; i++)
                {
                    int n = (i * 8) + t;
                    store.Put("k", n * Frames, (n + 1) * Frames, Segment(Frames, n));
                    store.TryGet("k", ((n * 3) % 1600) * Frames, (((n * 3) % 1600) + 1) * Frames, out _);   // reads back from disk and holds again
                }
            }))];
            await Task.WhenAll(tasks);
            Assert.Equal(store.Count * one, store.HeldBytes);
            Assert.True(store.HeldBytes <= 7 * one);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private static string PlannerSong() =>
        "composition \"plan\" { ample 3  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G\n}\n"
        + "bass synth at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
        + "master master {\n  from echo.audio -> audio\n}\n";

    private static async Task<(long Files, long Bytes)> Play(long limit)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(PlannerSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        string dir = Path.Combine(rig.ProjectRoot, "float-cache");
        Planner planner = new(EngineRig.Spec, doc, notes, 8, PulseSegmentPlannerTests.FromStart) { FloatDisk = dir, FloatDiskBytes = limit };
        for (int bar = 0; bar < 6; bar++) planner.RangeFloat("echo", PulseSegmentPlannerTests.Bar * bar, PulseSegmentPlannerTests.Bar * (bar + 1));
        string[] files = Directory.GetFiles(dir, "*.amfs");
        return (files.Length, files.Sum(f => new FileInfo(f).Length));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_small_cache_setting_bounds_the_float_folder_of_the_planner()
    {
        (long allFiles, long allBytes) = await Play(4L << 30);
        Assert.True(allFiles > 2, "the song makes several float segments");
        long limit = allBytes / 2;
        (long files, long bytes) = await Play(limit);
        Assert.True(files > 0 && files < allFiles, $"{files} of {allFiles} files stay");
        Assert.True(bytes <= limit, $"{bytes} bytes against a limit of {limit}");
    }

    [Fact]
    public void The_cache_setting_has_bounds_defaults_to_4_GiB_and_gives_both_disks_the_same_number()
    {
        Assert.Equal(4L << 30, PulseOptions.Default.CacheBytes);
        Assert.Equal(4L << 30, PulseOptions.Resolve(null, null).CacheBytes);
        Assert.Equal(512L << 20, PulseOptions.Resolve(new Dictionary<string, string> { ["cache"] = "512" }, null).CacheBytes);
        Assert.Equal(256L << 20, PulseOptions.Resolve(new Dictionary<string, string> { ["cache"] = "256" }, null).CacheBytes);
        Assert.Equal(1L << 40, PulseOptions.Resolve(new Dictionary<string, string> { ["cache"] = "1048576" }, null).CacheBytes);
        foreach (string bad in new[] { "255", "1048577", "0", "-5", "4 GiB", "", "1e3" })
        {
            Assert.NotNull(PulseOptions.Problem("cache", bad));
            Assert.Equal(4L << 30, PulseOptions.Resolve(new Dictionary<string, string> { ["cache"] = bad }, null).CacheBytes);   // invalid: the default
        }

        Assert.Null(PulseOptions.Problem("cache", "4096"));
        Assert.Contains("project", PulseOptions.SongProblem("cache", "4096"), StringComparison.Ordinal);   // a song cannot say it
        Assert.Equal(4L << 30, PulseOptions.Resolve(null, new Dictionary<string, string> { ["pulse.cache"] = "512" }).CacheBytes);
    }
}
