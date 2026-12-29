using System.Collections.Concurrent;
using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

// ample 3 (FloatMode All): effect segments as floats end to end. The 16-bit paths stay as they are; this file is only reached when the song makes float takes
// everywhere and the effect has a float twin. An effect reads the float segments of its input, runs ProcessFloat and keeps the floats in FloatStore; a reader of
// 16-bit steps gets them rounded once, at the end.
internal sealed partial class SegmentPlanner
{
    private readonly ConcurrentDictionary<(string Block, bool Keyed), bool> floatCapable = new();

    /// <summary>
    /// Gets the float tier of the segment cache (memory, and a folder when <see cref="FloatDisk"/> is set): one for every fork. With a store per front the player's front
    /// found nothing of what the plan pool's fronts had made, and rendered an ample 3 master again from the start of the song for every segment (2026-12-22).
    /// </summary>
    internal FloatSegmentStore FloatStore => shared.FloatStoreOf(FloatDisk, FloatDiskBytes);

    /// <summary>Gets the folder of the float segments, or null for memory only.</summary>
    public string? FloatDisk { get; init; }

    /// <summary>Gets the most bytes the folder of <see cref="FloatDisk"/> may take (the project's <c>pulse.cache</c>).</summary>
    public long FloatDiskBytes { get; init; } = 4L << 30;

    /// <summary>
    /// Gets whether an instrument that plays live in a quick start gives the floats of its float take. Off, it gives 16-bit steps, cut at full scale, as the exact
    /// side of the planner does; a session that plays its instruments from their takes needs neither.
    /// </summary>
    public bool FloatInstruments { get; init; }

    /// <summary>
    /// Gets the function that gives the exact float segment of a block for a <see cref="SegmentInput"/> (null for a 16-bit song). A segment the float store does not
    /// hold (a 16-bit one from an earlier session or an older AMPLE) is a miss: it is made again as floats here, never widened from its 16-bit steps.
    /// </summary>
    /// <param name="name">The block.</param>
    /// <returns>The function, or null.</returns>
    internal Func<long, long, float[][]?>? FloatSourceOf(string name) => FloatSong ? (a, b) => RangeFloat(name, a, b) : null;

    private bool FloatSong => TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true) == FloatMode.All;

    // the block's own mode (its takes 16 or takes float replaces the song's for that block only): float means All, as Build decides it
    private bool BlockFloat(BlockNode block) => BlockModeOf(block) == FloatMode.All;

    private FloatMode BlockModeOf(BlockNode block) => TakePrecision.BlockMode(
        TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true),
        block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value);

    // whether the block runs as floats here: a float song, no instrument; a mixer, bus, crossfade, vocoder and reverse always; an effect or a convolution whose twin takes floats
    private bool UsesFloat(PlanContext ctx, BlockNode block, bool keyed)
    {
        if (!BlockFloat(block) || InstrumentLike(block)) return false;
        if (PlayOf(ctx, block) is not null) return true;
        if (IsPluginBlock(block.Type) && PlaysTake(block.Name)) return false;   // asking its live form would start the plugin
        if (block.Type is "mixer" or "bus" or "crossfade" or "send" or "join" or "vocoder" or "reverse") return true;
        if (InputGuarded(block) && !TakeIsFloat(Input(block).Block, 0)) return false;   // ample 3: Build makes a 16-bit take from a 16-bit input
        return floatCapable.GetOrAdd((block.Name, keyed), _ =>
        {
            if (block.Type == "convolution") return MakeConvolution(block) is IFloatStreamingEffect c && c.TakesFloat(true);
            IStreamingEffect? twin = Twin(block, keyed);
            return keyed ? twin is IFloatKeyedStreamingEffect k && k.TakesFloat(true) : twin is IFloatStreamingEffect f && f.TakesFloat(true);
        });
    }

    // the eq, bitcrusher, filter, deesser, width and duck of an ample 3 song (TakePrecision.NeedsFloatInput): Build makes their take float only after a float input
    private bool InputGuarded(BlockNode block) => TakePrecision.NeedsFloatInput(block, AmpleVersions.Of(doc.Project));

    // whether Build writes the take of this block as a float take: its type is float in its mode, and a guarded effect also needs a float input
    private bool TakeIsFloat(string name, int depth)
    {
        if (FloatMixes is not null && FloatMixes.ContainsKey(name)) return true;
        BlockNode block = Block(name);
        if (depth > 64 || !TakePrecision.Makes(block.Type, block.Sections.Count > 0, BlockModeOf(block))) return false;
        return !InputGuarded(block) || TakeIsFloat(InputOf(block).Block, depth + 1);
    }

    /// <summary>Frames [a, b) of the block's take as floats per channel (two): the float segments of a float block, else the 16-bit range widened exactly.</summary>
    /// <param name="name">The block.</param>
    /// <param name="a">The first frame.</param>
    /// <param name="b">The frame after the last one.</param>
    /// <returns>The floats.</returns>
    public float[][] RangeFloat(string name, long a, long b) => FloatRange(new PlanContext(), name, a, b);

    // the frames of a block's take in the precision the build reads it in (floats in an ample 3 song, else the 16-bit steps widened exactly), for work that a close stops
    internal float[][] RangeAsBuilt(string name, long a, long b, CancellationToken token) =>
        FloatSong ? FloatRange(new PlanContext(token: token), name, a, b) : WidenSteps(Range(name, a, b, token));

    private float[][] FloatRange(PlanContext ctx, string name, long a, long b)
    {
        BlockNode block = Block(name);
        if (FloatMixes is not null && FloatMixes.TryGetValue(name, out float[][]? take)) return SliceFloat(take, a, b);   // a float take as Build wrote it
        // a quick start: an instrument that plays live is not cut at full scale either, as its float take is not
        if (FloatInstruments && ctx.Adaptive is { } playing && b > a && InstrumentLike(block) && BlockFloat(block)) return AdaptiveFloat(ctx, playing, name, a, b);
        if (b <= a || !UsesFloat(ctx, block, KeyOf(block) is not null)) return WidenSteps(Range(ctx, name, a, b));
        if (a < 0 || b > Length(name))
        {
            // outside the take is silence: the valid inside as floats (never through 16-bit steps), zeros before and after
            float[][] padded = [new float[b - a], new float[b - a]];
            long from = Math.Max(0, a), to = Math.Min(b, Length(name));
            if (from < to)
            {
                float[][] inside = FloatRange(ctx, name, from, to);
                for (int c = 0; c < 2; c++) Array.Copy(inside[c], 0, padded[c], from - a, to - from);
            }

            return padded;
        }

        if (ctx.Adaptive is { } run) return AdaptiveFloat(ctx, run, name, a, b);   // Adaptive Live: never through the store
        RefuseHeardPlugins(name);
        return FloatCached(ctx, name, a, b);
    }

    // a block range of an Adaptive Live run as floats: made fresh, the ranges several blocks read are made once, what the planner refuses stays silent and is counted
    private float[][] AdaptiveFloat(PlanContext ctx, AdaptiveRun run, string name, long a, long b)
    {
        try
        {
            float[][] made = fanOut.Contains(name)
                ? run.FloatMemo.GetOrAdd((name, a, b), _ => new Lazy<float[][]>(() => ComputeFloat(ctx, name, a, b))).Value
                : ComputeFloat(ctx, name, a, b);
            run.Outputs?.AddOrUpdate(name, _ => (a, RoundSteps(made)), (_, kept) => b - a > kept.Frames[0].Length ? (a, RoundSteps(made)) : kept);
            return made;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            run.Refused[name] = e.Message;
            return [new float[b - a], new float[b - a]];
        }
    }

    // the block's own maths in floats, from its inputs' floats
    private float[][] ComputeFloat(PlanContext ctx, string name, long a, long b)
    {
        ctx.Check();
        BlockNode block = Block(name);
        if (PlayOf(ctx, block) is { } play) return PluginRange(ctx, block, play, a, b);
        if (InstrumentLike(block)) return InstrumentFloat(ctx, block, a, b);
        return block.Type switch
        {
            "mixer" or "bus" => MixFloat(ctx, block, a, b),
            "crossfade" => CrossfadeFloat(ctx, block, a, b),
            "send" => SendFloat(ctx, block, a, b),
            "join" => JoinFloat(ctx, block, a, b),
            "vocoder" => VocodeFloat(ctx, block, a, b),
            "reverse" => ReverseFloat(ctx, block, a, b),
            "convolution" => ConvolutionFloat(ctx, block, a, b, Input(block)),
            _ => EffectFloat(ctx, name, a, b),
        };
    }

    // an instrument of a quick start as floats; outside its take is silence
    private float[][] InstrumentFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        if (shared.PlaysPluginsLive(block.Name)) NoteApproximate(ctx);
        float[][] y = [new float[b - a], new float[b - a]];
        Jump(ctx, block, a, b, y);
        return y;
    }

    private float[][] FloatCached(PlanContext ctx, string name, long a, long b)
    {
        long first = a / Bar * Bar, last = (b + Bar - 1) / Bar * Bar;
        if (last > Length(name)) return ComputeFloat(ctx, name, a, b);   // a partial last bar is not on the grid: not kept
        string key = SegmentKey(name) + "|float-2";   // 2: made from float states (2026-12-22); a file on disk of before may lie next to a rounded state
        float[][] y = [new float[b - a], new float[b - a]];
        for (long s = first; s < last; s += Bar)
        {
            ctx.Check();
            if (!FloatStore.TryGet(key, s, s + Bar, out float[][] seg))
            {
                // no claim as SegmentStore has: a session reads its float blocks from their takes, so only the master comes here, one front at a time (0 of 2,257 segments
                // made side by side with 4 workers, 2026-12-22). Two fronts that do meet make the same floats, and one is kept (FloatSegmentStore.Duplicates counts it)
                shared.Probe?.Invoke("float-miss");
                // the state at the bar line, as the 16-bit segments get it (CachedBars): a segment that is not held any more is made from there, not from bar 1
                if (ledger is not null) Provide(ctx, name, s);
                long approximate = ctx.Approximations;
                seg = ComputeFloat(ctx, name, s, s + Bar);
                if (ctx.Approximations == approximate) FloatStore.Put(key, s, s + Bar, seg);   // only an exact segment is kept
            }

            long lo = Math.Max(s, a), hi = Math.Min(s + Bar, b);
            for (int c = 0; c < 2; c++) Array.Copy(seg[c], lo - s, y[c], lo - a, hi - lo);
        }

        return y;
    }

    // a bar of a float effect for the state pass (Advance): the same floats in, and the same maths, as EffectFloat; fed with 16-bit steps the state after the bar is another
    // one, and a segment made from it differs from Build's float take (2026-12-22)
    private long[] AdvanceFloat(PlanContext ctx, BlockNode block, IStatefulEffect twin, FromLine? keyFrom, long at0)
    {
        long shift = Shift(block);
        float[][] heard = CutAtEndFloat(block, FloatRange(ctx, Input(block).Block, at0 - shift, at0 + Bar - shift), at0);
        float[]? key = KeyFloats(ctx, keyFrom, at0 - shift, at0 + Bar - shift, Bar, Length(block.Name));
        float[] chunk = new float[2 * 377];
        long t0 = Stopwatch.GetTimestamp();
        for (int at = 0; at < Bar; at += 377)
        {
            ctx.Check();
            int n = Math.Min(377, Bar - at);
            for (int f = 0; f < n; f++)
            {
                chunk[2 * f] = heard[0][at + f];
                chunk[(2 * f) + 1] = heard[1][at + f];
            }

            if (key is null) ((IFloatStreamingEffect)twin).ProcessFloat(chunk.AsSpan(0, 2 * n), n, at0 + at);
            else ((IFloatKeyedStreamingEffect)twin).ProcessFloat(chunk.AsSpan(0, 2 * n), key.AsSpan(2 * at, 2 * n), n, at0 + at);
        }

        AddEffectCost(ctx, Bar, Stopwatch.GetElapsedTime(t0));
        return twin.SaveState();
    }

    // the effect branch of ComputeCore with floats in and out: the same warm-up, state restore, latency and key rules
    private float[][] EffectFloat(PlanContext ctx, string name, long a, long b)
    {
        BlockNode block = Block(name);
        FromLine input = Input(block);
        FromLine? keyFrom = KeyOf(block);
        long shift = Shift(block);
        IStreamingEffect twin = Twin(block, keyFrom is not null, ctx) ?? throw new InvalidOperationException("no twin for " + block.Type);
        if (keyFrom is not null) ((IKeyedStreamingEffect)twin).KeyFrames = Length(keyFrom.Block);
        int latency = twin.LatencyFrames;
        long start = ctx.Adaptive is { } quick ? QuickStartOf(quick, block, a) : Math.Max(0, a - (WarmByType is { } byType && byType.TryGetValue(block.Type, out long own) ? own : warm));
        long[]? entry = null;
        long approximate = ctx.Approximations;
        if (ctx.Adaptive is null && instrumentStart == PlannerStart.Checkpoint && checkpoints is not null && twin is IStatefulEffect stateful && checkpoints.At(ChainIdentity(name), a) is { } found)
        {
            stateful.RestoreState(found.State);
            if (found.Frame == a) entry = found.State;
            start = found.Frame;
            shared.Stats.AddEffectsRestored();
        }
        else if (start > 0)
        {
            NoteEffectsApproximate(ctx);
        }

        float[][] heard = CutAtEndFloat(block, FloatRange(ctx, input.Block, start - shift, b + latency - shift), start);
        int count = (int)(b + latency - start);
        float[] buffer = new float[2 * count];
        for (int f = 0; f < count; f++)
        {
            buffer[2 * f] = heard[0][f];
            buffer[(2 * f) + 1] = heard[1][f];
        }

        float[]? key = KeyFloats(ctx, keyFrom, start - shift, b + latency - shift, count, Length(name));
        bool learn = entry is not null && b - a == Bar && ctx.Approximations == approximate && twin is IStatefulEffect && IsStateful(name);
        long t0 = Stopwatch.GetTimestamp();
        for (int at = 0, n; at < count; at += n)
        {
            ctx.Check();
            n = Math.Min(377, (learn && at < Bar ? Bar : count) - at);
            if (key is null) ((IFloatStreamingEffect)twin).ProcessFloat(buffer.AsSpan(2 * at, 2 * n), n, start + at);
            else ((IFloatKeyedStreamingEffect)twin).ProcessFloat(buffer.AsSpan(2 * at, 2 * n), key.AsSpan(2 * at, 2 * n), n, start + at);
            if (learn && at + n == Bar) Learn(ctx, name, a, entry, ((IStatefulEffect)twin).SaveState());
        }

        AddEffectCost(ctx, count, Stopwatch.GetElapsedTime(t0));
        int skip = (int)(a - start) + latency;
        float[][] y = [new float[b - a], new float[b - a]];
        for (int f = 0; f < b - a; f++)
        {
            y[0][f] = buffer[2 * (skip + f)];
            y[1][f] = buffer[(2 * (skip + f)) + 1];
        }

        return y;
    }

    // a mixer or bus as Build's FloatMix: each input times one factor (gain x pan scale / 32768^2), summed in double, the mean of both sides for mono, times the bus gain
    private float[][] MixFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        block = BuildEngine.ApplyBusSolo(block, doc);
        MixSetup m = MixSetupOf(block);
        int count = (int)(b - a);
        double[][] sum = [new double[count], new double[count]];
        FromLine[] lines = m.Lines;
        float[][][]? ahead = ctx.Adaptive is { Parallelism: > 1 } run && lines.Length > 1 ? AdaptiveInputsFloat(ctx, run, m, a, b) : null;
        for (int index = 0; index < lines.Length; index++)
        {
            long shift = m.Shifts[index];
            float[][] x = ahead is not null ? ahead[index] : FloatRange(ctx, lines[index].Block, a - shift, b - shift);
            if (m.Moves(index))
            {
                for (int i = 0; i < count; i++)
                {
                    (int level, int left, int right) = m.At(index, a + i);
                    sum[0][i] += x[0][i] * ((double)left * level / (32768.0 * 32768.0));
                    sum[1][i] += x[1][i] * ((double)right * level / (32768.0 * 32768.0));
                }

                continue;
            }

            double leftFactor = (double)m.Scales[index][0] * m.Gains[index] / (32768.0 * 32768.0), rightFactor = (double)m.Scales[index][1] * m.Gains[index] / (32768.0 * 32768.0);
            for (int i = 0; i < count; i++)
            {
                sum[0][i] += x[0][i] * leftFactor;
                sum[1][i] += x[1][i] * rightFactor;
            }
        }

        if (m.Mono)
        {
            for (int i = 0; i < count; i++) sum[0][i] = (sum[0][i] + sum[1][i]) / 2;
            sum[1] = sum[0];
        }

        float[][] y = [new float[count], new float[count]];
        for (int i = 0; i < count; i++)
        {
            double bus = !m.Scaled ? 1.0 : m.Whole(a + i) / 32768.0;
            y[0][i] = (float)(sum[0][i] * bus);
            y[1][i] = (float)(sum[1][i] * bus);
        }

        return y;
    }

    // the inputs of a mixer or bus of an Adaptive Live run, made at the same time, each on a front of its own
    private float[][][] AdaptiveInputsFloat(PlanContext ctx, AdaptiveRun run, MixSetup m, long a, long b)
    {
        float[][][] made = new float[m.Lines.Length][][];
        ParallelOptions options = new() { MaxDegreeOfParallelism = run.Parallelism, CancellationToken = ctx.Token };
        try
        {
            Parallel.For(0, m.Lines.Length, options, i =>
            {
                SegmentPlanner front = Fork();
                PlanContext sub = new(ctx.Obsolete, token: ctx.Token) { Adaptive = run };
                AdaptiveRun? outer = estimating;
                estimating = run;
                try
                {
                    made[i] = front.FloatRange(sub, m.Lines[i].Block, a - m.Shifts[i], b - m.Shifts[i]);
                }
                finally
                {
                    estimating = outer;
                }
            });
        }
        catch (AggregateException e)
        {
            Exception first = e.Flatten().InnerExceptions.FirstOrDefault(x => x is not OperationCanceledException) ?? e.InnerExceptions[0];
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }

        return made;
    }

    // a crossfade as Build's float one: a faded out and b faded in by the same amounts (as floats over 32768), summed in float
    private float[][] CrossfadeFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        RefuseMixShape(block);
        long length = Length(block.Name);
        int count = (int)(b - a);
        float[][] Side(string port) =>
            block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == port) is { } from ? FloatRange(ctx, from.Block, a, b) : [new float[count], new float[count]];
        float[][] first = Side("a"), second = Side("b");
        (int[] outAmount, int[] inAmount) = CrossfadeAmounts(block, length);
        float[][] y = [new float[count], new float[count]];
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < count; i++)
            {
                float fadeOut = outAmount[a + i] / 32768f, fadeIn = inAmount[a + i] / 32768f;
                y[c][i] = (first[c][i] * fadeOut) + (second[c][i] * fadeIn);
            }
        }

        return y;
    }

    // a vocoder as Build's float one: the unrounded sum, soft limited in double, over 32768
    private float[][] VocodeFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        if (Text(block)("enabled").Trim('"') == "off") throw new NotSupportedException($"{block.Name}: the planner does not make a bypassed vocoder");
        if (ctx.Adaptive is not null) throw new NotSupportedException($"{block.Name}: a vocoder is scaled by the whole song; Adaptive Live leaves it silent");
        double[][] exact = Unrounded(ctx, block, a, b);
        return [.. exact.Select(c => c.Select(v => (float)(Ample.Audio.Engine.Vocoder.LimitedD(v) / 32768.0)).ToArray())];
    }

    // a reverse is a time mapping: frame t of the output is frame N-1-t of the input, the same floats
    private float[][] ReverseFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        FromLine input = Input(block);
        long n = Length(input.Block);
        if (ctx.Adaptive is { } adaptive)
        {
            float[][] wide = FloatRange(ctx, input.Block, n - b - adaptive.Pre, n - a);
            int from = checked((int)(wide[0].Length - (b - a)));
            return [.. wide.Select(c => c[from..].Reverse().ToArray())];
        }

        return [.. FloatRange(ctx, input.Block, n - b, n - a).Select(c => c.Reverse().ToArray())];
    }

    // frames [a, b) of a convolution as floats: the float twin from the block boundary before the first block the range reads
    private float[][] ConvolutionFloat(PlanContext ctx, BlockNode block, long a, long b, FromLine input)
    {
        ConvolutionImpulse impulse = ImpulseOf(block);
        IFloatStreamingEffect twin = (IFloatStreamingEffect)MakeConvolution(block);
        int latency = ((IStreamingEffect)twin).LatencyFrames;
        long start = 0;
        if (!impulse.Passes && latency > 0)
        {
            long wetFrom = Math.Max(0, a - impulse.Predelay);
            start = Math.Max(0, (wetFrom / impulse.Block) - 1) * impulse.Block;
            if (start > 0 && ctx.Adaptive is null) shared.Stats.AddConvolutionWarmup();
        }

        float[][] heard = FloatRange(ctx, input.Block, start, b + latency);
        int count = (int)(b + latency - start);
        float[] buffer = new float[2 * count];
        for (int f = 0; f < count; f++)
        {
            buffer[2 * f] = heard[0][f];
            buffer[(2 * f) + 1] = heard[1][f];
        }

        long t0 = Stopwatch.GetTimestamp();
        for (int at = 0; at < count; at += 377)
        {
            ctx.Check();
            int n = Math.Min(377, count - at);
            twin.ProcessFloat(buffer.AsSpan(2 * at, 2 * n), n, start + at);
        }

        AddEffectCost(ctx, count, Stopwatch.GetElapsedTime(t0));
        int skip = (int)(a - start) + latency;
        float[][] y = [new float[b - a], new float[b - a]];
        for (int f = 0; f < b - a; f++)
        {
            y[0][f] = buffer[2 * (skip + f)];
            y[1][f] = buffer[(2 * (skip + f)) + 1];
        }

        return y;
    }

    // the key as floats at the same take frames as the sound that reaches the twin (0 after the key's own end, as Build)
    private float[]? KeyFloats(PlanContext ctx, FromLine? key, long a, long b, int count, long limit)
    {
        if (key is null) return null;
        float[][] heard = FloatRange(ctx, key.Block, a, b);
        long end = Math.Min(limit, Length(key.Block));
        float[] y = new float[2 * count];
        for (int f = 0; f < count; f++)
        {
            if (a + f >= end) break;
            y[2 * f] = heard[0][f];
            y[(2 * f) + 1] = heard[1][f];
        }

        return y;
    }

    private float[][] CutAtEndFloat(BlockNode block, float[][] heard, long first)
    {
        if (!Cropped(block)) return heard;
        long end = Length(block.Name), from = Math.Max(0, end - first);
        if (from >= heard[0].LongLength) return heard;
        float[][] cut = [(float[])heard[0].Clone(), (float[])heard[1].Clone()];
        for (int c = 0; c < 2; c++) Array.Clear(cut[c], (int)from, cut[c].Length - (int)from);
        return cut;
    }

    private static float[][] SliceFloat(float[][] take, long a, long b)
    {
        float[][] y = [new float[b - a], new float[b - a]];
        for (int c = 0; c < 2; c++)
        {
            float[] side = take[Math.Min(c, take.Length - 1)];
            for (long i = Math.Max(0, a); i < Math.Min(b, side.Length); i++) y[c][i - a] = side[i];
        }

        return y;
    }

    private static float[][] WidenSteps(short[][] x) => [.. x.Select(c => c.Select(s => s / 32768f).ToArray())];

    // a reader of 16-bit steps (a mixer, the export) gets the floats rounded once, as the build's 16-bit take
    private static short[][] RoundSteps(float[][] x) => [.. x.Select(c => c.Select(v => (short)FloatTake.Round(v)).ToArray())];
}
