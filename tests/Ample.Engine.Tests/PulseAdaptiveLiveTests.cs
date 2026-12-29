using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xunit.Abstractions;
using Corpus = Ample.Core.Tests.PulseParallelCorpus;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>How far approximate frames are from Build's: what Adaptive Live is measured by (RMS and peak of the difference, against the level of the sound itself).</summary>
internal sealed record AdaptiveError(long Frames, double DiffDb, double PeakDiff, double SignalDb, double SnrDb)
{
    /// <summary>The numbers of <paramref name="got"/> against <paramref name="want"/> over the frames <c>[a, a + got.Length)</c> (silence outside the take).</summary>
    public static AdaptiveError Of(short[][] got, short[][] want, long a, long from = 0, long to = -1)
    {
        long count = got[0].LongLength;
        long end = to < 0 ? count : to;
        double diff = 0, signal = 0, peak = 0;
        long n = 0;
        for (int c = 0; c < 2; c++)
        {
            for (long i = from; i < end; i++)
            {
                long at = a + i;
                double w = at >= 0 && at < want[c].Length ? want[c][at] : 0, g = got[c][i];
                diff += (g - w) * (g - w);
                signal += w * w;
                peak = Math.Max(peak, Math.Abs(g - w));
                n++;
            }
        }

        double Db(double power) => n == 0 || power <= 0 ? -200 : 10 * Math.Log10(power / n / (32768.0 * 32768.0));
        return new AdaptiveError(n / 2, Db(diff), peak, Db(signal), Db(signal) - Db(diff));
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"diff {DiffDb:0.0} dBFS, peak diff {PeakDiff:0}, signal {SignalDb:0.0} dBFS, SNR {SnrDb:0.0} dB over {Frames} frames");
}

/// <summary>
/// Adaptive Live (plan/pulse/segments-on-demand.md 8 and 9.6): an opt-in approximate seek. What it must keep: the exact path is the same with and without it; approximate frames never
/// reach the exact store, the ledger or the planner's statistics; the pre-roll is deterministic and a pre-roll that reaches the block's start is Build's bytes; an approximate seek gives
/// audio while the exact key is not ready, and the exact segments take over at a segment boundary and are Build's bytes from there.
/// </summary>
public sealed class PulseAdaptiveLiveTests(ITestOutputHelper output)
{
    private const int Bars = 16;

    // two chains under a mixer: a synth, a low pass and a delay; a synth, a phaser and a reverb (long tails); a limiter on the master
    private static readonly CorpusCase Song = new(
        "adaptive",
        "Adaptive Live: stateful chains under a mixer",
        P.Header() + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G Am F C G Am F C G\n}}\n"
        + $"synth sa at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "filter fa {\n  type lowpass\n  cutoff 900 Hz\n  from sa.audio -> audio\n}\n"
        + "delay da {\n  time 250 ms\n  feedback 35 %\n  from fa.audio -> audio\n}\n"
        + $"synth sb at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "phaser pb {\n  from sb.audio -> audio\n}\n"
        + "reverb rb {\n  from pb.audio -> audio\n}\n"
        + "mixer mix {\n  gains -3 -6\n  pan l r\n  from da.audio -> audio1\n  from rb.audio -> audio2\n}\n"
        + "master master {\n  limiter -3 dB\n  from mix.audio -> audio\n}\n",
        Bars,
        [new CorpusRequest("master", 0), new CorpusRequest("da", 0), new CorpusRequest("rb", 0), new CorpusRequest("fa", 0)]);

    private static Planner Fresh(Corpus.Built built, SegmentStore? store, StateLedger? ledger) =>
        new(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger)
        {
            ProjectRoot = built.ProjectRoot,
            Controls = built.Controls.Count > 0 ? built.Controls : null,
        };

    // everything the exact side holds or counts: a text, so two of them compare
    private static string Exact(Planner planner, SegmentStore store, StateLedger ledger) =>
        string.Join('|', store.Stats().ToString(), ledger.Transitions.Count, ledger.Advanced, ledger.Reused, ledger.HeldStates, planner.Computed.Values.Sum(),
            planner.Approximate, planner.EffectsApproximate, planner.InstrumentFrames, planner.EffectFrames, planner.Restored, planner.EffectsRestored, planner.ConvolutionWarmups);

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_approximate_range_never_reaches_the_exact_store_the_ledger_or_the_statistics()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        StateLedger ledger = new();
        Planner planner = Fresh(built, store, ledger);
        Assert.Equal(0, P.Differ(planner.Range("master", 2L * P.Bar, 3L * P.Bar), built.Wanted["master"], 2L * P.Bar, 3L * P.Bar));   // the exact side holds something
        string before = Exact(planner, store, ledger);
        Assert.True(store.Stats().Segments > 0);

        ApproximateResult made = planner.ApproxRange("master", 9L * P.Bar, 10L * P.Bar, 2, 2, null, CancellationToken.None);
        Assert.False(ApproximateResult.Exact);
        Assert.True(made.RenderedFrames > 0);
        Assert.True(made.ApproximateStarts > 0);
        Assert.NotEqual(0, P.Differ(made.Frames, built.Wanted["master"], 9L * P.Bar, 10L * P.Bar));   // approximate: it differs from Build's take
        Assert.Equal(before, Exact(planner, store, ledger));

        // and the exact side is still Build's bytes from a state the approximate run could have changed
        Assert.Equal(0, P.Differ(planner.Range("master", 9L * P.Bar, 10L * P.Bar), built.Wanted["master"], 9L * P.Bar, 10L * P.Bar));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_preroll_is_deterministic_for_a_given_N_whatever_the_parallelism()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        long a = 9L * P.Bar, b = 10L * P.Bar;
        foreach (int bars in new[] { 1, 2, 4 })
        {
            short[][]? reference = null;
            foreach (int parallelism in new[] { 1, 2, 4, 1 })
            {
                ApproximateResult made = Fresh(built, null, new StateLedger()).ApproxRange("master", a, b, bars, parallelism, null, CancellationToken.None);
                reference ??= made.Frames;
                Assert.True(reference[0].SequenceEqual(made.Frames[0]) && reference[1].SequenceEqual(made.Frames[1]), $"N={bars}, parallelism {parallelism}");
                Assert.Equal(a - ((long)bars * P.Bar), made.StartFrame);
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_preroll_that_reaches_the_start_of_the_blocks_is_Builds_take_and_a_shorter_one_is_not()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        short[][] want = built.Wanted["master"];
        Planner planner = Fresh(built, null, new StateLedger());
        Assert.Equal(0, P.Differ(planner.ApproxRange("master", 0, P.Bar, 2, 1, null, CancellationToken.None).Frames, want, 0, P.Bar));   // clamped at 0: Build's own start
        long a = 9L * P.Bar, b = 10L * P.Bar;
        ApproximateResult full = planner.ApproxRange("master", a, b, 9, 2, null, CancellationToken.None);
        Assert.Equal(0, full.StartFrame);
        Assert.Equal(0, P.Differ(full.Frames, want, a, b));   // every state starts where Build's does: the same bytes
        StringBuilder table = new();
        AdaptiveError? last = null;
        foreach (int bars in new[] { 0, 1, 2, 4, 8 })
        {
            AdaptiveError e = AdaptiveError.Of(planner.ApproxRange("master", a, b, bars, 2, null, CancellationToken.None).Frames, want, a);
            table.Append(string.Create(CultureInfo.InvariantCulture, $"N={bars}: {e}\n"));
            if (bars == 1) Assert.True(e.DiffDb > -200, "a one-bar pre-roll of reverbs and delays is not Build's take");
            if (bars == 8) last = e;
        }

        output.WriteLine(table.ToString());
        Assert.True(last is { SnrDb: > 20 }, "eight bars of pre-roll must be close: " + last);
    }

    [Fact]
    public async Task An_instrument_that_can_skip_rebuilds_its_voices_at_their_age_so_a_preroll_does_not_cut_a_note()
    {
        // a piano and a bass: their hits start at their own sample, so a seek into a held note has the note, whatever the pre-roll
        string song = P.Header() + $"midi-clip c at 1 for {Bars} {{\n  chords Am\n}}\n" + $"bass g at 1 for {Bars} {{\n  from c.notes -> notes\n}}\n"
            + "master master {\n  from g.audio -> audio\n}\n";
        CorpusCase held = new("held", "a held note", song, Bars, [new CorpusRequest("master", 0), new CorpusRequest("g", 0)]);
        using Corpus.Built built = await Corpus.Built.CreateAsync(held);
        Planner planner = Fresh(built, null, new StateLedger());
        long a = 9L * P.Bar + 12345, b = 10L * P.Bar;
        Assert.Equal(0, P.Differ(planner.ApproxRange("g", a, b, 1, 1, null, CancellationToken.None).Frames, built.Wanted["g"], a, b));
        Assert.Equal(0, P.Differ(planner.ApproxRange("master", a, b, 1, 1, null, CancellationToken.None).Frames, built.Wanted["master"], a, b));
    }

    // ---- the input: marks, counts and the hand-over at a segment boundary (a small bar of 100 frames) ----

    private const long SmallBar = 100;
    private const short Approx = 4000;

    private static short Value(long frame, int channel) => unchecked((short)((frame * 31) + (channel * 7) + 5));

    private static string Key(long start, long end) => $"seg|{start}|{end}";

    private static void PublishExact(SegmentStore store, long a, long b)
    {
        foreach (SegmentRange seg in store.Cover(a, b))
        {
            short[][] part = [new short[seg.End - seg.Start], new short[seg.End - seg.Start]];
            for (long f = seg.Start; f < seg.End; f++)
            {
                part[0][f - seg.Start] = Value(f, 0);
                part[1][f - seg.Start] = Value(f, 1);
            }

            Assert.True(store.Publish(Key(seg.Start, seg.End), seg.Start, seg.End, part, seg.Length));
        }
    }

    private static short[][] Flat(long frames, short value) => [Enumerable.Repeat(value, (int)frames).ToArray(), Enumerable.Repeat(value, (int)frames).ToArray()];

    [Fact]
    public void Approximate_frames_are_marked_and_counted_and_the_exact_segments_take_over_at_a_segment_boundary()
    {
        SegmentStore store = new(1 << 24, SmallBar, maxSegmentBars: 1);
        PublishExact(store, 3 * SmallBar, 8 * SmallBar);
        SegmentInput input = new(store, Key, 8 * SmallBar, windowBars: 2, priming: SegmentPriming.Off);   // the start rule is SegmentPrimingTests'
        List<long> handed = [];
        input.HandedOver += handed.Add;
        input.Seek(150);
        int epoch = input.SeekGeneration;
        Assert.Equal(SegmentFeed.Missing, input.Feed());   // bars 1 and 2 are not held
        Assert.True(input.TryCursor(epoch, out long next, out long buffered));
        Assert.Equal((150, 0), (next, buffered));
        Assert.Equal(ApproximatePut.Gap, input.PutApproximate(epoch, 160, Flat(40, Approx)));   // a gap is never made up
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(epoch, 150, Flat(100, Approx), Flat(50, Approx)));   // [150, 250) and a held tail [250, 300)
        Assert.Equal(ApproximatePut.Covered, input.PutApproximate(epoch, 150, Flat(50, Approx)));
        Assert.Equal(250, input.TryCursor(epoch, out long afterwards, out _) ? afterwards : -1);
        Assert.Equal(100, input.ApproximateWritten);
        short[] l = new short[100], r = new short[100];
        Assert.Equal(100, input.Pull(l, r));
        Assert.All(l, v => Assert.Equal(Approx, v));
        Assert.Equal(100, input.ApproximatePlayed);

        // the exact segments of bar 4 on: the segment of the tail is not asked for, the tail goes in as it is, and the exact frames start at its end (a segment boundary)
        Assert.Equal(SegmentFeed.Filled, input.Feed());
        Assert.Equal([300L], handed);
        Assert.Equal(1, input.HandOvers);
        short[] l2 = new short[150], r2 = new short[150];
        Assert.Equal(150, input.Pull(l2, r2));   // [250, 400): the tail, then bar 4
        Assert.All(l2[..50], v => Assert.Equal(Approx, v));
        for (int i = 50; i < 150; i++) Assert.Equal(Value(250 + i, 0), l2[i]);
        Assert.Equal(150, input.ApproximatePlayed);   // the exact frames are not counted as approximate
        Assert.Equal(150, input.ApproximateWritten);
    }

    [Fact]
    public void A_seek_makes_approximate_frames_of_the_old_place_unreadable_and_a_stale_put_is_refused()
    {
        SegmentStore store = new(1 << 24, SmallBar, maxSegmentBars: 1);
        SegmentInput input = new(store, Key, 8 * SmallBar, windowBars: 2);
        input.Seek(100);
        int old = input.SeekGeneration;
        Assert.True(input.TryCursor(old, out _, out _));
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(old, 100, Flat(100, Approx)));
        input.Seek(500);
        Assert.Equal(0, input.Pull(new short[50], new short[50]));
        Assert.Equal(ApproximatePut.Stale, input.PutApproximate(old, 200, Flat(100, Approx)));
        Assert.False(input.TryCursor(old, out _, out _));
        Assert.True(input.TryCursor(input.SeekGeneration, out long next, out _));
        Assert.Equal(500, next);
    }

    [Fact]
    public void Exact_mode_makes_no_approximate_frames_and_no_adaptive_thread()
    {
        SegmentStore store = new(1 << 24, SmallBar, maxSegmentBars: 1);
        PublishExact(store, 0, 8 * SmallBar);
        SegmentInput input = new(store, Key, 8 * SmallBar, windowBars: 2);
        input.Seek(0);
        short[] l = new short[800], r = new short[800];
        int got = 0;
        for (int round = 0; round < 100 && got < 800; round++)
        {
            input.Feed();
            got += input.Pull(l.AsSpan(got, Math.Min(50, 800 - got)), r.AsSpan(got, Math.Min(50, 800 - got)));
        }

        Assert.Equal(800, got);
        Assert.Equal((0, 0, 0), (input.ApproximateWritten, input.ApproximatePlayed, input.HandOvers));
        for (int i = 0; i < 800; i++) Assert.Equal(Value(i, 0), l[i]);
    }

    // ---- a seek through the jobs: audio while the exact key is not ready, then the exact segments take over ----

    private sealed class Rig : IDisposable
    {
        private readonly SegmentScheduler scheduler = new(2);
        private readonly IDisposable attachment;
        private readonly ManualResetEventSlim gate;   // released on dispose, so a failed assertion cannot leave the stand-in key pass waiting

        public Rig(Corpus.Built built, AdaptiveLiveOptions? options, ManualResetEventSlim gate)
        {
            this.gate = gate;
            Store = new SegmentStore(1L << 30, P.Bar, maxSegmentBars: 1);
            Ledger = new StateLedger();
            Planner = Fresh(built, Store, Ledger);
            Jobs = new SegmentJobs(scheduler, Store, Planner, (b, f, t, o) => Planner.SegKey(b, f, t, o), workers: 1);
            Jobs.AdaptiveLog = Log.Enqueue;
            Jobs.AdaptiveLive = options;
            Input = new SegmentInput(
                Store,
                (from, to, obsolete) =>
                {
                    while (!gate.Wait(5))
                    {
                        if (obsolete()) throw new OperationCanceledException();   // the stand-in for a cold key pass that has not finished
                    }

                    return Jobs.KeyOf("master", from, to, obsolete);
                },
                Planner.Length("master"),
                windowBars: 4);
            attachment = Jobs.Attach("master", Input, ["master"], SegmentClass.Interactive, 0);
        }

        public SegmentStore Store { get; }

        public StateLedger Ledger { get; }

        public Planner Planner { get; }

        public SegmentJobs Jobs { get; }

        public SegmentInput Input { get; }

        public System.Collections.Concurrent.ConcurrentQueue<string> Log { get; } = new();

        public void Dispose()
        {
            gate.Set();
            attachment.Dispose();
            Jobs.Dispose();
            scheduler.Dispose();
        }
    }

    // a far seek while the exact key is stuck, then the exact side comes; what the log says once the played unit was compared with the exact sound
    private async Task<(Rig Rig, string[] Log)> PlayedAndChecked(Corpus.Built built, int preRollBars, ManualResetEventSlim gate)
    {
        Rig rig = new(built, new AdaptiveLiveOptions { PreRollBars = preRollBars, Grace = TimeSpan.Zero, UnitBars = 1, Parallelism = 2, LeadBars = 2, CrossfadeFrames = 0 }, gate);
        long length = built.Wanted["master"][0].Length, target = (9L * P.Bar) + 4321;
        rig.Input.Seek(target);
        (short[][] _, bool[] have) = Listen(rig.Input, target, length, TimeSpan.FromSeconds(60), () => rig.Input.ApproximatePlayed > P.Bar / 2);
        gate.Set();
        Listen(rig.Input, target + have.Count(h => h), length, TimeSpan.FromSeconds(90), () => rig.Jobs.Checked > 0);
        foreach (string line in rig.Log) output.WriteLine(line);
        await Task.CompletedTask;
        return (rig, [.. rig.Log]);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_quick_start_that_differs_is_said_in_the_log_with_the_blocks_where_the_difference_starts()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        using ManualResetEventSlim gate = new(false);
        (Rig rig, string[] log) = await PlayedAndChecked(built, 0, gate);
        using (rig)
        {
            Assert.Contains(log, x => x.StartsWith("Pulse: quick start at 0:", StringComparison.Ordinal) && x.Contains("(0 bars lead)", StringComparison.Ordinal));
            string said = Assert.Single(log, x => x.StartsWith("Pulse: this playback was an approximation.", StringComparison.Ordinal) && x.Contains("bars 10-10", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("The difference starts in: ", said, StringComparison.Ordinal);
            Assert.Contains(" blocks differ, most in: \"", said, StringComparison.Ordinal);
            Assert.Contains(log, x => x.StartsWith("PULSE-QUICK-DIFF cause block=", StringComparison.Ordinal));
            Assert.True(rig.Jobs.CheckedDifferent > 0);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_quick_start_that_reaches_the_start_of_the_song_is_checked_and_said_to_equal_Build()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        using ManualResetEventSlim gate = new(false);
        (Rig rig, string[] log) = await PlayedAndChecked(built, Bars, gate);
        using (rig)
        {
            Assert.Contains(log, x => x.StartsWith("Pulse: checked, equal to Build", StringComparison.Ordinal));
            Assert.Equal(0, rig.Jobs.CheckedDifferent);
        }
    }

    [Fact]
    public void The_fade_between_two_units_leaves_equal_samples_as_they_are()
    {
        short[] same = [.. Enumerable.Range(0, 2048).Select(i => (short)(20000 * Math.Sin(i * 0.05)))];
        short[][] tail = [[.. same], [.. same]], next = [[.. same], [.. same]];
        SegmentJobs.Blend(tail, next);
        Assert.Equal(same, next[0]);
        Assert.Equal(same, next[1]);
    }

    // whether the exact segment where the approximate frames end (the next segment boundary: the last unit ends on one) is in the store
    private static bool ExactAfterApproximate(Rig rig, long length)
    {
        long at = (rig.Input.Written + P.Bar - 1) / P.Bar * P.Bar;
        if (at >= length) return true;
        long end = Math.Min(length, at + P.Bar);
        return rig.Store.Missing(rig.Jobs.KeyOf("master", at, end), at, end).Count == 0;
    }

    // pulls 512 frames every 11.6 ms and keeps what came, by take frame; false frames are those that were not there. While hold says so, nothing is pulled
    // (playing stands still: the ring stays full) and the clock of the pulls waits too
    private static (short[][] Got, bool[] Have) Listen(SegmentInput input, long target, long length, TimeSpan duration, Func<bool>? until = null, Func<bool>? hold = null)
    {
        short[][] got = [new short[length], new short[length]];
        bool[] have = new bool[length];
        short[] l = new short[512], r = new short[512];
        long delivered = 0;
        Stopwatch watch = Stopwatch.StartNew();
        long held = 0;
        for (long k = 0; watch.Elapsed < duration && (until is null || !until()); k++)
        {
            long before = watch.ElapsedTicks;
            while (hold is not null && hold() && watch.Elapsed < duration) Thread.Sleep(10);
            held += watch.ElapsedTicks - before;
            int n = input.Pull(l, r);
            for (int i = 0; i < n && target + delivered + i < length; i++)
            {
                got[0][target + delivered + i] = l[i];
                got[1][target + delivered + i] = r[i];
                have[target + delivered + i] = true;
            }

            delivered += n;
            long due = held + (k * 512 * Stopwatch.Frequency / P.Rate);
            while (watch.ElapsedTicks < due) Thread.Sleep(1);
        }

        return (got, have);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_far_seek_gives_audio_before_the_exact_key_is_ready_and_the_exact_segments_take_over_exactly()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        short[][] want = built.Wanted["master"];
        using ManualResetEventSlim gate = new(false);
        using Rig rig = new(built, new AdaptiveLiveOptions { PreRollBars = 2, Grace = TimeSpan.Zero, UnitBars = 2, Parallelism = 2, LeadBars = 2 }, gate);
        long target = (5L * P.Bar) + 4321;   // the ring holds 8 bars: a seek at bar 9 of 16 lets the approximate frames reach the end of the take, and nothing is left for the exact segments to take over
        long handed = -1;
        rig.Input.HandedOver += f => Interlocked.Exchange(ref handed, f);
        rig.Input.Seek(target);
        Stopwatch watch = Stopwatch.StartNew();

        // the exact key is stuck: the first audio comes from the approximate path
        (short[][] got, bool[] have) = Listen(rig.Input, target, want[0].Length, TimeSpan.FromSeconds(60), () => rig.Input.ApproximatePlayed > 2 * P.Bar);
        output.WriteLine($"first {rig.Input.ApproximatePlayed} approximate frames after {watch.Elapsed.TotalSeconds:0.0} s; {string.Join(" / ", rig.Log)}");
        Assert.True(rig.Input.ApproximatePlayed > 2 * P.Bar, "no approximate audio while the exact key was stuck");
        Assert.Equal(0, rig.Input.HandOvers);
        int played = have.Count(h => h);
        AdaptiveError heard = AdaptiveError.Of([got[0].AsSpan((int)target, played).ToArray(), got[1].AsSpan((int)target, played).ToArray()], want, target);
        output.WriteLine("approximate part against Build: " + heard);
        Assert.True(heard.SnrDb > 0, "the approximate sound is not the song: " + heard);

        // the exact side comes: the segments are made, the approximate worker stops, and the frames after the hand-over are Build's bytes
        // The exact side needs a key pass from bar 1 first (about 10 s here, more on a busy machine), and playing goes on at real time: on a slow run the
        // approximate frames reached the end of the take before an exact segment was ready, and nothing was left to take over. So playing stands still
        // until the exact segment after the approximate frames is held: the hand-over is tested, not the speed of the machine.
        gate.Set();
        (short[][] more, bool[] haveMore) = Listen(
            rig.Input,
            target + played,
            want[0].Length,
            TimeSpan.FromSeconds(180),
            () => Volatile.Read(ref handed) >= 0 && rig.Input.Position > handed + P.Bar,
            () => Volatile.Read(ref handed) < 0 && !ExactAfterApproximate(rig, want[0].Length));
        output.WriteLine($"hand-over at frame {handed} ({(handed - target) / (double)P.Bar:0.00} bars after the seek); {string.Join(" / ", rig.Log.TakeLast(4))}");
        Assert.True(handed >= 0, "the exact segments never took over");
        Assert.Equal(0, handed % P.Bar);   // a segment boundary
        foreach (string line in rig.Log.Where(x => x.StartsWith("adaptive: master [", StringComparison.Ordinal)))
        {
            // "adaptive: master [from, end) Taken ..."; a unit ends on a segment boundary, so the exact segments take over at one
            long unitEnd = long.Parse(line[(line.IndexOf(", ", StringComparison.Ordinal) + 2)..line.IndexOf(')', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(unitEnd % P.Bar == 0 || unitEnd == want[0].Length, "an approximate unit ends inside a segment: " + line);
        }

        Assert.Equal(1, rig.Input.HandOvers);
        long wrong = 0, checkedFrames = 0;
        for (long f = handed; f < want[0].Length; f++)
        {
            if (!haveMore[f]) continue;
            checkedFrames++;
            if (more[0][f] != want[0][f] || more[1][f] != want[1][f]) wrong++;
        }

        Assert.True(checkedFrames > P.Bar, "too few exact frames were heard after the hand-over: " + checkedFrames);
        Assert.Equal(0, wrong);
        AdaptiveStats stats = rig.Jobs.AdaptiveCounters;
        output.WriteLine($"units {stats.Units}, frames computed {stats.FramesComputed}, hand-overs {stats.HandOvers}, approximate played {rig.Input.ApproximatePlayed}");
        Assert.True(stats.Units > 0);
    }

    // the first approximate audio of a far seek through the jobs, with the exact key stuck: its SNR against Build's take
    private static async Task<double> FirstAudioSnr(Corpus.Built built, int preRollBars)
    {
        short[][] want = built.Wanted["master"];
        using ManualResetEventSlim gate = new(false);
        using Rig rig = new(built, new AdaptiveLiveOptions { PreRollBars = preRollBars, Grace = TimeSpan.Zero, UnitBars = 2, Parallelism = 2, LeadBars = 2, CrossfadeFrames = 0 }, gate);
        long target = (9L * P.Bar) + 4321;
        rig.Input.Seek(target);
        (short[][] got, bool[] have) = Listen(rig.Input, target, want[0].Length, TimeSpan.FromSeconds(60), () => rig.Input.ApproximatePlayed > P.Bar);
        int played = have.Count(h => h);
        Assert.True(played > P.Bar / 2, "no approximate audio");
        foreach (string line in rig.Log.Where(x => x.StartsWith("adaptive: master [", StringComparison.Ordinal)))
        {
            // without a crossfade nothing is held back: a unit ends where the exact segment ends, so the hand-over is at a segment boundary
            long unitEnd = long.Parse(line[(line.IndexOf(", ", StringComparison.Ordinal) + 2)..line.IndexOf(')', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(unitEnd % P.Bar == 0 || unitEnd == want[0].Length, "an approximate unit ends inside a segment: " + line);
        }

        await Task.CompletedTask;
        return AdaptiveError.Of([got[0].AsSpan((int)target, played).ToArray(), got[1].AsSpan((int)target, played).ToArray()], want, target).SnrDb;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_jobs_pre_roll_is_the_option_a_longer_one_gives_a_better_first_audio()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        double none = await FirstAudioSnr(built, 0);
        double two = await FirstAudioSnr(built, 2);
        output.WriteLine($"first audio SNR: pre-roll 0 {none:0.0} dB, pre-roll 2 {two:0.0} dB");
        Assert.True(two > none + 3, $"a pre-roll of 2 bars is not better than none: {two:0.0} against {none:0.0} dB");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Without_Adaptive_Live_a_seek_delivers_Builds_bytes_and_makes_nothing_approximate()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        short[][] want = built.Wanted["master"];
        using ManualResetEventSlim gate = new(true);   // the exact key is not stuck
        using Rig rig = new(built, null, gate);
        long target = 3L * P.Bar;
        rig.Input.Seek(target);
        (short[][] got, bool[] have) = Listen(rig.Input, target, want[0].Length, TimeSpan.FromSeconds(60), () => rig.Input.Position > target + (2 * P.Bar));
        long heard = have.Count(h => h);
        Assert.True(heard > P.Bar, "too little exact audio: " + heard);
        for (long f = target; f < target + heard; f++)
        {
            Assert.True(got[0][f] == want[0][f] && got[1][f] == want[1][f], "frame " + f + " is not Build's");
        }

        Assert.Equal((0, 0, 0, 0), (rig.Input.ApproximateWritten, rig.Input.ApproximatePlayed, rig.Input.HandOvers, rig.Jobs.AdaptiveCounters.Units));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Without_Adaptive_Live_a_stuck_key_is_silence_and_nothing_approximate_is_made()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        using ManualResetEventSlim gate = new(false);
        using Rig rig = new(built, null, gate);
        rig.Input.Seek(9L * P.Bar);
        (_, bool[] have) = Listen(rig.Input, 9L * P.Bar, built.Wanted["master"][0].Length, TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(true, have);
        Assert.Equal((0, 0, 0, 0), (rig.Input.ApproximateWritten, rig.Jobs.AdaptiveCounters.Units, rig.Jobs.AdaptiveCounters.FramesComputed, rig.Input.HandOvers));
        Assert.Null(rig.Jobs.AdaptiveLive);
        gate.Set();   // the stand-in key pass ends, so disposing the rig does not wait for it for ever
    }

    // ---- when the first approximate frames are heard (the start rule of SegmentInput with Adaptive Live) ----

    private sealed record StartTimes(double FirstFramesInRing, double FirstAudio, double PrimedRate, long Held);

    // seeks and polls every 2 ms: when the first approximate frames are in the ring, and when Pull gives the first frame (seconds from the seek)
    private static StartTimes FirstSound(Rig rig, long target, TimeSpan limit)
    {
        short[] l = new short[512], r = new short[512];
        double inRing = -1, heard = -1;
        rig.Input.Seek(target);
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.Elapsed < limit && heard < 0)
        {
            if (inRing < 0 && rig.Input.ApproximateWritten > 0) inRing = watch.Elapsed.TotalSeconds;
            if (rig.Input.Pull(l, r) > 0) heard = watch.Elapsed.TotalSeconds;
            if (inRing < 0 && rig.Input.ApproximateWritten > 0) inRing = watch.Elapsed.TotalSeconds;
            Thread.Sleep(2);
        }

        return new StartTimes(inRing, heard, rig.Input.PrimedRate, rig.Input.HeldFrames);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task In_quick_mode_a_seek_is_heard_soon_after_its_first_frames_and_not_after_the_wait_cap()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        using ManualResetEventSlim gate = new(false);
        AdaptiveLiveOptions quick = new() { PreRollBars = 2, StayApproximate = true, Check = false, FirstUnitBars = 1, Grace = TimeSpan.Zero };
        using Rig rig = new(built, quick, gate);
        StartTimes t = FirstSound(rig, (9L * P.Bar) + 4321, TimeSpan.FromSeconds(20));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"quick: first frames in the ring {t.FirstFramesInRing:0.000} s, first audio {t.FirstAudio:0.000} s, rate {t.PrimedRate:0} frames/s, held {t.Held}"));
        Assert.True(t.FirstFramesInRing >= 0, "no approximate frames were made");
        Assert.True(t.FirstAudio >= 0, "nothing was heard in 20 s");
        Assert.True(t.FirstAudio < SegmentPriming.Default.MaxWaitSeconds / 2, $"the first audio waited for the cap: {t.FirstAudio:0.000} s");
        Assert.Equal(0, rig.Input.HandOvers);   // quick: nothing exact takes over
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L << 27)]
    public async Task In_quick_mode_a_jump_back_plays_the_frames_of_before_and_makes_none_of_them_again(long kept)
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        using ManualResetEventSlim gate = new(false);
        AdaptiveLiveOptions quick = new() { PreRollBars = 1, StayApproximate = true, Check = false, FirstUnitBars = 1, Grace = TimeSpan.Zero, KeepPlayedBytes = kept };
        using Rig rig = new(built, quick, gate);
        long place = (5L * P.Bar) + 4321;
        short[][] Bar(long at)
        {
            rig.Input.Seek(at);
            short[][] got = [new short[P.Bar], new short[P.Bar]];
            for (int have = 0, n; have < P.Bar; have += n)
            {
                n = 0;
                Assert.True(SpinWait.SpinUntil(() => (n = rig.Input.Pull(got[0].AsSpan(have), got[1].AsSpan(have))) > 0, TimeSpan.FromSeconds(60)), $"no sound after {have} frames");
            }

            return got;
        }

        short[][] first = Bar(place);
        Bar(P.Bar);
        while (rig.Log.TryDequeue(out _))
        {
        }

        short[][] again = Bar(place);
        // the line of a unit is said after its frames are given: they can be heard before it is there
        string? unit = null;
        Assert.True(SpinWait.SpinUntil(
            () => (unit = rig.Log.FirstOrDefault(x => x.StartsWith($"adaptive: master [{place}, ", StringComparison.Ordinal))) is not null, TimeSpan.FromSeconds(60)), "no unit was told");
        output.WriteLine(unit);
        Assert.Equal(kept > 0, unit!.Contains(" 0 frames computed, 0 block ranges", StringComparison.Ordinal));
        for (int c = 0; c < 2; c++) Assert.Equal(first[c], again[c]);
        Assert.Contains(first[0], v => Math.Abs((int)v) > 500);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Adaptive_Live_is_heard_without_a_measuring_wait_when_its_first_unit_is_made_faster_than_real_time()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Song);
        using ManualResetEventSlim gate = new(false);   // the exact key is stuck: only the approximate frames can start the place
        AdaptiveLiveOptions live = new() { PreRollBars = 2, FirstUnitBars = 1, Grace = TimeSpan.Zero, Check = false };
        using Rig rig = new(built, live, gate);
        StartTimes t = FirstSound(rig, (9L * P.Bar) + 4321, TimeSpan.FromSeconds(20));
        double after = t.FirstAudio - t.FirstFramesInRing;
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"adaptive: first frames in the ring {t.FirstFramesInRing:0.000} s, first audio {t.FirstAudio:0.000} s ({after:0.000} s later), rate {t.PrimedRate:0} frames/s"));
        Assert.True(t.FirstFramesInRing >= 0 && t.FirstAudio >= 0, "nothing was heard");

        // a first unit made at more than real time times the margin needs no lead: the start comes with its frames, not 0.5 s (the measuring time) later
        double fast = SegmentPriming.Default.SampleRate * SegmentPriming.Default.Margin;
        Assert.True(t.PrimedRate >= fast, string.Create(CultureInfo.InvariantCulture, $"the start was not decided on the unit's rate ({t.PrimedRate:0} frames/s)"));
        Assert.True(after < SegmentPriming.Default.MinMeasureSeconds / 2, $"the start waited {after:0.000} s after the first frames");
    }
}
