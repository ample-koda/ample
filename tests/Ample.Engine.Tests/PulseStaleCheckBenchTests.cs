using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// What the stale check of <see cref="SegmentJobs"/> (AnyWanted, asked by PlanContext.Check at every 377 frames of an effect) costs when
/// many threads make float effect segments for one window. Opt-in: AMPLE_PULSE_STALE_BENCH=1 (and -c Release). The song is ample 3 with
/// <c>STALE_CHAINS</c> (24, at most 24) chains of a synth, a reverb, a chorus and a width; no block plays its take, so every effect runs
/// in EffectFloat. The input never seeks: it stays wanted throughout. <c>STALE_THREADS</c> (4,12) is a list of thread counts of the work
/// ahead, <c>STALE_RUNS</c> (3) how often each case runs, <c>STALE_BARS</c> (8) how many bars are played; a value that cannot be used is
/// refused. The second measurement keeps every thread busy: one window job whose planner gives each of <c>STALE_THREADS</c> threads a
/// front of its own and a chain of cheap float effects (a volume, eight times), <c>STALE_FAN_BARS</c> (96) bars each, all with the one
/// obsolete function of the job, as the work ahead hands it on. It asks as often as a check can be asked.
/// <para>
/// Every case runs in three ways, in turn. "plain": the planner as it is, nothing measured but the whole; this is the one to compare with
/// another version of SegmentJobs (run this file in both trees). "timed": each check is timed. "timer": the same clock around a check that
/// answers false at once, so its time per check is what the clock itself costs. "timed" less "timer" is about what a check costs; both
/// are slower as a whole than "plain". The time in the check is a sum over all threads: it is not time that playback waited, and not a
/// part of the wall time.
/// The first measurement's wall time jumps by a factor of two between runs of the same code (the work ahead makes one or more windows
/// before the last frame is played, 2026-12-22): it says nothing about two versions unless it runs often. The second one is steady.
/// </para>
/// <para>
/// Do not measure this check with a stack sampler (dotnet-trace's thread time): it gave the check 69 % of the effect time where the
/// runtime's contention events counted 0.1 s of waiting in 25 s (2026-12-22). The likely reason, not proven: it can stop a thread only at
/// a safepoint, and after an effect's loop that is the check. A benchmark and not a test of speed: it asserts only that the sound was made
/// and the check was asked.
/// </para>
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class PulseStaleCheckBenchTests(ITestOutputHelper output)
{
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class StaleBenchFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (Environment.GetEnvironmentVariable("AMPLE_PULSE_STALE_BENCH") == "1" ? null : "a measurement: set AMPLE_PULSE_STALE_BENCH=1 to run it");
            set => base.Skip = value;
        }
    }

    private static int Number(string name, int fallback, int most) => BenchNumbers.One(name, Environment.GetEnvironmentVariable(name), fallback, most);

    private static int[] Threads() => BenchNumbers.List("STALE_THREADS", Environment.GetEnvironmentVariable("STALE_THREADS"), [4, 12], 256);

    private enum Way
    {
        Plain,
        Timed,
        Timer,
    }

    // every way comes first, second and third as often as the others over three runs
    private static IEnumerable<Way> Ways(int run) => Enumerable.Range(0, 3).Select(i => (Way)((run + i) % 3));

    // what one thread saw of the check; only its own thread writes it
    private sealed class Seen
    {
        public long Calls, Ticks, Slow, SlowTicks, Longest;
    }

    // the real planner; the obsolete function of a request is timed (or replaced) on its way in
    private sealed class Timed(ISegmentPlanner planner, bool timerOnly) : ISegmentPlanner, IDisposable
    {
        private static readonly long SlowFrom = Stopwatch.Frequency / 100_000;   // 10 microseconds: far over an uncontended lock

        public ThreadLocal<Seen> Counts { get; } = new(() => new Seen(), trackAllValues: true);

        public long Length(string block) => planner.Length(block);

        public void Dispose() => Counts.Dispose();

        public Func<bool>? Wrap(Func<bool>? obsolete)
        {
            if (obsolete is null) return null;
            Func<bool> asked = timerOnly ? static () => false : obsolete;
            return () =>
            {
                Seen seen = Counts.Value!;
                long t0 = Stopwatch.GetTimestamp();
                bool answer = asked();
                long took = Stopwatch.GetTimestamp() - t0;
                seen.Calls++;
                seen.Ticks += took;
                if (took >= SlowFrom)
                {
                    seen.Slow++;
                    seen.SlowTicks += took;
                }

                if (took > seen.Longest) seen.Longest = took;
                return answer;
            };
        }

        public SegmentResult Range(SegmentRequest request, CancellationToken token) =>
            planner.Range(request with { Obsolete = Wrap(request.Obsolete) }, token);
    }

    // one Range of a job made by many threads that never run out of work: thread i makes the bars of the last effect of its own chain, on a front of its own
    private sealed class FanOut(Planner planner, int threads, int fanBars, int bar) : ISegmentPlanner
    {
        public long Length(string block) => bar;

        public long FloatSegments;

        public SegmentResult Range(SegmentRequest request, CancellationToken token)
        {
            ThreadTeam.Run(
                threads,
                _ => planner.Fork(),
                (i, front, stop) =>
                {
                    for (int k = 0; k < fanBars; k++)
                    {
                        _ = ((ISegmentPlanner)front).Range(new SegmentRequest($"e{i}x{Deep - 1}", k * (long)bar, (k + 1) * (long)bar, false, request.Obsolete), stop);
                    }

                    Interlocked.Add(ref FloatSegments, front.FloatStore.Count);
                },
                Longest,
                token);
            return new SegmentResult([new short[request.To - request.From], new short[request.To - request.From]], true);
        }
    }

    private const int Deep = 8;
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(8);

    private static string FanSong(int threads, int bars)
    {
        StringBuilder s = new("composition \"stale\" { ample 3  tempo 120  master-seed 11 }\n");
        s.Append(CultureInfo.InvariantCulture, $"midi-clip n0 at 1 for {bars} {{\n  chords Am F C G\n}}\nbass s0 at 1 for {bars} {{\n  from n0.notes -> notes\n}}\n");
        for (int t = 0; t < threads; t++)
        {
            for (int d = 0; d < Deep; d++)
            {
                string from = d == 0 ? "s0" : $"e{t}x{d - 1}";
                s.Append(CultureInfo.InvariantCulture, $"volume e{t}x{d} {{\n  gain -1 dB\n  from {from}.audio -> audio\n}}\n");
            }
        }

        return s.Append("master master {\n  from e0x0.audio -> audio\n}\n").ToString();
    }

    [StaleBenchFact]
    public async Task The_stale_check_when_every_thread_makes_cheap_float_effects_all_the_time()
    {
        int runs = Number("STALE_RUNS", 3, 1000), fanBars = Number("STALE_FAN_BARS", 96, 4096);
        int[] threads = Threads();
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(FanSong(threads.Max(), fanBars));
        BuildReport report = await rig.Engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = ["n0"] });
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["n0"] = PulseSegmentPlannerTests.NotesOf(rig, report, "n0") };
        Say($"FAN processors {Environment.ProcessorCount} chains of {Deep} volumes, {fanBars} bars per thread, runs {runs}");
        _ = Fan(doc, notes, fanBars, threads[0], Way.Plain);   // the first run compiles: not counted
        foreach (int count in threads)
        {
            for (int run = 1; run <= runs; run++)
            {
                foreach (Way way in Ways(run))
                {
                    Say($"FAN threads {count} run {run} {way} {Fan(doc, notes, fanBars, count, way)}");
                }
            }
        }
    }

    private static string Fan(AmpleDocument doc, Dictionary<string, byte[]> notes, int fanBars, int threads, Way way)
    {
        int bar = BuildEngine.Clock(doc).SamplesPerBar;
        Planner planner = new(EngineRig.Spec, doc, notes, fanBars, warm: 0);
        _ = planner.Range("s0", 0, fanBars * (long)bar);   // the shared instrument is played before the clock starts
        FanOut fan = new(planner, threads, fanBars, bar);
        using Timed? timed = way == Way.Plain ? null : new(fan, way == Way.Timer);   // let go of after the jobs and the scheduler, whose threads write in it
        SegmentStore store = new(1L << 26, bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        using SegmentJobs jobs = new(scheduler, store, timed ?? (ISegmentPlanner)fan, (b, a, z) => $"{b}|{a}|{z}");
        SegmentInput input = new(store, (a, z) => $"fan|{a}|{z}", bar, windowBars: 1);
        input.Seek(0);
        Cost cost = new();
        SegmentTicket ticket = jobs.Ensure("fan", input, ["fan"], SegmentClass.Interactive, 0) ?? jobs.Ensure("fan", Missing(input), ["fan"], SegmentClass.Interactive, 0)!;
        Assert.True(ticket.Wait(Longest + TimeSpan.FromMinutes(1)), "the job did not end");
        cost.Stop();
        Assert.True(ticket.End == SegmentJobEnd.Done, ticket.End + ": " + ticket.Error);
        Assert.True(fan.FloatSegments > 0, "no float segment was made: the effects did not run as floats");
        return cost.Line(timed);   // the threads of the fan-out have ended
    }

    // the input reports what it misses once it was fed
    private static SegmentInput Missing(SegmentInput input)
    {
        _ = input.Feed();
        return input;
    }

    // what a measured stretch cost the process
    private sealed class Cost
    {
        private readonly Process self = Process.GetCurrentProcess();
        private readonly TimeSpan user, sys;
        private readonly long contentions;
        private readonly Stopwatch wall;
        private string whole = string.Empty;
        private double seconds;

        public Cost()
        {
            GC.Collect();
            self.Refresh();
            (user, sys, contentions, wall) = (self.UserProcessorTime, self.PrivilegedProcessorTime, Monitor.LockContentionCount, Stopwatch.StartNew());
        }

        // the end of what is measured: closing the jobs is not part of it
        public void Stop()
        {
            seconds = wall.Elapsed.TotalSeconds;
            long contended = Monitor.LockContentionCount - contentions;
            self.Refresh();
            whole = string.Create(CultureInfo.InvariantCulture,
                $"wall {seconds:0.000} s, user {(self.UserProcessorTime - user).TotalSeconds:0.00} s, "
                + $"sys {(self.PrivilegedProcessorTime - sys).TotalSeconds:0.00} s, lock contentions {contended}");
            self.Dispose();
        }

        public string Line(Timed? timed)
        {
            if (timed is null) return whole;
            Seen[] seen = [.. timed.Counts.Values];
            long calls = seen.Sum(s => s.Calls);
            Assert.True(calls > 0, "the check was never asked");
            static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
            double inCheck = Ms(seen.Sum(s => s.Ticks)), slow = Ms(seen.Sum(s => s.SlowTicks));
            return whole + string.Create(CultureInfo.InvariantCulture,
                $", checks {calls} ({calls / seconds:0}/s) by {seen.Length} threads, in the check over all threads {inCheck:0.0} ms ({inCheck * 1e6 / calls:0} ns each), "
                + $"over 10 us {seen.Sum(s => s.Slow)} ({slow:0.0} ms), longest {Ms(seen.Max(s => s.Longest)):0.00} ms");
        }
    }

    private static string Song(int chains, int bars)
    {
        StringBuilder s = new("composition \"stale\" { ample 3  tempo 120  master-seed 11 }\n");
        string[] chords = ["Am F C G", "C G Am F", "F C G Am"];
        for (int c = 0; c < chains; c++)
        {
            s.Append(CultureInfo.InvariantCulture, $"midi-clip n{c} at 1 for {bars} {{\n  chords {chords[c % 3]}\n}}\n");
            s.Append(CultureInfo.InvariantCulture, $"bass s{c} at 1 for {bars} {{\n  from n{c}.notes -> notes\n}}\n");
            s.Append(CultureInfo.InvariantCulture, $"reverb r{c} {{\n  from s{c}.audio -> audio\n}}\n");
            s.Append(CultureInfo.InvariantCulture, $"chorus h{c} {{\n  from r{c}.audio -> audio\n}}\n");
            s.Append(CultureInfo.InvariantCulture, $"width w{c} {{\n  from h{c}.audio -> audio\n}}\n");
        }

        // buses of three chains and a mixer over them, as the large metrics workloads group theirs (the planner takes at most 16 inputs on a mixer)
        int buses = (chains + 2) / 3;
        for (int b = 0; b < buses; b++)
        {
            s.Append(CultureInfo.InvariantCulture, $"mixer b{b} {{\n");
            for (int i = 0; i < 3 && (3 * b) + i < chains; i++) s.Append(CultureInfo.InvariantCulture, $"  from w{(3 * b) + i}.audio -> audio{i + 1}\n");
            s.Append("}\n");
        }

        s.Append("mixer mix {\n");
        for (int b = 0; b < buses; b++) s.Append(CultureInfo.InvariantCulture, $"  from b{b}.audio -> audio{b + 1}\n");
        return s.Append("}\nmaster master {\n  from mix.audio -> audio\n}\n").ToString();
    }

    private void Say(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("STALE_OUT") is { Length: > 0 } path) File.AppendAllText(path, line + Environment.NewLine);
    }

    [StaleBenchFact]
    public async Task The_stale_check_of_many_threads_that_make_float_effect_segments()
    {
        int chains = Number("STALE_CHAINS", 24, 24), runs = Number("STALE_RUNS", 3, 1000), bars = Number("STALE_BARS", 8, 4096), songBars = bars + 8;
        int[] threads = Threads();
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(chains, songBars));
        string[] clips = [.. Enumerable.Range(0, chains).Select(c => "n" + c)];
        BuildReport report = await rig.Engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = clips });
        Dictionary<string, byte[]> notes = clips.ToDictionary(c => c, c => PulseSegmentPlannerTests.NotesOf(rig, report, c), StringComparer.Ordinal);
        Say($"STALE processors {Environment.ProcessorCount} chains {chains} bars {bars} runs {runs}");
        _ = Play(doc, notes, songBars, 2, threads[0], Way.Plain);   // the first run compiles: not counted
        foreach (int count in threads)
        {
            for (int run = 1; run <= runs; run++)
            {
                foreach (Way way in Ways(run))
                {
                    Say($"STALE threads {count} run {run} {way} {Play(doc, notes, songBars, bars, count, way)}");
                }
            }
        }
    }

    private static string Play(AmpleDocument doc, Dictionary<string, byte[]> notes, int songBars, int bars, int threads, Way way)
    {
        int bar = BuildEngine.Clock(doc).SamplesPerBar;
        SegmentStore store = new(2L << 30, bar, maxSegmentBars: 1);
        Planner planner = new(EngineRig.Spec, doc, notes, songBars, PulseSegmentPlannerTests.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger())
        {
            LearnStates = true,
            AheadThreads = threads,
        };
        using Timed? timed = way == Way.Plain ? null : new(planner, way == Way.Timer);
        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, timed ?? (ISegmentPlanner)planner, (b, a, z, obsolete) => planner.SegKey(b, a, z, timed is null ? obsolete : timed.Wrap(obsolete)));
        SegmentInput input = new(store, (a, z, obsolete) => jobs.KeyOf("master", a, z, obsolete), planner.Length("master"), floatSource: planner.FloatSourceOf("master"));
        long target = (long)bars * bar, played = 0;
        Cost cost = new();
        short[] left = new short[4410], right = new short[4410];
        bool heard = false;
        DateTime end = DateTime.UtcNow + Longest;
        using (jobs.Attach("master", input, ["master"], SegmentClass.Interactive, 0))
        {
            while (played < target)
            {
                int n = input.Pull(left, right);
                played += n;
                heard |= n > 0 && left.AsSpan(0, n).ContainsAnyExcept((short)0);
                Assert.Empty(jobs.Refused);
                Assert.True(DateTime.UtcNow < end, $"only {played} of {target} frames were made");
                if (n == 0) Thread.Sleep(1);   // test-pattern-ok: the benchmark plays as an audio thread does, nothing is asserted on the time
            }
        }

        cost.Stop();
        Assert.True(heard, "silence");
        jobs.Dispose();
        scheduler.Dispose();
        return cost.Line(timed);   // no thread asks any more: the counts are complete
    }
}
