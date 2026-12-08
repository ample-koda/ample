using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

internal enum VocoderMutation
{
    None,

    /// <summary>The global sum is added up per segment (a subtotal per segment, then added), not sample by sample as Build does.</summary>
    SumInSegmentOrder,

    /// <summary>The pre-scale segments are stored as floats, not doubles.</summary>
    FloatStorage,

    /// <summary>The scale is multiplied into the mix first (y * (scale * mix)), not y * scale * mix as Build writes it.</summary>
    ScaleBeforeMix,

    /// <summary>After an edit the held pre-scale segments are kept (only a missing one is made), so the tail of the song keeps its old sound.</summary>
    KeepSegmentsAfterEdit,

    /// <summary>After an edit the sum is not replayed over the new segments: the scale of the held total is used.</summary>
    SkipSumReplay,
}

/// <summary>How the global sum is found again after an edit: from the running sums stored at every bar line, or by adding up the held segments from the first bar.</summary>
internal enum VocoderSums
{
    /// <summary>The running sums are stored at every bar line (4 doubles a bar); the replay starts at the first changed bar.</summary>
    Stored,

    /// <summary>No sums are stored; the held segments before the first changed bar are added up again (cheap multiplications, no filtering).</summary>
    Replayed,
}

/// <summary>
/// The pre-scale sound of vocoders (D-V1, option A) that outlives one planner: per block name the state at every bar line and the pre-scale segments,
/// each with the key of everything that fed it up to there (a hash chain over the settings, the carrier and the voice).
/// </summary>
internal sealed class VocoderCache
{
    internal sealed record Boundary(string Key, double[] State, double[] EnergyOut, double[] EnergyCarrier);

    internal sealed record Segment(string Key, double[][] Y);

    internal sealed class Track
    {
        /// <summary>Gets the lock of this block's track; guards: both lists (a preparation grows and fills them, a reader takes the segments it needs); one planner prepares a block
        /// at a time (<c>PlannerShared.VocoderRuns</c>), this is for two planners (an edit) or readers at the same moment.</summary>
        public object Gate { get; } = new();

        public List<Boundary?> Boundaries { get; } = [];

        public List<Segment?> Segments { get; } = [];
    }

    public System.Collections.Concurrent.ConcurrentDictionary<string, Track> ByBlock { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the last total of each block (only the SkipSumReplay mutation reads it).</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, (double[] Out, double[] Carrier)> Totals { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the bytes of the held pre-scale segments (doubles: 8 bytes a sample).</summary>
    public long SegmentBytes => ByBlock.Values.Sum(t => { lock (t.Gate) return t.Segments.Sum(s => s is null ? 0L : s.Y.Sum(c => 8L * c.Length)); });

    /// <summary>Gets the bytes of the stored states and sums.</summary>
    public long BoundaryBytes => ByBlock.Values.Sum(t => { lock (t.Gate) return t.Boundaries.Sum(b => b is null ? 0L : 8L * (b.State.Length + b.EnergyOut.Length + b.EnergyCarrier.Length)); });

    public int SegmentCount => ByBlock.Values.Sum(t => { lock (t.Gate) return t.Segments.Count(s => s is not null); });
}

internal sealed partial class SegmentPlanner
{
    /// <summary>Gets the pre-scale segments and states kept between planners (an edit makes a new planner over the same cache); one per planner when not given.</summary>
    public VocoderCache VocoderStore { get; init; } = new();

    public VocoderSums SumMode { get; init; } = VocoderSums.Stored;

    public VocoderMutation Mutation { get; init; }

    /// <summary>Gets the frames the vocoder's bank filtered (per channel pair), the part of Frames that a held segment saves.</summary>
    public long VocoderFilteredFrames => shared.Stats.VocoderFilteredFrames;

    public TimeSpan VocoderFilterTime => shared.Stats.VocoderFilterTime;

    /// <summary>Gets the frames of held pre-scale segments that were added up again (no filtering).</summary>
    public long VocoderReplayedFrames => shared.Stats.VocoderReplayedFrames;

    public TimeSpan VocoderReplayTime => shared.Stats.VocoderReplayTime;

    /// <summary>Gets the pre-scale segments that were made in this planner, by bar index.</summary>
    public SafeList<int> VocoderSegmentsMade => shared.Stats.VocoderSegmentsMade;

    internal sealed record VocoderRun(short[][] Carrier, short[][] Voice, long Length, Vocoder.Settings Settings, double[] Scales, VocoderCache.Track Track);

    private static FromLine? ModulatorOf(BlockNode block) => block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "modulator");

    private string ModulatorIdentity(BlockNode block) =>
        (block.Type == "vocoder" && ModulatorOf(block) is { } from ? "\nmodulator=" + ChainIdentity(from.Block) : string.Empty) + ImpulseIdentity(block);

    private long VocoderLength(BlockNode block)
    {
        FromLine voice = ModulatorOf(block) ?? throw new NotSupportedException($"{block.Name}: a vocoder needs a modulator");
        return Math.Max(Length(Input(block).Block), Length(voice.Block));   // as Build: as long as the longer of the two
    }

    /// <summary>The scale of every channel of a vocoder block as the planner measured it (the same doubles as Build's).</summary>
    public double[] VocoderScales(string name) => Prepare(new PlanContext(), Block(name)).Scales;

    // one thread prepares a vocoder (its segments and boundaries are a serial chain: the sums are added up in order); the others wait for it and then find the run
    private VocoderRun Prepare(PlanContext ctx, BlockNode block) => shared.VocoderRuns.GetOrCompute(block.Name, () => PrepareFresh(ctx, block), ctx.Check);

    private VocoderRun PrepareFresh(PlanContext ctx, BlockNode block)
    {
        Func<string, string> text = Text(block);
        foreach (string curved in new[] { "low", "high", "width", "sibilance", "shift", "mix", "gain" })
        {
            if (text(curved).Contains("auto", StringComparison.Ordinal) || text(curved).Contains("lfo", StringComparison.Ordinal) || text(curved).Contains("env", StringComparison.Ordinal))
            {
                throw new NotSupportedException($"{block.Name}: the planner takes no curve on the vocoder's {curved}");
            }
        }

        Vocoder.Settings s = Vocoder.Settings.Of(text);
        long length = VocoderLength(block);
        int nseg = (int)((length + Bar - 1) / Bar);
        short[][] x = Range(ctx, Input(block).Block, 0, length), m = Range(ctx, ModulatorOf(block)!.Block, 0, length);
        VocoderCache.Track track = VocoderStore.ByBlock.GetOrAdd(block.Name, static _ => new VocoderCache.Track());
        lock (track.Gate) return PrepareLocked(ctx, block, track, s, length, nseg, x, m);
    }

    private VocoderRun PrepareLocked(PlanContext ctx, BlockNode block, VocoderCache.Track track, Vocoder.Settings s, long length, int nseg, short[][] x, short[][] m)
    {
        while (track.Segments.Count < nseg + 1) track.Segments.Add(null);
        while (track.Boundaries.Count < nseg + 1) track.Boundaries.Add(null);

        // the key of segment k: everything before it and its own carrier and voice samples (a hash chain), so a changed bar changes the key of its segment and every later one
        string settingsKey = (s with { Mix = 0, GainDb = 0 }).ToString() + "|rate=" + Rate;
        string[] keys = new string[nseg + 1];   // keys[k + 1] is the key of segment k; keys[0] is the start
        keys[0] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settingsKey)));
        for (int k = 0; k < nseg; k++)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.ASCII.GetBytes(keys[k]));
            long from = k * (long)Bar, to = Math.Min(length, from + Bar);
            for (int c = 0; c < 2; c++)
            {
                hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(x[c].AsSpan((int)from, (int)(to - from))));
                hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(m[c].AsSpan((int)from, (int)(to - from))));
            }

            keys[k + 1] = Convert.ToHexString(hash.GetHashAndReset());
        }

        // the first segment that is not held for exactly this sound: from there on the bank runs again
        int first = 0;
        while (first < nseg && track.Segments[first] is { } seg && (Mutation == VocoderMutation.KeepSegmentsAfterEdit || seg.Key == keys[first + 1])) first++;
        while (first > 0 && (track.Boundaries[first] is not { } at || at.Key != keys[first])) first--;   // the state at the start of the first one must be of this sound too

        double[] eo = new double[2], ec = new double[2];
        Vocoder.Bank bank = new(Rate, s, 0, 2);
        if (first > 0)
        {
            bank.Import(track.Boundaries[first]!.State);
            if (SumMode == VocoderSums.Stored)
            {
                eo = [.. track.Boundaries[first]!.EnergyOut];
                ec = [.. track.Boundaries[first]!.EnergyCarrier];
            }
            else
            {
                long t1 = Stopwatch.GetTimestamp();
                for (int k = 0; k < first; k++)
                {
                    double[][] y = track.Segments[k]!.Y;
                    long from = k * (long)Bar;
                    for (int c = 0; c < 2; c++)
                    {
                        for (int i = 0; i < y[c].Length; i++)
                        {
                            eo[c] += y[c][i] * y[c][i];
                            double xv = x[c][from + i];
                            ec[c] += xv * xv;
                        }
                    }
                }

                shared.Stats.AddVocoderReplayed(first * (long)Bar, Stopwatch.GetElapsedTime(t1));
            }
        }

        double[] xs = new double[2], ys = new double[2];
        long filtered = 0;   // this preparation's own count (the planner's total is moved by every preparation)
        long t0 = Stopwatch.GetTimestamp();
        for (int k = first; k < nseg; k++)
        {
            if (Mutation == VocoderMutation.KeepSegmentsAfterEdit && track.Segments[k] is not null) continue;
            track.Boundaries[k] = new VocoderCache.Boundary(keys[k], ExportOf(bank), [.. eo], [.. ec]);
            long from = k * (long)Bar, to = Math.Min(length, from + Bar);
            double[][] made = [new double[to - from], new double[to - from]];
            double[] subOut = new double[2], subCarrier = new double[2];
            for (long i = from; i < to; i++)
            {
                for (int c = 0; c < 2; c++) xs[c] = x[c][i];
                bank.Step(VocoderRenderer.VoiceOf(m[0][i], m[1][i], true), xs, ys);
                for (int c = 0; c < 2; c++)
                {
                    made[c][i - from] = Mutation == VocoderMutation.FloatStorage ? (float)ys[c] : ys[c];
                    if (Mutation == VocoderMutation.SumInSegmentOrder)
                    {
                        subOut[c] += ys[c] * ys[c];
                        subCarrier[c] += xs[c] * xs[c];
                    }
                    else
                    {
                        eo[c] += ys[c] * ys[c];
                        ec[c] += xs[c] * xs[c];
                    }
                }
            }

            if (Mutation == VocoderMutation.SumInSegmentOrder)
            {
                for (int c = 0; c < 2; c++)
                {
                    eo[c] += subOut[c];
                    ec[c] += subCarrier[c];
                }
            }

            track.Segments[k] = new VocoderCache.Segment(keys[k + 1], made);
            shared.Stats.VocoderSegmentsMade.Add(k);
            filtered += to - from;
        }

        track.Boundaries[nseg] = new VocoderCache.Boundary(keys[nseg], ExportOf(bank), [.. eo], [.. ec]);
        TimeSpan filterTime = Stopwatch.GetElapsedTime(t0);
        shared.Stats.AddVocoderFiltered(filtered, filterTime);
        AddEffectCost(ctx, filtered, TimeSpan.Zero);   // as before the split: the filtered frames count as effect frames (the time is the vocoder's own, VocoderFilterTime)
        double[] scales = [Vocoder.ScaleOf(eo[0], ec[0], s), Vocoder.ScaleOf(eo[1], ec[1], s)];
        if (Mutation == VocoderMutation.SkipSumReplay && VocoderStore.Totals.TryGetValue(block.Name, out (double[] Out, double[] Carrier) held0))
        {
            scales = [Vocoder.ScaleOf(held0.Out[0], held0.Carrier[0], s), Vocoder.ScaleOf(held0.Out[1], held0.Carrier[1], s)];
        }

        VocoderStore.Totals[block.Name] = ([.. eo], [.. ec]);
        return new VocoderRun(x, m, length, s, scales, track);
    }

    private static double[] ExportOf(Vocoder.Bank bank)
    {
        double[] v = new double[bank.StateLength];
        bank.Export(v);
        return v;
    }

    // frames [a, b) of a vocoder: the pre-scale segments that were made once, the scale of the whole song, then Build's own Final and soft limit
    private short[][] Vocode(PlanContext ctx, BlockNode block, long a, long b)
    {
        if (Text(block)("enabled").Trim('"') == "off") throw new NotSupportedException($"{block.Name}: the planner does not make a bypassed vocoder");
        double[][] exact = Unrounded(ctx, block, a, b);
        return [[.. exact[0].Select(Vocoder.Limited)], [.. exact[1].Select(Vocoder.Limited)]];
    }

    /// <summary>The samples of a range before the rounding to 16 bits (Build's own <see cref="Vocoder.Final"/>), for a bit for bit comparison with <see cref="Vocoder.Process"/>.</summary>
    public double[][] Unrounded(string name, long a, long b) => Unrounded(new PlanContext(), Block(name), a, b);

    private double[][] Unrounded(PlanContext ctx, BlockNode block, long a, long b)
    {
        VocoderRun run = Prepare(ctx, block);
        double[][] result = [new double[b - a], new double[b - a]];
        // the segments this range reads, taken under the track's lock (another planner over the same cache may be growing the lists)
        if (b <= a) return result;
        int firstSeg = (int)(a / Bar), lastSeg = (int)((b - 1) / Bar);
        VocoderCache.Segment[] held;
        lock (run.Track.Gate) held = [.. Enumerable.Range(firstSeg, lastSeg - firstSeg + 1).Select(k => run.Track.Segments[k]!)];
        Vocoder.Settings s = run.Settings;
        double mix = Math.Clamp(s.Mix, 0, 1);
        for (long i = a; i < b; i++)
        {
            double[][] y = held[(int)(i / Bar) - firstSeg].Y;
            for (int c = 0; c < 2; c++)
            {
                double dry = run.Carrier[c][i], vocoded = y[c][i % Bar];
                result[c][i - a] = Mutation == VocoderMutation.ScaleBeforeMix
                    ? (dry * (1 - mix)) + (vocoded * (run.Scales[c] * mix))
                    : Vocoder.Final(dry, vocoded, run.Scales[c], s);
            }
        }

        return result;
    }
}
