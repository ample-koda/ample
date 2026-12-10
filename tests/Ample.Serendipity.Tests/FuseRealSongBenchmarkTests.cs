using System.Diagnostics;
using System.Globalization;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Z76, W10: the Fuse load on a real, big song. Set AMPLE_BENCH_SONG to the song's file; it is copied into a temp folder first and the copy is read, never the original.
/// Without the variable the test does nothing. Only numbers (and block types) are printed, never names.
/// The tree is measured on one thread (as before W10), then with its heavy branches on the workers: the start delay (the rings filled), 30 s paced at real time
/// (the audio thread's share of each 10 ms buffer, and the misses: a buffer over its time or an empty ring), and how fast the workers render it unpaced.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class FuseRealSongBenchmarkTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int DeviceRate = 48000;   // the device rate of the measurements in plan/pulse before Z108
    private const int Buffer = 480;

    [Fact]
    public async Task A_real_song_is_measured_through_its_master_chain()
    {
        string? original = Environment.GetEnvironmentVariable("AMPLE_BENCH_SONG");
        if (string.IsNullOrEmpty(original) || !File.Exists(original)) return;
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_BENCH_SECONDS"), out int s) && s > 0 ? s : 30;
        string folder = Path.Combine(Path.GetTempPath(), "ample-realbench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        bool was = FuseWorkers.Enabled;
        try
        {
            string copy = Path.Combine(folder, "song.amplet");
            File.Copy(original, copy);
            string song = File.ReadAllText(copy);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Root());
            AmpleDocument parsed = session.Parse(song);
            string master = parsed.Blocks.First(b => b.Type == "master" && !b.Skipped).Name;
            FusePlan plan = FusePlan.For(parsed, session.Spec, master)!;
            Assert.NotNull(plan);
            // Z108: the tree runs at the song's rate (FuseChainHost.ChainRate), as the Studio runs it; AMPLE_BENCH_RATE=48000 measures it as before
            string? asked = Environment.GetEnvironmentVariable("AMPLE_BENCH_RATE");
            Rate = int.TryParse(asked, out int r) && r >= 8000 ? r : FuseChainHost.ChainRate(parsed);
            output.WriteLine($"FUSE-REAL rate {Rate} (song {FuseChainHost.ChainRate(parsed)}, device before Z108 {DeviceRate})");
            if (Environment.GetEnvironmentVariable("AMPLE_BENCH_ONE_THREAD") != "0")
            {
                FuseWorkers.Enabled = false;
                await Measure(session, song, parsed, plan, seconds, workers: false);
            }

            FuseWorkers.Enabled = true;
            int ringWas = FuseBranch.BackgroundMs;
            bool feedWas = FuseBranch.FeedsTakes, preciseWas = FuseWorkers.PreciseWaits;
            FuseWorkers.PreciseWaits = Environment.GetEnvironmentVariable("AMPLE_BENCH_PRECISE") != "0";   // Z105: 0 measures the timed waits from before
            output.WriteLine($"FUSE-REAL workers wait {(FuseWorkers.PreciseWaits ? "with a high-resolution timer" : "as before (WaitOne 2 ms, 0 when a ring was not ready)")}");
            FuseBranch.FeedsTakes = Environment.GetEnvironmentVariable("AMPLE_BENCH_FEED") != "0";   // Z104: 0 measures the one feeder thread
            output.WriteLine($"FUSE-REAL takes fed by {(FuseBranch.FeedsTakes ? "the workers of their branch" : "the one feeder thread")}");
            if (int.TryParse(Environment.GetEnvironmentVariable("AMPLE_BENCH_RING_MS"), out int ms) && ms > 0) FuseBranch.BackgroundMs = ms;
            try
            {
                await Measure(session, song, parsed, plan, seconds, workers: true);
            }
            finally
            {
                FuseBranch.BackgroundMs = ringWas;
                FuseBranch.FeedsTakes = feedWas;
                FuseWorkers.PreciseWaits = preciseWas;
            }
        }
        finally
        {
            FuseWorkers.Enabled = was;
            Directory.Delete(folder, recursive: true);
        }
    }

    private int Rate { get; set; } = DeviceRate;

    private static string P(double share) => (share * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static double At(List<double> sorted, double p) => sorted[Math.Min(sorted.Count - 1, Math.Max(0, (int)Math.Ceiling(p * sorted.Count) - 1))];

    private static string Line(string what, List<double> shares, long misses)
    {
        shares.Sort();
        return $"FUSE-REAL {what}: buffers {shares.Count}, average {P(shares.Average())}, p50 {P(At(shares, 0.50))}, p95 {P(At(shares, 0.95))}, p99 {P(At(shares, 0.99))}, "
            + $"worst {P(shares[^1])}, misses {misses}";
    }

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private async Task Measure(StudioSession session, string song, AmpleDocument parsed, FusePlan plan, int seconds, bool workers)
    {
        List<Stream> opened = [];
        Stopwatch made = Stopwatch.StartNew();
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, session.FirstSong, song, parsed, plan, Rate, 2, opened))!;
        output.WriteLine($"FUSE-REAL {(workers ? "workers" : "one thread")}: tree made in {made.Elapsed.TotalSeconds:0.0} s, {voice.AllMeters().Count} live blocks");
        try
        {
            int[] got = new int[Buffer * 2];
            if (!workers)
            {
                // as before W10: one thread, as fast as it goes, the time of each pull against the buffer's own time
                List<double> shares = [];
                long misses = 0;
                for (long frames = 0; frames < (long)Rate * seconds; frames += Buffer)
                {
                    Assert.True(SpinWait.SpinUntil(voice.Ready, 30000), "the takes did not read ahead");
                    long start = Stopwatch.GetTimestamp();
                    Assert.True(voice.Pull(got, Buffer) > 0);
                    double share = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency / ((double)Buffer / Rate);
                    shares.Add(share);
                    if (share > 1) misses++;
                }

                output.WriteLine(Line("one thread", shares, misses));
                Costs(voice, parsed);
                return;
            }

            IReadOnlyList<FuseBranch> rings = voice.Branches();
            Stopwatch delay = Stopwatch.StartNew();
            bool full = voice.Prime(0, 20000);
            output.WriteLine($"FUSE-REAL workers: {FuseWorkers.Shared.Count} workers, {rings.Count} rings, deepest ring path {voice.AheadFrames * 1000L / Rate} ms, "
                + $"start delay (rings filled) {delay.ElapsedMilliseconds} ms, full {full}");

            // paced at real time: a buffer every 10 ms, the audio thread never waits
            List<double> paced = new(Rate * seconds / Buffer);
            long missed = 0;
            long Underruns()
            {
                long sum = 0;
                for (int i = 0; i < rings.Count; i++) sum += rings[i].Underruns;
                return sum;
            }

            int gcs = GC.CollectionCount(0);
            foreach (FuseBranch ring in rings) ring.ResetStats();
            FuseWorkers.Shared.ResetStats();
            TakeFeeder.Shared.ResetStats();
            List<string> seconds1 = [];
            int perSecond = Rate / Buffer;
            long secondUnder = 0;
            // the device's thread plays at the highest priority (NAudio's WasapiOut), so the paced loop does too, above the workers
            ThreadPriority priorityWas = Thread.CurrentThread.Priority;
            if (Environment.GetEnvironmentVariable("AMPLE_BENCH_PRIORITY") != "0") Thread.CurrentThread.Priority = ThreadPriority.Highest;
            long before = Underruns(), clock0 = Stopwatch.GetTimestamp();
            double tick = Stopwatch.Frequency * (double)Buffer / Rate;
            for (int b = 0; b < Rate * seconds / Buffer; b++)
            {
                long due = clock0 + (long)(b * tick);
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                long u = Underruns(), start = Stopwatch.GetTimestamp();
                voice.Pull(got, Buffer);
                double share = (Stopwatch.GetTimestamp() - start) / tick;
                paced.Add(share);
                if (share > 1 || Underruns() > u) missed++;
                if ((b + 1) % perSecond == 0)
                {
                    // Z104: once a second the emptiest ring (in ms of what it holds) and the underruns of that second
                    long least = long.MaxValue, now = Underruns();
                    foreach (FuseBranch ring in rings) least = Math.Min(least, ring.LowestFrames * 1000 / Rate);
                    foreach (FuseBranch ring in rings) ring.ResetStats();
                    seconds1.Add($"{(least == long.MaxValue ? 0 : least)}/{now - secondUnder}");
                    secondUnder = now;
                }
            }

            Thread.CurrentThread.Priority = priorityWas;
            double wallSeconds = (Stopwatch.GetTimestamp() - clock0) / (double)Stopwatch.Frequency;
            (long fills, long waits, long spins, double waited) = FuseWorkers.Shared.Stats;
            double feederBusy = TakeFeeder.Shared.BusySeconds / wallSeconds, workersWaited = waited / wallSeconds / Math.Max(1, FuseWorkers.Shared.Count + 1);
            output.WriteLine($"FUSE-REAL feeder: {TakeFeeder.Shared.Count} takes ({rings.Sum(r => r.Takes)} fed by their branch), {TakeFeeder.Shared.Passes} passes, "
                + $"busy {P(feederBusy)} of one core, "
                + $"worst pass {TakeFeeder.Shared.WorstPassSeconds * 1000:0.0} ms");
            output.WriteLine($"FUSE-REAL workers: {fills} chunks, {waits} idle waits, {spins} turns without work they could do, waited {P(workersWaited)} of their time, "
                + $"fills that found the takes not ready {rings.Sum(r => r.Starved)}, "
                + $"short pulls since the tree was made {rings.Sum(r => r.ShortPulls)}");
            output.WriteLine("FUSE-REAL per second (emptiest ring ms / underruns): " + string.Join(" ", seconds1));
            var worst = rings.Select((r, i) => (r, i)).Where(x => x.r.Underruns > 0).OrderByDescending(x => x.r.Underruns).Take(6)
                .Select(x => $"#{x.i} {x.r.Underruns} ({x.r.CapacityFrames * 1000 / Rate} ms{(x.r.Interactive ? ", interactive" : string.Empty)}, {P(x.r.SecondsPerFrame * Rate)})");
            output.WriteLine("FUSE-REAL rings with underruns: " + string.Join(", ", worst) + $" of {rings.Count(r => r.Underruns > 0)} rings");

            output.WriteLine(Line("workers, paced at real time (audio thread)", paced, missed) + $", ring underruns {Underruns() - before}, collections {GC.CollectionCount(0) - gcs}");

            // unpaced: the reader waits for the rings, so this is how fast all the cores render the tree
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                Stopwatch wall = Stopwatch.StartNew();
                int count = Rate * Math.Min(seconds, 10) / Buffer;
                for (int b = 0; b < count; b++) voice.Pull(got, Buffer);
                output.WriteLine($"FUSE-REAL workers, unpaced: {P(wall.Elapsed.TotalSeconds / ((double)count * Buffer / Rate))} of real time to render it");
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }

            double[] costs = [.. rings.Select(r => r.SecondsPerFrame * Rate).OrderByDescending(c => c)];
            output.WriteLine("FUSE-REAL ring costs (share of one core, with what is under them), top 8: " + string.Join(", ", costs.Take(8).Select(P)));
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream st in opened) st.Dispose();
        }
    }

    // the cost of the live blocks by block type (share of one core), and the whole demand against the cores
    private void Costs(FuseChainVoice voice, AmpleDocument parsed)
    {
        Dictionary<string, string> types = parsed.Blocks.GroupBy(b => b.Name).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);
        var byType = voice.AllMeters()
            .GroupBy(m => types.GetValueOrDefault(m.Block, "?"))
            .Select(g => (Type: g.Key, Count: g.Count(), Share: g.Sum(m => m.Meter.SecondsPerFrame * Rate)))
            .OrderByDescending(x => x.Share).ToList();
        double total = byType.Sum(x => x.Share);
        output.WriteLine($"FUSE-REAL demand: {P(total)} of one core in the live blocks, {Environment.ProcessorCount} logical cores");
        output.WriteLine("FUSE-REAL by type: " + string.Join(", ", byType.Take(12).Select(x => $"{x.Type} x{x.Count} {P(x.Share)}")));
        double[] top = [.. voice.AllMeters().Select(m => m.Meter.SecondsPerFrame * Rate).OrderByDescending(c => c)];
        output.WriteLine("FUSE-REAL costliest single blocks: " + string.Join(", ", top.Take(8).Select(P)));
    }
}
