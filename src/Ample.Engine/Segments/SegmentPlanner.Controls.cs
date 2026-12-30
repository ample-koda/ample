using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// An effect whose parameter reads a control (<c>cutoff 150 Hz + 2600 * sweep.level</c>, a curve, a follow). Build gives the renderer that parameter as the points of the
/// control worked out over the effect's span (<see cref="ControlBinding.Resolve"/>, a point per millisecond); the planner does the same from the controls' takes it is given
/// (<see cref="Controls"/>), plays the effect's twin with those points, and keys a bar with the points that bar can read.
/// </summary>
internal sealed partial class SegmentPlanner
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> NoPoints = new Dictionary<string, IReadOnlyList<(long Sample, int Value)>>();

    /// <summary>
    /// Gets the content of the controls the song's effects read, by the name Build gives them (<c>~block.output</c>): the take of a curve, follow or map block, as
    /// <see cref="ControlCurve.Encode"/> writes it. A control that is not in it is refused with its name, not read as silence.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]>? Controls { get; init; }

    /// <summary>
    /// Gets whether a follow that is not in <see cref="Controls"/> is measured when it is needed (and estimated by a quick start until then). Off: it is refused, as any
    /// control the planner is not given.
    /// </summary>
    public bool MeasureMissingFollows { get; init; }

    // the block as Build's renderer gets it: a parameter that reads a control is `ctl:name`; a summing block is refused where its shape is checked (RefuseMixShape)
    // and a value with a prefixed unit (1 kHz for Hz) is written in the declared unit first, as Build does before a renderer reads it
    private BlockNode Controlled(BlockNode block)
    {
        if (IsSumming(block)) return block;
        // a control that is connected to a value (from sweep.level -> gain) stands in no text: without this the block would play the value it has, and the control would do nothing
        foreach (ControlLines.Line connected in ControlLines.Of(block, spec).Where(l => block.ControlRefs.All(r => r.Parameter != l.Parameter)))
            throw new NotSupportedException($"{block.Name}: the planner takes no control that is connected to a value ({connected.Parameter})");
        if (block.ControlRefs.Count > 0) return ResolveControls(block).Block;
        return shared.UnitBlocks.GetOrCompute(block.Name, () => spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) ? UnitValues.Normalize(block, template.Sections) : block);
    }

    private (BlockNode Block, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> Points) ResolveControls(BlockNode block)
    {
        // a quick start does not wait for a follow that listens to the whole song: its controls are estimated and stay in the run, never in what the exact side shares
        if (estimating is { } run && block.ControlRefs.Any(c => NotYetMeasured(c) && !TakesKeptFollow(c.Block))) return run.Controlled.GetOrAdd(block.Name, _ => ResolveControlsFresh(block));
        return shared.Controlled.GetOrCompute(block.Name, () => ResolveControlsFresh(block));
    }

    private bool NotYetMeasured(ControlRef reference) =>
        MeasureMissingFollows && (Controls is null || !Controls.ContainsKey("~" + reference.Block + "." + reference.Output)) && IsFollow(reference.Block) && !shared.FollowTakes.Has(reference.Block);

    private bool IsFollow(string name) => doc.Blocks.Any(b => b.Name == name && b.Type == "follow" && !b.Skipped);

    private (BlockNode Block, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> Points) ResolveControlsFresh(BlockNode block)
    {
        // not yet: only an effect that plays its one input with its twin; an instrument's twin, the master, a reverse and a vocoder read no control points
        if (StreamingInstruments.Types.Contains(block.Type) || block.Type is "master" or "reverse" or "vocoder" || !spec.Templates.TryGetValue(block.Type, out TemplateSpec? template))
            throw new NotSupportedException($"{block.Name}: the planner takes no control on a {block.Type} yet (only an effect that plays its input through its twin)");
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        foreach (ControlRef reference in block.ControlRefs)
        {
            string name = "~" + reference.Block + "." + reference.Output;
            byte[]? content = null;
            if (Controls?.TryGetValue(name, out content) != true && MeasureMissingFollows && IsFollow(reference.Block))
            {
                // a follow the caller did not give: estimated by a quick start, else measured now (or waited for, when it is being measured)
                content = estimating is { } run && !shared.FollowTakes.Has(reference.Block) && !TakesKeptFollow(reference.Block)
                    ? EstimateFollow(run, reference.Block, reference.Output) : FollowControl(reference.Block, reference.Output);
            }

            if (content is null || !ControlCurve.IsControl(content))
                throw new NotSupportedException($"{block.Name}: the control {reference.Block}.{reference.Output} has no content for the planner (it is given the controls' takes, none here)");
            inputs[name] = content;
        }

        // the span Build resolves over: the song for an effect after a mixer, else the block's own bars (BlockTiming.Bars: its placement, its `bars`, or the bars of what feeds it).
        // Build may also ask the renderers what a block without either lasts (a playlist, a file); the planner does not, so a chain that depends on that is refused
        bool arranged = BlockTiming.IsArranged(block, doc, []);
        if (!arranged && !BarsAreDeclared(block))
            throw new NotSupportedException($"{block.Name}: a control on an effect whose bars come from an input with no placement or bars of its own is not in the planner yet");
        int bars = ControlSpan.Bars(block, doc, songBars);
        BlockNode normalized = UnitValues.Normalize(block, template.Sections);   // as Build, before the controls are worked out
        (BlockNode resolved, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> points) = ControlBinding.Resolve(normalized, template, inputs, Rate, Bar, 1, bars);
        return (resolved, points);
    }

    // whether BlockTiming.Bars answers from a placement or a `bars` value on the way up the chain, and never from what a renderer says a block lasts
    private bool BarsAreDeclared(BlockNode block)
    {
        HashSet<string> seen = [];
        for (BlockNode? at = block; at is not null && seen.Add(at.Name);)
        {
            if (at.Parts.Count > 0 || at.Parameters.Any(p => p.Name == "bars")) return true;
            // a source, or a block of another kind, may be asked what it lasts
            if (at.AutoBars is not null || !spec.Templates.TryGetValue(at.Type, out TemplateSpec? template)) return false;
            if (!template.Inputs.Any(p => p.Name is "in" or "render_in")) return false;
            string? up = at.Froms.Where(f => !f.Disabled).FirstOrDefault(f => f.Input is "in" or "render_in" or "notes")?.Block;
            at = doc.Blocks.FirstOrDefault(b => b.Name == up);
        }

        return false;
    }

    // a twin asked only what kind it is (does it keep a state, how much does it delay): its controls' values do not matter, so a follow that is not measured yet is
    // taken as silence instead of being measured for it (that is a whole input's render); nothing of this is kept where a value is read
    private IStreamingEffect? ShapeTwin(BlockNode block)
    {
        if (!block.ControlRefs.Any(NotYetMeasured)) return Twin(block);
        AdaptiveRun? outer = estimating;
        estimating = new AdaptiveRun(0, 1);   // From = Limit = 0: an estimate over nothing, which renders nothing
        try
        {
            return Twin(block);
        }
        finally
        {
            estimating = outer;
        }
    }

    // the twin of an effect, made with its controls bound (the twin copies the points when it is made), for the output its readers read and the channels of its
    // input (SegmentPlanner.Channels.cs)
    private IStreamingEffect? Twin(BlockNode block, bool keyed = false, PlanContext? ctx = null)
    {
        RefusePlay(block);
        if (IsMeasuredEffect(block)) return MeasuredTwin(block, ctx);   // a normalize's gain and a denoise's floor come from its whole input (SegmentPlanner.Measured.cs)

        // a talkbox with level matched: its voice gets the level of the whole modulator, measured once on the modulator's take (exact, as Build)
        if (block.Type == "talkbox" && keyed && TalkBoxMatched(block) && KeyOf(block) is { } voice)
        {
            float? gain = shared.TalkBoxGains.GetOrCompute(block.Name, () => TalkBoxGain(voice));
            return StreamingEffects.TalkBoxMeasured(Text(block), Rate, 2, gain, Timing(1, songBars, block));
        }

        bool monoInput = TwinInputMono(block);
        string? output = OutputOf(block.Name);
        using IDisposable scope = ControlBinding.Use(block.ControlRefs.Count == 0 || IsSumming(block) ? NoPoints : ResolveControls(block).Points);
        EffectSections? sections = SectionsOf(block);
        EffectHost? host = ProjectRoot.Length > 0 ? new EffectHost(ProjectRoot, block) : null;   // no folder: a plugin effect plays its take
        return StreamingEffects.Create(block.Type, Text(block), Rate, 2, monoInput, Timing(1, songBars, block), keyed, output: output, sections: sections, host: host);
    }

    /// <summary>The twin <see cref="Twin"/> makes for a block (a test asks whether there is one).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The twin, or null.</returns>
    internal IStreamingEffect? EffectTwinOf(BlockNode block) => Twin(block);

    private bool TalkBoxMatched(BlockNode block) => (Text(block)("level") ?? string.Empty).Trim().Trim('"') != "raw";

    // the gain of TalkBox.MatchVoice over the voice the build makes from the whole take of the modulator (TalkBoxRenderer)
    private float? TalkBoxGain(FromLine voice)
    {
        long length = Length(voice.Block);
        short[][] heard = Range(new PlanContext(), voice.Block, 0, length);
        float[] mono = new float[length];
        for (long i = 0; i < length; i++) mono[i] = (float)(VocoderRenderer.VoiceOf(heard[0][i], heard[1][i], true) / 32768.0);
        return TalkBox.MatchGain(mono, Rate);
    }

    /// <summary>What the whole of a block's controls is: every point of every parameter that reads one (a state is valid for it, so a changed control moves it).</summary>
    private string ControlIdentity(BlockNode block)
    {
        if (block.ControlRefs.Count == 0 || IsSumming(block)) return string.Empty;
        return shared.ControlIdentities.GetOrCompute(block.Name, () =>
        {
            StringBuilder sb = new();
            foreach ((string name, IReadOnlyList<(long Sample, int Value)> points) in ResolveControls(block).Points.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                sb.Append('\n').Append(name).Append('=').Append(PointsHash(points, 0, points.Count - 1));
            }

            return sb.ToString();
        });
    }

    /// <summary>
    /// What the block's controls say over the frames [lo, hi) of its take: the points inside and the one before and after (the value between two points is a straight line),
    /// so a bar's key moves only when a control moves where that bar reads it.
    /// </summary>
    private string ControlWindow(BlockNode block, long lo, long hi)
    {
        if (block.ControlRefs.Count == 0 || IsSumming(block)) return string.Empty;
        StringBuilder sb = new();
        foreach ((string name, IReadOnlyList<(long Sample, int Value)> points) in ResolveControls(block).Points.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (points.Count == 0) continue;
            int first = Math.Max(0, After(points, lo) - 1);   // the last point at or before lo
            int end = Math.Min(points.Count - 1, Math.Max(first, After(points, hi - 1)));   // the first point at or after hi
            sb.Append('\n').Append(name).Append('=').Append(PointsHash(points, first, end));
        }

        return sb.ToString();
    }

    // the index of the first point whose sample is greater than the given one (the points are in order of sample)
    private static int After(IReadOnlyList<(long Sample, int Value)> points, long sample)
    {
        int low = 0, high = points.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (points[mid].Sample <= sample) low = mid + 1;
            else high = mid;
        }

        return low;
    }

    private static string PointsHash(IReadOnlyList<(long Sample, int Value)> points, int first, int last)
    {
        StringBuilder sb = new();
        for (int i = first; i <= last && i < points.Count; i++)
        {
            sb.Append(points[i].Sample.ToString(CultureInfo.InvariantCulture)).Append(':').Append(points[i].Value.ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        return Hash(sb.ToString());
    }
}
