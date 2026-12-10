#pragma warning disable CA1859 // the measurements go through the interface on purpose
using System.Diagnostics;
using Ample.Testing;
using Xunit.Abstractions;
using C = Ample.Core.Tests.PulseSegmentCacheTests;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A test that runs only when AMPLE_PULSE_MEASURE=1 (it measures for minutes; one run at a time, quiet machine).</summary>
public sealed class PulseMeasureFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="PulseMeasureFactAttribute"/> class.</summary>
    public PulseMeasureFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_PULSE_MEASURE") != "1") Skip = "measurement run: set AMPLE_PULSE_MEASURE=1";
    }
}

/// <summary>
/// Phase 5 measurements (plan/pulse/performance-ledger.md): the segment planner behind <see cref="ISegmentPlanner"/> run by the
/// <see cref="SegmentScheduler"/>, the exact-segment branch bottom <see cref="SegmentInput"/>, and the scheduler's own overhead, on the 20-chain song
/// of 32 bars. Every measured range is first compared bit for bit with Build's take (a wrong sound is never a fast number). Timings are for the machine
/// the test runs on. The numbers are printed and, when AMPLE_BENCH_OUT names a file, written as ledger records.
/// </summary>
public sealed class PulsePhase5MeasureTests(ITestOutputHelper output)
{
    private const int Bars = 32, Bar = P.Bar;
    private const string Series = "pulse-v1", Scenario = "P5-segment-engine";

    private static readonly Lazy<Task<C.Song>> Shared = new(async () =>
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        return await C.BuildAsync(rig, C.TwentyChains("Am F C G", out List<string> ends), ends);
    });

    private static Planner NewPlanner(C.Song song, SegmentStore store, StateLedger ledger) =>
        new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger);

    private static SegmentStore NewStore() => new(2L << 30, Bar, maxSegmentBars: 1);

    private static BenchLedger.Record Rec(string cache, string test, string notes)
    {
        BenchLedger.Record r = BenchLedger.Create(Series, Scenario, "milestone", cache, test, typeof(PulsePhase5MeasureTests).Assembly);
        r.Notes = notes;
        return r;
    }

    private void Report(BenchLedger.Record record, string id, string unit, IReadOnlyList<double> samples, string label)
    {
        double[] s = [.. samples.Order()];
        double Q(double q) => s[Math.Clamp((int)Math.Ceiling(q * s.Length) - 1, 0, s.Length - 1)];
        string text = $"{label} [{id}]: n={s.Length} p50={Q(0.5):0.###} {unit}";
        if (s.Length >= 20) text += $" p95={Q(0.95):0.###}";
        if (s.Length >= 100) text += $" p99={Q(0.99):0.###}";
        text += $" min={s[0]:0.###} max={s[^1]:0.###}" + (s.Length < 20 ? " (n<20: no p95)" : s.Length < 100 ? " (n<100: no p99)" : string.Empty);
        output.WriteLine(text);
        record.Samples(id, unit, samples);
    }

    private static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    private static void OnThread(Action body)
    {
        Exception? error = null;
        Thread t = new(() =>
        {
            try
            {
                body();
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        t.Start();
        t.Join();
        if (error is not null) throw new InvalidOperationException("measurement thread failed", error);
    }

    private static void SpinMs(double ms)
    {
        long end = Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000.0);
        while (Stopwatch.GetTimestamp() < end) Thread.SpinWait(20);
    }

    // 1. a segment request through ISegmentPlanner run by the scheduler (Interactive class, deadline = now), one bar in the middle of the take
    [PulseMeasureFact]
    public async Task Segment_request_latency_through_the_scheduler()
    {
        C.Song song = await Shared.Value;
        long a = (long)Bar * (Bars / 2), b = a + Bar;   // bar 17 of 32
        using SegmentScheduler scheduler = new(2);
        int serial = 0;

        (double Total, double Queue, double Run) Ask(ISegmentPlanner planner, int chain, out bool exactSound)
        {
            string block = song.Ends[chain];
            long started = 0, ran = 0;
            SegmentResult? result = null;
            long t0 = Stopwatch.GetTimestamp();
            SegmentTicket ticket = scheduler.Submit(new SegmentJob($"m{++serial}", SegmentClass.Interactive, t0, [block], scheduler.Generation, () =>
            {
                started = Stopwatch.GetTimestamp();
                result = planner.Range(new SegmentRequest(block, a, b), CancellationToken.None);
                ran = Stopwatch.GetTimestamp();
                return true;
            }));
            Assert.True(ticket.Wait(TimeSpan.FromMinutes(5)));
            long t1 = Stopwatch.GetTimestamp();
            Assert.Equal(SegmentJobEnd.Done, ticket.End);
            exactSound = result!.Exact && P.Differ(result.Frames, song.Wanted[chain], a, b) == 0;
            return (Ms(t0, t1), Ms(t0, started), Ms(started, ran));
        }

        foreach ((int chain, string what) in new[] { (0, "chain 0 (instrument, delay, reverb)"), (2, "chain 2 (instrument, chorus, delay, reverse)") })
        {
            // cold: nothing held, every sample a new store, ledger and planner (the state pass of the block's chain is in the number)
            BenchLedger.Record cold = Rec("cold", nameof(Segment_request_latency_through_the_scheduler), $"{what}, bar 17 of 32, store, ledger and planner new for each sample");
            List<double> total = [], queue = [], run = [];
            for (int i = 0; i < 20; i++)
            {
                SegmentStore store = NewStore();
                (double t, double q, double r) = Ask(NewPlanner(song, store, new StateLedger()), chain, out bool exact);
                Assert.True(exact, "cold request is Build's sound");
                (total, queue, run) = ([.. total, t], [.. queue, q], [.. run, r]);
            }

            Report(cold, $"segment.time.c{chain}", "ms", total, $"cold {what}");
            Report(cold, $"sched.submitToStart.c{chain}", "ms", queue, $"cold {what} (submit to job start)");
            Report(cold, $"segment.planner.c{chain}", "ms", run, $"cold {what} (inside the job)");
            BenchLedger.Append(cold);

            // warm, same planner: the bar is in the store (a hit); 300 samples
            SegmentStore warmStore = NewStore();
            StateLedger ledger = new();
            Planner planner = NewPlanner(song, warmStore, ledger);
            Ask(planner, chain, out bool first);
            Assert.True(first);
            BenchLedger.Record warm = Rec("warm", nameof(Segment_request_latency_through_the_scheduler), $"{what}, bar 17 of 32, the bar is held, same planner");
            (total, queue, run) = ([], [], []);
            for (int i = 0; i < 300; i++)
            {
                (double t, double q, double r) = Ask(planner, chain, out bool exact);
                Assert.True(exact);
                (total, queue, run) = ([.. total, t], [.. queue, q], [.. run, r]);
            }

            long hits = warmStore.Stats().Hits;
            Report(warm, $"segment.time.c{chain}", "ms", total, $"warm (store hit) {what}");
            Report(warm, $"sched.submitToStart.c{chain}", "ms", queue, $"warm {what} (submit to job start)");
            Report(warm, $"segment.planner.c{chain}", "ms", run, $"warm {what} (inside the job)");
            output.WriteLine($"  store hits after the warm samples: {hits}");
            BenchLedger.Append(warm);

            // warm, new planner each time (what a restarted request path sees): the store and the ledger are kept, the planner's memory of keys is empty
            BenchLedger.Record fresh = Rec("partial", nameof(Segment_request_latency_through_the_scheduler), $"{what}, bar 17 of 32, store and ledger kept, a new planner for each sample");
            (total, queue, run) = ([], [], []);
            for (int i = 0; i < 100; i++)
            {
                (double t, double q, double r) = Ask(NewPlanner(song, warmStore, ledger), chain, out bool exact);
                Assert.True(exact);
                (total, queue, run) = ([.. total, t], [.. queue, q], [.. run, r]);
            }

            Report(fresh, $"segment.time.c{chain}", "ms", total, $"store+ledger kept, new planner {what}");
            Report(fresh, $"segment.planner.c{chain}", "ms", run, $"store+ledger kept, new planner {what} (inside the job)");
            BenchLedger.Append(fresh);
        }
    }

    private sealed class InputRig : IDisposable
    {
        private readonly Thread feeder;
        private volatile bool stop;

        public InputRig(C.Song song, int chain, SegmentScheduler? scheduler)
        {
            Song = song;
            Chain = chain;
            Block = song.Ends[chain];
            Store = NewStore();
            Ledger = new StateLedger();
            Planner = NewPlanner(song, Store, Ledger);
            Length = Planner.Length(Block);
            short[][] whole = Planner.Range(Block, 0, Length);   // every bar of the take is held (the cold cost is measured elsewhere)
            Assert.Equal(0, P.Differ(whole, song.Wanted[chain], 0, Length));
            Input = new SegmentInput(Store, (s, e) => Planner.SegKey(Block, s, e), Length, windowBars: 4);
            feeder = new Thread(() =>
            {
                while (!stop)
                {
                    SegmentFeed r = Input.Feed();
                    if (r == SegmentFeed.Missing && scheduler is not null)
                    {
                        long from = Input.MissingStart, to = Input.MissingEnd;
                        SegmentTicket t = scheduler.Submit(new SegmentJob("fill" + from, SegmentClass.Interactive, Stopwatch.GetTimestamp(), [Block], scheduler.Generation, () =>
                        {
                            Planner.Range(Block, from, to);
                            return true;
                        }));
                        t.Wait(TimeSpan.FromMinutes(2));
                    }
                    else if (r != SegmentFeed.Filled)
                    {
                        Thread.Yield();
                    }
                }
            })
            { IsBackground = true, Name = "measure-feeder" };
            feeder.Start();
        }

        public C.Song Song { get; }

        public int Chain { get; }

        public string Block { get; }

        public SegmentStore Store { get; }

        public StateLedger Ledger { get; }

        public Planner Planner { get; }

        public long Length { get; }

        public SegmentInput Input { get; }

        // pull until audio, on the calling thread; returns the number of frames and checks them against Build's take
        public int PullFirst(long frame, short[] l, short[] r, out long missingSeen)
        {
            missingSeen = 0;
            long deadline = Stopwatch.GetTimestamp() + (30L * Stopwatch.Frequency);
            while (true)
            {
                int n = Input.Pull(l, r);
                if (n > 0)
                {
                    for (int i = 0; i < n; i++) Assert.True(l[i] == Song.Wanted[Chain][0][frame + i] && r[i] == Song.Wanted[Chain][1][frame + i], $"frame {frame + i} differs from Build");
                    return n;
                }

                if (missingSeen == 0 && Input.MissingStart >= 0) missingSeen = Stopwatch.GetTimestamp();
                Assert.True(Stopwatch.GetTimestamp() < deadline, "no audio within 30 s");
            }
        }

        public void Dispose()
        {
            stop = true;
            feeder.Join();
        }
    }

    // 2. seek to first audio through SegmentInput, with the segments held and not held (made by the scheduler on demand)
    [PulseMeasureFact]
    public async Task Seek_to_first_audio_through_a_segment_input()
    {
        C.Song song = await Shared.Value;
        using SegmentScheduler scheduler = new(2);
        const int Chain = 0;
        Random rng = new(5);
        long[] targets = [.. Enumerable.Range(0, 200).Select(_ => ((long)rng.Next(2, 26) * Bar) + rng.Next(0, Bar))];
        using InputRig rig = new(song, Chain, scheduler);
        short[] l = new short[128], r = new short[128];
        List<double> hit = [], miss = [], missKnown = [];

        OnThread(() =>
        {
            // park far away so the feeder is idle at the end of the take
            rig.Input.Seek(Bar * 30L);
            rig.PullFirst(Bar * 30L, l, r, out _);
            for (int i = 0; i < 30; i++)
            {
                long f = targets[i];
                rig.Input.Seek(f);
                rig.PullFirst(f, l, r, out _);   // warm-up of the paths
            }

            foreach (long f in targets)
            {
                rig.Input.Seek(Bar * 30L);
                rig.PullFirst(Bar * 30L, l, r, out _);
                long t0 = Stopwatch.GetTimestamp();
                rig.Input.Seek(f);
                rig.PullFirst(f, l, r, out _);
                hit.Add(Ms(t0, Stopwatch.GetTimestamp()));
            }

            // not in the store: the four bars of the window the seek lands in are removed first (the feeder asks the scheduler to make them)
            foreach (long f in targets.Take(60))
            {
                rig.Input.Seek(Bar * 30L);
                rig.PullFirst(Bar * 30L, l, r, out _);
                long windowStart = f / (4L * Bar) * 4L * Bar;
                for (long s = windowStart; s < windowStart + (4L * Bar); s += Bar) Assert.True(rig.Store.Remove(rig.Planner.SegKey(rig.Block, s, s + Bar), s, s + Bar));
                long t0 = Stopwatch.GetTimestamp();
                rig.Input.Seek(f);
                rig.PullFirst(f, l, r, out long known);
                long t1 = Stopwatch.GetTimestamp();
                miss.Add(Ms(t0, t1));
                if (known != 0) missKnown.Add(Ms(t0, known));
            }
        });

        BenchLedger.Record held = Rec("warm", nameof(Seek_to_first_audio_through_a_segment_input), "chain 0, 32 bars, window 4 bars, every segment held, worker feeds, polling thread pulls 128 frames; audio compared with Build");
        Report(held, "seek.firstAudio", "ms", hit, "seek to first audio, segments held");
        BenchLedger.Append(held);
        BenchLedger.Record missing = Rec("partial", nameof(Seek_to_first_audio_through_a_segment_input), "chain 0, the 4 bars of the target window removed from the store, ledger kept; the feeder asks the scheduler (Interactive) to make them");
        Report(missing, "seek.firstAudio", "ms", miss, "seek to first audio, window not in the store (made on demand, ledger warm)");
        if (missKnown.Count > 0) Report(missing, "seek.missingKnown", "ms", missKnown, "seek to the missing window being reported");
        BenchLedger.Append(missing);
        output.WriteLine($"  underruns counted by the input (frames asked while a seek waited): {rig.Input.Underruns}");
    }

    // 3. allocations on the pulling thread
    [PulseMeasureFact]
    public async Task Pulling_thread_allocations_in_steady_play_and_on_a_seek()
    {
        C.Song song = await Shared.Value;
        using InputRig rig = new(song, 0, null);
        short[] l = new short[480], r = new short[480];
        List<double> steady = [], onSeek = [];
        int fullPulls = 0, pulls = 0;
        long zero = 0;
        OnThread(() =>
        {
            rig.Input.Seek(Bar * 2L);
            rig.PullFirst(Bar * 2L, new short[64], new short[64], out _);
            for (int i = 0; i < 500; i++) rig.Input.Pull(l, r);   // warm-up
            long pace = Stopwatch.Frequency / 1000;   // one pull per millisecond: ten times real time, so the feeder is kept busy but ahead
            long next = Stopwatch.GetTimestamp();
            for (int i = 0; i < 5000; i++)
            {
                next += pace;
                while (Stopwatch.GetTimestamp() < next) Thread.SpinWait(10);
                long before = GC.GetAllocatedBytesForCurrentThread();
                int n = rig.Input.Pull(l, r);
                long after = GC.GetAllocatedBytesForCurrentThread();
                steady.Add(after - before);
                pulls++;
                if (n == 480) fullPulls++;
                if (after == before) zero++;
            }

            Random rng = new(11);
            short[] sl = new short[128], sr = new short[128];
            for (int i = 0; i < 200; i++)
            {
                long f = ((long)rng.Next(2, 26) * Bar) + rng.Next(0, Bar);
                long before = GC.GetAllocatedBytesForCurrentThread();
                rig.Input.Seek(f);
                int n = 0;
                long deadline = Stopwatch.GetTimestamp() + (10L * Stopwatch.Frequency);
                while (n == 0 && Stopwatch.GetTimestamp() < deadline) n = rig.Input.Pull(sl, sr);
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.True(n > 0);
                onSeek.Add(after - before);
                Thread.Sleep(2);
            }
        });

        output.WriteLine($"steady pulls: {pulls} of 480 frames, {fullPulls} gave all 480, {zero} allocated 0 bytes");
        BenchLedger.Record rec = Rec("warm", nameof(Pulling_thread_allocations_in_steady_play_and_on_a_seek), "GC.GetAllocatedBytesForCurrentThread around Pull (steady) and around Seek plus polling Pull until audio (seek); every segment held");
        Report(rec, "alloc.audioThread.steadyPull", "bytes", steady, "bytes per Pull, steady");
        Report(rec, "alloc.audioThread.seek", "bytes", onSeek, "bytes per Seek + pulls until audio");
        BenchLedger.Append(rec);
    }

    // 4. scheduler overhead and cancellation latency
    [PulseMeasureFact]
    public async Task Scheduler_overhead_and_cancellation_latency()
    {
        using (SegmentScheduler scheduler = new(2))
        {
            // submit to start and to end of an empty job (workers idle, parked on the queue lock)
            List<double> start = [], end = [];
            BenchLedger.Record rec = Rec("warm", nameof(Scheduler_overhead_and_cancellation_latency), "empty job, Interactive, two workers idle between samples");
            for (int i = 0; i < 1200; i++)
            {
                long started = 0;
                long t0 = Stopwatch.GetTimestamp();
                SegmentTicket t = scheduler.Submit(new SegmentJob("e" + i, SegmentClass.Interactive, t0, ["x"], scheduler.Generation, () =>
                {
                    started = Stopwatch.GetTimestamp();
                    return true;
                }));
                t.Wait(TimeSpan.FromSeconds(10));
                long t1 = Stopwatch.GetTimestamp();
                if (i >= 200)
                {
                    start.Add(Ms(t0, started));
                    end.Add(Ms(t0, t1));
                }

                Thread.Sleep(1);
            }

            Report(rec, "sched.submitToStart", "ms", start, "empty job, submit to start (1000 samples after 200 warm-up)");
            Report(rec, "sched.submitToDone", "ms", end, "empty job, submit to ticket ended");

            // per-chunk overhead: one job of 100000 empty chunks, repeated
            List<double> perChunk = [];
            for (int i = 0; i < 30; i++)
            {
                int n = 0;
                long t0 = Stopwatch.GetTimestamp();
                SegmentTicket t = scheduler.Submit(new SegmentJob("c" + i, SegmentClass.Interactive, t0, ["x"], scheduler.Generation, () => ++n >= 100_000));
                t.Wait(TimeSpan.FromMinutes(1));
                perChunk.Add(Ms(t0, Stopwatch.GetTimestamp()) * 1_000_000.0 / 100_000);
            }

            Report(rec, "sched.perChunk", "ns", perChunk, "per chunk of an empty job (one lock round trip per chunk)");

            // per chunk with a higher class job waiting at every boundary is not measured here (see the PR)
            BenchLedger.Append(rec);
        }

        // cancellation: Invalidate() while a job of fixed chunks runs; latency to the end of the running chunk
        BenchLedger.Record cancel = Rec("warm", nameof(Scheduler_overhead_and_cancellation_latency), "job of busy-wait chunks, Invalidate at a random phase of the running chunk");
        foreach ((double chunkMs, int count) in new[] { (1.0, 100), (10.0, 40) })
        {
            using SegmentScheduler scheduler = new(2);
            Random rng = new(3);
            List<double> toEnded = [], toLastChunk = [];
            for (int i = 0; i < count; i++)
            {
                long chunkStart = 0, lastChunkEnd = 0;
                int started = 0;
                SegmentTicket t = scheduler.Submit(new SegmentJob("k" + i, SegmentClass.Interactive, 0, ["blk"], scheduler.Generation, () =>
                {
                    Volatile.Write(ref chunkStart, Stopwatch.GetTimestamp());
                    Interlocked.Exchange(ref started, 1);
                    SpinMs(chunkMs);
                    Volatile.Write(ref lastChunkEnd, Stopwatch.GetTimestamp());
                    return false;
                }));
                while (Volatile.Read(ref started) == 0) Thread.SpinWait(10);
                SpinMs(chunkMs * (2 + rng.NextDouble()));   // a random phase of a later chunk
                long t0 = Stopwatch.GetTimestamp();
                scheduler.Invalidate("blk");
                Assert.True(t.Wait(TimeSpan.FromSeconds(10)));
                long t1 = Stopwatch.GetTimestamp();
                Assert.Equal(SegmentJobEnd.Superseded, t.End);
                toEnded.Add(Ms(t0, t1));
                toLastChunk.Add(Ms(t0, Volatile.Read(ref lastChunkEnd)));
            }

            Report(cancel, $"sched.cancel.chunk{chunkMs:0}ms", "ms", toEnded, $"Invalidate to ticket Superseded, chunks of {chunkMs:0} ms");
            Report(cancel, $"sched.cancel.lastChunk{chunkMs:0}ms", "ms", toLastChunk, $"Invalidate to the end of the job's last chunk, chunks of {chunkMs:0} ms");
        }

        // cancellation of a real planner request: the token of the request and Invalidate together, while a cold request (state pass) runs
        C.Song song = await Shared.Value;
        using (SegmentScheduler scheduler = new(2))
        {
            Random rng = new(9);
            List<double> toEnded = [], uncancelled = [];
            for (int i = 0; i < 20; i++)
            {
                using CancellationTokenSource cts = new();
                ISegmentPlanner planner = NewPlanner(song, NewStore(), new StateLedger());
                int started = 0;
                long t0 = Stopwatch.GetTimestamp();
                SegmentTicket t = scheduler.Submit(new SegmentJob("p" + i, SegmentClass.Interactive, 0, [song.Ends[0]], scheduler.Generation, () =>
                {
                    Interlocked.Exchange(ref started, 1);
                    planner.Range(new SegmentRequest(song.Ends[0], Bar * 16L, Bar * 17L), cts.Token);
                    return true;
                }));
                while (Volatile.Read(ref started) == 0) Thread.SpinWait(10);
                SpinMs(rng.NextDouble() * 120);
                long c0 = Stopwatch.GetTimestamp();
                cts.Cancel();
                scheduler.Invalidate(song.Ends[0]);
                Assert.True(t.Wait(TimeSpan.FromMinutes(2)));
                long c1 = Stopwatch.GetTimestamp();
                if (t.End == SegmentJobEnd.Done) uncancelled.Add(Ms(t0, c1));   // it finished before the cancel could act
                else toEnded.Add(Ms(c0, c1));
            }

            output.WriteLine($"cold planner request cancelled: {toEnded.Count} cancelled while running, {uncancelled.Count} had already finished");
            if (toEnded.Count > 0) Report(cancel, "sched.cancel.plannerRequest", "ms", toEnded, "cancel token + Invalidate to the ticket ended (cold request, random moment in its first 120 ms)");
        }

        BenchLedger.Append(cancel);
    }
}
