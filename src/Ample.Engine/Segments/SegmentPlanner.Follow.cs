using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The follow block (T6): its output is a control, not sound, and it is a measurement of the WHOLE input (the loudest moment of the input is the reference of
/// <c>normalize</c>, and <c>auto</c> settings look at the whole recording), so it has no local form. The planner reads the input's whole take once, works the control out with
/// the engine's own function (<see cref="ControlBlocks.FollowLevels"/>, the function Build's renderer calls) and keeps the encoded takes (<c>level</c> and <c>gate</c>) as
/// the content a control reader gets (<c>~name.level</c>). What reads a follow is keyed by the control's points over the bar (the effect-automation step), and a follow's own
/// identity is its values and the chain identity of the input over its whole length, so a change anywhere in the input changes the control.
/// </summary>
internal sealed partial class SegmentPlanner
{
    /// <summary>Gets how many follow takes were worked out (the input read in full and measured).</summary>
    public int FollowRuns => shared.Stats.FollowRuns;

    /// <summary>The identity of a follow's control: its type, values and the whole input it listens to.</summary>
    /// <param name="name">The follow block.</param>
    /// <returns>The key.</returns>
    public string FollowKey(string name)
    {
        BlockNode block = Block(name);
        return Hash(ChainIdentity(name) + "|len=" + Length(FollowInput(block).Block) + "|rate=" + Rate);
    }

    private static FromLine FollowInput(BlockNode block)
    {
        if (block.Type != "follow") throw new NotSupportedException($"{block.Name}: not a follow block");
        FromLine[] audio = [.. block.Froms.Where(f => !f.Disabled)];
        if (audio.Length != 1 || audio[0].Input is not ("audio" or "in")) throw new NotSupportedException($"{block.Name}: a follow listens to exactly one audio input");
        if (block.Parts.Count > 0 || block.ControlRefs.Count > 0) throw new NotSupportedException($"{block.Name}: the planner takes no placement or control on a follow");
        return audio[0];
    }

    /// <summary>The content of a follow's output as <see cref="ControlCurve.Encode"/> writes it, bit for bit what Build's follow block makes.</summary>
    /// <param name="name">The follow block.</param>
    /// <param name="output">"level" or "gate".</param>
    /// <returns>The encoded control.</returns>
    public byte[] FollowControl(string name, string output) => FollowControl(new PlanContext(), name, output);

    private byte[] FollowControl(PlanContext ctx, string name, string output)
    {
        if (output is not ("level" or "gate")) throw new NotSupportedException($"{name}: a follow has the outputs level and gate, not '{output}'");
        // one thread measures the whole input; the others wait for it (and look at their own obsolete while they wait), and a measure that was cancelled is made again
        (byte[] Level, byte[] Gate) known = shared.FollowTakes.GetOrCompute(name, () =>
        {
            BlockNode block = Block(name);
            // a placed follow whose input starts at another bar is moved by Build: refused here, not measured over the wrong bars
            _ = EffectShift(block);
            FromLine input = FollowInput(block);
            // the measurement reads the input's whole take: one made earlier for the same input chain and values is on disk
            string kept = Disk is null ? string.Empty : FollowKey(name);
            if (Disk is not null && KeptControl(kept, "level") is { } level && KeptControl(kept, "gate") is { } held) return (level, held);
            long length = Length(input.Block);
            short[][] heard = Range(ctx, input.Block, 0, length);   // the input's whole take: what normalize measures against
            int[] mono = new int[length];
            for (int i = 0; i < mono.Length; i++) mono[i] = (heard[0][i] + heard[1][i]) / 2;   // as Build's ChannelAudio mix of the take
            BlockNode normalized = spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) ? UnitValues.Normalize(block, template.Sections) : block;
            Func<string, string> text = Text(normalized);
            int count = (int)((length * ControlCurve.Rate / Rate) + 1);
            int[] values, gate;
            if (text("enabled") == "off")
            {
                (values, gate) = (new int[count], new int[count]);
            }
            else
            {
                double[]? thresholdCurve = CurveReader.PerSample(text("threshold"), Bar, Rate, 1, mono.Length, 1, 100);   // curves step 8: the take starts at bar 1
                (values, gate, _, _, _, _, _) = ControlBlocks.FollowLevels(text, mono, Rate, count, ctx.Token, thresholdCurve);
            }

            string? unit = ControlTypes.UnitOfBlock(block);
            shared.Stats.AddFollowRun();
            (byte[] Level, byte[] Gate) made = (new ControlCurve(1, unit, values).Encode(), new ControlCurve(1, null, gate).Encode());
            if (Disk is not null)
            {
                KeepControl(kept, "level", made.Level);
                KeepControl(kept, "gate", made.Gate);
            }

            return made;
        }, ctx.Check);

        return output == "level" ? known.Level : known.Gate;
    }

    // a control take in the checkpoint store: its length and bytes as a state (checked against its hash when read), found by the follow's key
    private byte[]? KeptControl(string key, string output)
    {
        if (Disk!.TryTransition(DiskScope, key, "follow-" + output) is not { } hash || !Disk.TryLoadState(hash, out long[] packed)) return null;
        if (packed.Length == 0 || packed[0] < 0 || packed[0] > 8L * (packed.Length - 1)) return null;
        byte[] content = new byte[packed[0]];
        Buffer.BlockCopy(packed, 8, content, 0, content.Length);
        return ControlCurve.IsControl(content) ? content : null;
    }

    private void KeepControl(string key, string output, byte[] content)
    {
        long[] packed = new long[1 + ((content.Length + 7) / 8)];
        packed[0] = content.Length;
        Buffer.BlockCopy(content, 0, packed, 8, content.Length);
        string hash = StateLedger.HashOf(packed);
        Disk!.StoreState(hash, packed);
        Disk.RecordTransition(DiskScope, key, "follow-" + output, hash);
        Disk.Flush(DiskScope, key);
    }

    /// <summary>
    /// Measures every follow block of the song, several at a time (they do not read each other's result through the planner's exact tables twice: each is worked out once).
    /// Call it from a background thread when the song opens; a request that needs one waits for it.
    /// </summary>
    /// <param name="cancel">Stops between blocks.</param>
    public void MeasureFollows(CancellationToken cancel) => MeasureFollows(false, cancel);

    /// <summary>The same; with <paramref name="cheapOnly"/> only the follows that listen straight to an instrument (no chain of effects to render under them).</summary>
    /// <param name="cheapOnly">Only the cheap ones.</param>
    /// <param name="cancel">Stops between blocks.</param>
    public void MeasureFollows(bool cheapOnly, CancellationToken cancel)
    {
        List<BlockNode> follows = [.. doc.Blocks.Where(b => b.Type == "follow" && !b.Skipped && (!cheapOnly || IsInstrument(FollowInput(b).Block)))];
        Parallel.ForEach(follows, new ParallelOptions { CancellationToken = cancel }, follow =>
        {
            try
            {
                // measured by a planner of its own with no segment store and no ledger: a follow reads its input once, from end to end, and keeping that sound costs
                // far more here than it saves (seven follows of Transcendence: 0.6 s so, about 5 s through the store)
                _ = shared.FollowTakes.GetOrCompute(
                    follow.Name,
                    () =>
                    {
                        SegmentPlanner plain = new(spec, doc, notes, songBars, long.MaxValue / 4, PlannerStart.Sequential) { ProjectRoot = ProjectRoot, Controls = Controls, Disk = Disk };
                        PlanContext ctx = new(token: cancel);
                        return (plain.FollowControl(ctx, follow.Name, "level"), plain.FollowControl(ctx, follow.Name, "gate"));
                    },
                    cancel.ThrowIfCancellationRequested);
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
            {
                // the request that needs it says so
            }
        });
    }

    // a follow's control for a quick start, from the part being played only: the envelope there is the follow's own, the loudest moment it is scaled by is that of the
    // part, not of the whole song (silence outside the part)
    private byte[] EstimateFollow(AdaptiveRun run, string name, string output)
    {
        (byte[] Level, byte[] Gate) made = run.Estimates.GetOrAdd(name, key =>
        {
            BlockNode block = Block(key);
            FromLine input = FollowInput(block);
            long length = Length(input.Block);
            long from = Math.Clamp(run.From, 0, length), to = Math.Clamp(run.Limit, 0, length);
            int count = (int)((length * ControlCurve.Rate / Rate) + 1);
            int[] values = new int[count], gate = new int[count];
            BlockNode normalized = spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) ? UnitValues.Normalize(block, template.Sections) : block;
            Func<string, string> text = Text(normalized);
            if (to > from && text("enabled") != "off")
            {
                short[][] heard = Range(new PlanContext { Adaptive = run }, input.Block, from, to);
                int[] mono = new int[to - from];
                for (int i = 0; i < mono.Length; i++) mono[i] = (heard[0][i] + heard[1][i]) / 2;
                int first = (int)(from * ControlCurve.Rate / Rate), here = Math.Min(count - first, (int)(mono.Length * (long)ControlCurve.Rate / Rate) + 1);
                double[]? thresholdCurve = ThresholdCurve(text("threshold"), Bar, Rate, from, to);
                (int[] level, int[] open, _, _, _, _, _) = ControlBlocks.FollowLevels(text, mono, Rate, here, CancellationToken.None, thresholdCurve);
                Array.Copy(level, 0, values, first, here);
                Array.Copy(open, 0, gate, first, here);
            }

            run.Estimated[name] = true;
            string? unit = ControlTypes.UnitOfBlock(block);
            return (new ControlCurve(1, unit, values).Encode(), new ControlCurve(1, null, gate).Encode());
        });
        return output == "level" ? made.Level : made.Gate;
    }

    /// <summary>A follow's threshold curve over the frames [from, to) of its take (bar 1 at frame 0): the values of those frames of the whole take's curve.</summary>
    /// <param name="text">The threshold text.</param>
    /// <param name="samplesPerBar">Samples in a bar.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last one.</param>
    /// <returns>The values, or null when the threshold is not a curve.</returns>
    internal static double[]? ThresholdCurve(string text, int samplesPerBar, int rate, long from, long to) =>
        CurveReader.PerSampleFrom(text, samplesPerBar, rate, from, checked((int)(to - from)), 1, 100);   // only the frames of the range, never the ones before it

    /// <summary>Every follow block's outputs by the name a control reader asks for (<c>~name.level</c>, <c>~name.gate</c>), for <c>Controls</c> of a planner that plays what reads them.</summary>
    /// <returns>The takes.</returns>
    public Dictionary<string, byte[]> FollowControls()
    {
        Dictionary<string, byte[]> all = new(StringComparer.Ordinal);
        foreach (BlockNode follow in doc.Blocks.Where(b => b.Type == "follow"))
        {
            all["~" + follow.Name + ".level"] = FollowControl(follow.Name, "level");
            all["~" + follow.Name + ".gate"] = FollowControl(follow.Name, "gate");
        }

        return all;
    }
}
