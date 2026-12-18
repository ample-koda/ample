using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The normalize and the denoise (live twins from a measured input): the gain of a normalize and the noise floor of a denoise are measured over the WHOLE take of the
/// input, once, with the engine's own functions (<see cref="StreamingEffects.Analyse(short[][], int, SampleMath)"/>, <see cref="DenoiseInput"/>), and the twins the Studio plays
/// (<see cref="StreamingEffects.Normalize"/>, <see cref="StreamingEffects.Denoise"/>) then run as any effect twin of the planner: the gain is exact on every range, the denoise
/// starts as far back as its warm-up (all the way in Exact). An Adaptive Live run has no whole take: it measures the part it plays (an estimate, counted as an approximate start).
/// </summary>
internal sealed partial class SegmentPlanner
{
    private static bool IsMeasuredEffect(BlockNode block) => block.Type is "normalize" or "denoise";

    // a bypassed block passes its input on and measures nothing
    private bool IsOff(BlockNode block) => Text(block)("enabled").Trim().Trim('"') == "off";

    // the twin of a normalize or a denoise: from the measurement of its input when there is a request (ctx), else a twin that only says what kind it is (no measurement is made for it)
    private IStreamingEffect? MeasuredTwin(BlockNode block, PlanContext? ctx)
    {
        Func<string, string> text = Text(block);
        StreamTiming timing = Timing(1, songBars, block);
        bool shape = ctx is null || IsOff(block);
        if (block.Type == "normalize")
        {
            // limit on has no live form (a look-ahead limiter over the whole take): no twin, and Pulse says so when it opens the song
            if (StreamingEffects.MeasuredReason(block.Type, text, false, Rate) is not null) return null;
            return StreamingEffects.Normalize(text, shape ? NormalizeAnalysis.Provisional(new NormalizeLater()) : NormalizeOf(ctx!, block, text, timing), 2, timing);
        }

        return StreamingEffects.Denoise(text, shape ? ShapeDenoise(timing) : DenoiseOf(ctx!, block, timing), 2, timing);
    }

    // a take that only gives the shape of the twin (its look-ahead, its float form): never played
    private static DenoiseInput ShapeDenoise(StreamTiming timing)
    {
        float[][] quiet = [new float[4096], new float[4096]];
        return FloatTake.Makes("denoise", false, timing.FloatMode) ? new DenoiseInput(quiet, Rate) : new DenoiseInput([new short[4096], new short[4096]], Rate);
    }

    private NormalizeAnalysis NormalizeOf(PlanContext ctx, BlockNode block, Func<string, string> text, StreamTiming timing)
    {
        SampleMath math = SampleMath.Of(text);
        return Measure(ctx, block, () => AnalysisOver(ctx, block, 0, Length(block.Name), math, timing), (from, to) => AnalysisOver(ctx, block, from, to, math, timing), shared.Analyses);
    }

    private DenoiseInput DenoiseOf(PlanContext ctx, BlockNode block, StreamTiming timing) =>
        Measure(ctx, block, () => LearnOver(ctx, block, 0, Length(block.Name), timing), (from, to) => LearnOver(ctx, block, from, to, timing), shared.Floors);

    // the whole measurement once (kept by the planner for every request), or an estimate over the part an Adaptive Live run plays (kept by the run)
    private T Measure<T>(PlanContext ctx, BlockNode block, Func<T> whole, Func<long, long, T> part, Memo<string, T> kept)
        where T : class
    {
        if (ctx.Adaptive is not { } run) return kept.GetOrCompute(block.Name, whole, ctx.Check);
        long length = Length(block.Name);
        return (T)run.Measured.GetOrAdd(block.Name, _ =>
        {
            run.NoteApproximate();   // the whole take is not made for a quick start: the part that plays stands in
            return part(Math.Clamp(run.From, 0, length), Math.Clamp(run.Limit, 0, length));
        });
    }

    // the input as the block's twin reads it over [from, to) of its own frames: floats when the twin gives floats, as Build's float path reads its input; one channel for a mono input
    private NormalizeAnalysis AnalysisOver(PlanContext ctx, BlockNode block, long from, long to, SampleMath math, StreamTiming timing)
    {
        bool mono = TwinInputMono(block);
        if (FloatTake.Makes(block.Type, false, timing.FloatMode))
        {
            float[][] floats = HeardFloat(ctx, block, from, to);
            return StreamingEffects.Analyse(mono ? [floats[0]] : floats, Rate, math);
        }

        short[][] steps = Heard(ctx, block, from, to);
        return StreamingEffects.Analyse(mono ? [steps[0]] : steps, Rate, math);
    }

    private DenoiseInput LearnOver(PlanContext ctx, BlockNode block, long from, long to, StreamTiming timing)
    {
        bool mono = TwinInputMono(block);
        if (FloatTake.Makes(block.Type, false, timing.FloatMode))
        {
            float[][] floats = HeardFloat(ctx, block, from, to);
            return new DenoiseInput(mono ? [floats[0]] : floats, Rate);
        }

        short[][] steps = Heard(ctx, block, from, to);
        return new DenoiseInput(mono ? [steps[0]] : steps, Rate);
    }

    // what reaches the block over [from, to) of its own frames (a placed block reads its input from its own first bar and is cut at its own end, as in the effect branch)
    private short[][] Heard(PlanContext ctx, BlockNode block, long from, long to)
    {
        long shift = Shift(block);
        return CutAtEnd(block, Range(ctx, Input(block).Block, from - shift, to - shift), from);
    }

    private float[][] HeardFloat(PlanContext ctx, BlockNode block, long from, long to)
    {
        long shift = Shift(block);
        return CutAtEndFloat(block, FloatRange(ctx, Input(block).Block, from - shift, to - shift), from);
    }
}
