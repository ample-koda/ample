using System.Collections.Concurrent;
using System.Diagnostics;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// What one Adaptive Live request carries (plan/pulse/segments-on-demand.md 8.1 and 9.6): its pre-roll, how many inputs are made at once, and its own counters. It lives on the
/// request's <see cref="PlanContext"/>; a context that has one never reads or writes the segment store, the ledger, the restore points or the planner's statistics.
/// </summary>
internal sealed class AdaptiveRun(long pre, int parallelism)
{
    private long frames;
    private int blocks, approximate;

    /// <summary>Gets the frames of pre-roll before the range the caller wants.</summary>
    public long Pre { get; } = pre;

    /// <summary>Gets how many inputs of a mixer or bus are made at the same time.</summary>
    public int Parallelism { get; } = parallelism;

    /// <summary>Gets what each block gave, the longest range asked of it; null when nobody keeps them.</summary>
    public ConcurrentDictionary<string, (long From, short[][] Frames)>? Outputs { get; init; }

    /// <summary>Gets the first frame of the run (the pre-roll's start) and the frame after the last one wanted.</summary>
    public long From { get; init; }

    public long Limit { get; init; }

    /// <summary>Gets what the run worked out of controls it estimated (never shared with the exact side).</summary>
    public ConcurrentDictionary<string, (BlockNode Block, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> Points)> Controlled { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, (byte[] Level, byte[] Gate)> Estimates { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets what the run measured over the part it plays for a normalize or a denoise (an estimate, never shared with the exact side).</summary>
    public ConcurrentDictionary<string, object> Measured { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the follow blocks whose control was estimated.</summary>
    public ConcurrentDictionary<string, bool> Estimated { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the blocks left silent, with the reason.</summary>
    public ConcurrentDictionary<string, string> Refused { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the ranges of the blocks that two or more blocks read, made once within the run (several threads may ask).</summary>
    public ConcurrentDictionary<(string Name, long A, long B), Once> Memo { get; } = new();

    /// <summary>Gets the same for a float song (ample 3): ranges as floats.</summary>
    public ConcurrentDictionary<(string Name, long A, long B), Lazy<float[][]>> FloatMemo { get; } = new();

    public long Frames => Interlocked.Read(ref frames);

    public int Blocks => Volatile.Read(ref blocks);

    public int Approximate => Volatile.Read(ref approximate);

    public void AddFrames(long n) => Interlocked.Add(ref frames, n);

    public void AddBlock() => Interlocked.Increment(ref blocks);

    public void NoteApproximate() => Interlocked.Increment(ref approximate);
}

/// <summary>An instrument's take as far as it has been played from frame 0; guarded by itself.</summary>
/// <typeparam name="T">A sample: a 16-bit step, or a float.</typeparam>
internal sealed class TakePrefix<T>(IStreamingInstrument twin, int length)
{
    public IStreamingInstrument Twin { get; } = twin;

    public T[] Left { get; } = new T[length];

    public T[] Right { get; } = new T[length];

    public long Made { get; set; }
}

/// <summary>A range that one thread makes with its own context and every other thread that asks takes (a block that several blocks read).</summary>
internal sealed class Once
{
    private readonly object gate = new();
    private short[][]? value;

    /// <summary>Gets the range, making it with the caller's own function when nobody has yet.</summary>
    /// <param name="make">Makes the range (runs on the calling thread, under this object's lock).</param>
    /// <returns>The range.</returns>
    public short[][] Get(Func<short[][]> make)
    {
        lock (gate) return value ??= make();
    }
}

internal sealed partial class SegmentPlanner : IApproximatePlanner
{
    // the quick start the current thread works for (its controls may be estimates), or null on the exact side
    [ThreadStatic]
    private static AdaptiveRun? estimating;

    /// <inheritdoc/>
    public ApproximateResult ApproxRange(string block, long start, long limit, int preRollBars, int parallelism, Func<bool>? isObsolete, CancellationToken token) =>
        ApproxRange(block, start, limit, preRollBars, parallelism, false, isObsolete, token);

    /// <inheritdoc/>
    public ApproximateResult ApproxRange(
        string block, long start, long limit, int preRollBars, int parallelism, bool keepBlocks, Func<bool>? isObsolete, CancellationToken token) =>
        Fork().ApproxCore(block, start, limit, preRollBars, parallelism, keepBlocks, isObsolete, token);   // a front of its own: the caller's may be in use by an exact request

    private ApproximateResult ApproxCore(
        string block, long start, long limit, int preRollBars, int parallelism, bool keepBlocks, Func<bool>? isObsolete, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(preRollBars);
        long length = Length(block);
        if (start < 0 || limit > length || start >= limit) throw new ArgumentOutOfRangeException(nameof(start), $"{block}: [{start}, {limit}) is not inside the take of {length} frames");
        long from = Math.Max(0, start - ((long)preRollBars * Bar));   // before the block's own first frame there is nothing to start earlier: a start at 0 is Build's
        AdaptiveRun run = new((long)preRollBars * Bar, Math.Max(1, parallelism))
        {
            From = from,
            Limit = limit,
            Outputs = keepBlocks ? new(StringComparer.Ordinal) : null,
        };
        PlanContext ctx = new(isObsolete, token: token) { Adaptive = run };
        short[][] made;
        float[][]? madeFloat = null;
        AdaptiveRun? outer = estimating;
        estimating = run;
        try
        {
            if (UsesFloat(ctx, Block(block), KeyOf(Block(block)) is not null) && limit > from)
            {
                madeFloat = ComputeFloat(ctx, block, from, limit);   // ample 3: the floats; the 16-bit steps below are their rounding
                made = RoundSteps(madeFloat);
            }
            else
            {
                made = Compute(ctx, block, from, limit);
            }   // the top block's own refusal is the caller's: only the blocks below it are left silent
        }
        finally
        {
            estimating = outer;
        }

        long count = limit - start, skip = start - from;
        short[][] frames = [new short[count], new short[count]];
        for (int c = 0; c < 2; c++) Array.Copy(made[c], skip, frames[c], 0, count);
        run.Outputs?.TryAdd(block, (from, made));
        return new ApproximateResult(frames, from, run.Frames, run.Blocks, run.Approximate, new Dictionary<string, string>(run.Refused, StringComparer.Ordinal))
        {
            FloatFrames = madeFloat is null ? null : [.. madeFloat.Select(c => c[(int)skip..])],
            Blocks = run.Outputs,
            Estimated = [.. run.Estimated.Keys.Order(StringComparer.Ordinal)],
        };
    }

    /// <inheritdoc/>
    public int QuickTailBars
    {
        get => shared.QuickTailBars;
        set => shared.QuickTailBars = Math.Max(0, value);
    }

    // where an effect of a quick start begins: at the request's own start, and an echo or a reverb as much earlier as it rings, up to QuickTailBars before the
    // run's start (also through a chain of them)
    private long QuickStartOf(AdaptiveRun run, BlockNode block, long a)
    {
        long cap = (long)QuickTailBars * Bar, extra = Math.Max(0, RingFrames(block) - run.Pre);
        return Math.Min(a, Math.Max(Math.Max(0, run.From - cap), a - extra));
    }

    // how long an echo or a reverb is still heard after its input (to -40 dB for an echo); 0 for every other block
    private long RingFrames(BlockNode block)
    {
        Func<string, string> text = Text(block);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (block.Type == "reverb") return 4L * Rate;
        if (block.Type != "delay") return 0;
        int feedback = Math.Clamp(Ample.Audio.Engine.AudioEffects.Read(T("feedback"), 35), 0, 90);
        double echoes = Ample.Audio.Streaming.StreamingEffects.EchoesFor(feedback, 0.01);   // the engine's own maths: the same place on every machine (#2515)
        bool synced = T("sync").Length > 0 && T("sync") != "off";   // a synced echo: taken as a beat long
        double one = synced ? Bar / 4.0 : Math.Clamp(Ample.Audio.Engine.AudioEffects.Read(T("time"), 250), 1, 2000) * (double)Rate / 1000;
        return (long)(one * echoes);
    }

    /// <inheritdoc/>
    public bool IsWarm(string block, long start, long limit)
    {
        if (ledger is null) return false;
        try
        {
            return WarmPlan(block, start, limit).Count == 0;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    // a block range of an Adaptive Live run: made fresh at the frame it is asked from, never through the store or the ledger; what the planner refuses stays silent and is counted
    private short[][] AdaptiveRange(PlanContext ctx, AdaptiveRun run, string name, long a, long b)
    {
        try
        {
            // several blocks may read it, and several threads may ask: one makes it (with its own context), the others take what it made
            short[][] made = fanOut.Contains(name) ? run.Memo.GetOrAdd((name, a, b), static _ => new Once()).Get(() => Compute(ctx, name, a, b)) : Compute(ctx, name, a, b);
            run.Outputs?.AddOrUpdate(
                name, _ => (a, [(short[])made[0].Clone(), (short[])made[1].Clone()]),
                (_, kept) => b - a > kept.Frames[0].Length ? (a, [(short[])made[0].Clone(), (short[])made[1].Clone()]) : kept);
            return made;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            run.Refused[name] = e.Message;
            return [new short[b - a], new short[b - a]];
        }
    }

    // the inputs of a mixer or bus are chains that do not depend on each other: made at the same time, each on a front of its own
    private short[][][] AdaptiveInputs(PlanContext ctx, AdaptiveRun run, BlockNode block, FromLine[] lines, long a, long b)
    {
        short[][][] made = new short[lines.Length][][];
        ParallelOptions options = new() { MaxDegreeOfParallelism = run.Parallelism, CancellationToken = ctx.Token };
        try
        {
            Parallel.For(0, lines.Length, options, i =>
            {
                SegmentPlanner front = Fork();
                PlanContext sub = new(ctx.Obsolete, token: ctx.Token) { Adaptive = run };
                AdaptiveRun? outer = estimating;
                estimating = run;
                try
                {
                    long shift = ReadShift(block, lines[i]);
                    made[i] = front.Range(sub, lines[i].Block, a - shift, b - shift);
                }
                finally
                {
                    estimating = outer;
                }
            });
        }
        catch (AggregateException e)
        {
            // a seek that makes the work obsolete stops every task the same way: that is one cancellation, not a failure
            Exception first = e.Flatten().InnerExceptions.FirstOrDefault(x => x is not OperationCanceledException) ?? e.InnerExceptions[0];
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }

        return made;
    }

    // [a, b) of an instrument's take played from frame 0 and kept: it only ever goes forward from where it stood, so every unit after the first adds its own stretch.
    // With floats given the frames go there, from a run of its own
    private short[][] FromStartOfTake(PlanContext ctx, BlockNode block, long a, long b, long to, float[][]? floats)
    {
        if (floats is null)
        {
            short[][] y = [new short[b - a], new short[b - a]];
            Extend(shared.Prefixes.GetOrCompute(block.Name, () => new TakePrefix<short>(Make(block), (int)TakeFrames(block))), y);
            return y;
        }

        Extend(shared.FloatPrefixes.GetOrCompute(block.Name, () => new TakePrefix<float>(Make(block), (int)TakeFrames(block))), floats);
        return [];

        void Extend<T>(TakePrefix<T> kept, T[][] y)
        {
            lock (kept)
            {
                int[] buffer = new int[2 * 512];
                while (kept.Made < to)
                {
                    ctx.Check();
                    int n = (int)Math.Min(512, to - kept.Made);
                    long t0 = Stopwatch.GetTimestamp();
                    if (kept is TakePrefix<float> wide)
                    {
                        RenderWide(kept.Twin, buffer, n);
                        Span<float> made = FloatLane.As(buffer.AsSpan());
                        for (int k = 0; k < n; k++) (wide.Left[kept.Made + k], wide.Right[kept.Made + k]) = (made[2 * k], made[(2 * k) + 1]);
                    }
                    else if (kept is TakePrefix<short> steps)
                    {
                        kept.Twin.Render(buffer, n, 2);
                        for (int k = 0; k < n; k++) (steps.Left[kept.Made + k], steps.Right[kept.Made + k]) = ((short)buffer[2 * k], (short)buffer[(2 * k) + 1]);
                    }

                    kept.Made += n;
                    ctx.Adaptive!.AddFrames(n);
                    AddInstrumentCost(ctx, n, Stopwatch.GetElapsedTime(t0));
                }

                long from = Math.Max(0, a);
                Array.Copy(kept.Left, from, y[0], from - a, to - from);
                Array.Copy(kept.Right, from, y[1], from - a, to - from);
            }
        }
    }

    // the next n frames of an instrument as floats for two channels, in the bits of the buffer: those of its float take, or its 16-bit steps widened when it has none
    private static void RenderWide(IStreamingInstrument live, int[] buffer, int n)
    {
        if (live is IFloatInstrument { GivesFloat: true } giving)
        {
            giving.RenderFloat(FloatLane.As(buffer.AsSpan(0, 2 * n)), n, 2);
            return;
        }

        live.Render(buffer, n, 2);
        FloatLane.Widen(buffer.AsSpan(0, 2 * n));
    }

    // the last n frames of two channels
    private static short[][] Tail(short[][] x, long n)
    {
        int from = checked((int)(x[0].Length - n));
        return [x[0][from..], x[1][from..]];
    }
}
