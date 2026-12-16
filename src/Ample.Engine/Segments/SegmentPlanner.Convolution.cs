using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The convolution (T6): Build convolves the whole input in blocks of the take (block k holds take frames k x block on; a response is never longer than one block), adds the
/// tail of the block before to the start of the next and blends each frame with the dry sound at the pre-delayed frame. So the sound at a frame depends on its own block, on the
/// block before it and, through the pre-delay, on the block of the frame a pre-delay earlier; a range therefore starts at the block boundary one block before that, and the
/// twin (<see cref="StreamingEffects.Convolution"/>, the engine's own math, every block convolved on the calling thread) gives Build's samples bit for bit from there on.
/// </summary>
internal sealed partial class SegmentPlanner
{
    // the project folder an impulse response named by a file is read from (ProjectRoot, one property for every kind of file); no folder is null here, as before
    private string? ImpulseRoot => ProjectRoot.Length > 0 ? ProjectRoot : null;

    /// <summary>Gets the AMPLE folder of the installed packs, or null for the default one.</summary>
    public string? AmpleRoot { get; init; }

    /// <summary>Gets how many convolution ranges started from a block boundary before the range (exact: the blocks before it are not needed).</summary>
    public int ConvolutionWarmups => shared.Stats.ConvolutionWarmups;

    // the block as the renderer reads it: its values in the template's units
    private Func<string, string> ConvolutionText(BlockNode block)
    {
        if (block.ControlRefs.Count > 0) throw new NotSupportedException($"{block.Name}: the planner takes no control on a convolution yet");
        BlockNode normalized = spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) ? UnitValues.Normalize(block, template.Sections) : block;
        Func<string, string> text = Text(normalized);
        foreach (string curved in new[] { "mix", "level" })
        {
            string value = text(curved);
            if (Automation.Is(value) || RandomCurves.Is(value)) throw new NotSupportedException($"{block.Name}: the planner takes no curve on the convolution's {curved} yet");
        }

        return text;
    }

    private string? ImpulseFile(BlockNode block) => ImportAudioRenderer.FileOf(ImpulseRoot, block, AmpleRoot);

    private ConvolutionImpulse ImpulseOf(BlockNode block)
    {
        return shared.Impulses.GetOrCompute(block.Name, () =>
        {
            Func<string, string> text = ConvolutionText(block);
            // a bypassed block never reads its response (Build passes the sound on first): an empty one stands in
            return text("enabled") == "off" ? ConvolutionImpulse.Of([], 0, 0, 0, SampleMath.Of(text)) : ConvolutionImpulse.Load(ImpulseRoot, block, AmpleRoot, text, Rate, SampleMath.Of(text));
        });
    }

    /// <summary>What the impulse response is: the file's path, size, write time and content (the values that shape it are in the block's own identity).</summary>
    private string ImpulseIdentity(BlockNode block)
    {
        if (block.Type != "convolution") return string.Empty;
        return shared.ImpulseIdentities.GetOrCompute(block.Name, () =>
        {
            string? path = ImpulseFile(block);
            string identity = "\nimpulse=";
            if (path is null || Text(block)("enabled") == "off")
            {
                identity += "none";   // Load will say so (AMP5350) when it is made
            }
            else
            {
                identity += Ample.Audio.Engine.SampleFingerprints.Describe(path, Content);
            }

            return identity;
        });
    }

    // the look-ahead of a block's twin in frames (the convolution's twin needs its response, so it is made here)
    private int LatencyFramesOf(BlockNode block)
    {
        if (block.Type != "convolution") return ShapeTwin(block)?.LatencyFrames ?? throw new InvalidOperationException("no twin for " + block.Type);   // Twin binds the controls
        return MakeConvolution(block).LatencyFrames;
    }

    // the planner works off the audio thread: a response of any length (the live limit is the look-ahead of a stage that plays now)
    private IStreamingEffect MakeConvolution(BlockNode block) =>
        StreamingEffects.Convolution(ConvolutionText(block), ImpulseOf(block), 2, Timing(1, songBars, block), worker: false, anyBlock: true)
        ?? throw new InvalidOperationException("no twin for " + block.Type);

    // frames [a, b) of a convolution: the twin from the block boundary one block before the first block the range reads
    private short[][] ConvolutionRange(PlanContext ctx, BlockNode block, long a, long b, FromLine input)
    {
        ConvolutionImpulse impulse = ImpulseOf(block);
        IStreamingEffect twin = MakeConvolution(block);
        int latency = twin.LatencyFrames;
        long start = 0;
        if (!impulse.Passes && latency > 0)
        {
            long wetFrom = Math.Max(0, a - impulse.Predelay);   // the first wet frame the blend reads
            start = Math.Max(0, (wetFrom / impulse.Block) - 1) * impulse.Block;
            if (start > 0 && ctx.Adaptive is null) shared.Stats.AddConvolutionWarmup();
        }

        short[][] heard = Range(ctx, input.Block, start, b + latency);
        int count = (int)(b + latency - start);
        int[] buffer = new int[2 * count];
        for (int f = 0; f < count; f++)
        {
            buffer[2 * f] = heard[0][f];
            buffer[(2 * f) + 1] = heard[1][f];
        }

        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int at = 0; at < count; at += 377)
        {
            ctx.Check();
            int n = Math.Min(377, count - at);
            twin.Process(buffer.AsSpan(2 * at, 2 * n), n, start + at);
        }

        AddEffectCost(ctx, count, System.Diagnostics.Stopwatch.GetElapsedTime(t0));
        int skip = (int)(a - start) + latency;
        return [[.. Enumerable.Range(0, (int)(b - a)).Select(f => (short)buffer[2 * (skip + f)])],
            [.. Enumerable.Range(0, (int)(b - a)).Select(f => (short)buffer[(2 * (skip + f)) + 1])]];
    }
}
