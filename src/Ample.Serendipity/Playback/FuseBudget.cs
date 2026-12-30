using System.Globalization;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>How close a strategy of a live block is to the build (W4).</summary>
public enum FuseAccuracy
{
    /// <summary>The build's samples (an exact twin).</summary>
    Exact,

    /// <summary>Close to the build, not equal to it (shown as APPROX, logged).</summary>
    Approximate,

    /// <summary>The block plays from its take (the blocks before it too).</summary>
    Take,
}

/// <summary>One way a live block can take part (W4): its accuracy, its look-ahead and the value its twin is made with instead of the written one.</summary>
/// <param name="Name">What it is, for the log.</param>
/// <param name="Accuracy">How close it is to the build.</param>
/// <param name="LatencyFrames">Its look-ahead in frames.</param>
/// <param name="Value">The parameter it changes (a limiter's look-ahead), or null.</param>
public sealed record FuseStrategy(string Name, FuseAccuracy Accuracy, int LatencyFrames, (string Name, string Value)? Value = null)
{
    /// <summary>Gets the last strategy of every block: its take.</summary>
    public static FuseStrategy Take { get; } = new("its take", FuseAccuracy.Take, 0);
}

/// <summary>The plan that fits the look-ahead limit, why blocks were stepped down, and the look-ahead of the whole tree that is left.</summary>
/// <param name="Plan">The plan.</param>
/// <param name="Reasons">One line per block that was stepped down, in the order it happened.</param>
/// <param name="Frames">The look-ahead of the tree, in frames.</param>
/// <param name="DeviceOver">When the device's own latency alone takes the whole limit (Z37, R3): what the log and the status say; else null.</param>
public sealed record FuseFit(FusePlan Plan, IReadOnlyList<string> Reasons, long Frames, string? DeviceOver = null);

/// <summary>
/// The look-ahead over the whole live tree and the budget that keeps it under the limit (W4, W6, W8). Pure: tested without audio.
/// <para>The look-ahead of a tree is its longest path: the sum of its own live blocks plus the largest of the trees under it (the inputs of a live sum or
/// a send, the keys), recursively. The deepest take is read that far ahead, so a look-ahead inside a mixer input counts as one on the main chain.</para>
/// <para>While the tree is over the limit, the worst path is followed down (the branch with the most look-ahead; ties: inputs before keys, by name) and
/// the block on it nearest a source with a look-ahead steps down one strategy: to a cheaper approximation when it has one and the policy allows it, else
/// it and the blocks before it play from their take. The other paths stay live, what the person changes (near the target) stays live, and the result is
/// the same every time. It is planned before anything is built.</para>
/// </summary>
public static class FuseBudget
{
    /// <summary>The limit the effects' look-ahead has (Z37): the Fuse limit minus the device's own buffer, and what to say when the device alone takes it.</summary>
    /// <param name="maxMs">The limit of the Fuse settings.</param>
    /// <param name="deviceMs">The device's own latency.</param>
    /// <param name="rate">The device rate.</param>
    /// <returns>The limit in frames, and the reason when the device alone is at or over the limit (null otherwise).</returns>
    public static (long Frames, string? DeviceOver) Limit(double maxMs, double deviceMs, int rate)
    {
        double device = double.IsFinite(deviceMs) ? Math.Max(0, deviceMs) : 0;
        double left = Math.Max(0, maxMs - device);
        string? over = device > 0 && device >= maxMs
            ? $"the device alone has {Ms(device)} ms of latency, the whole {Ms(maxMs)} ms limit of the Fuse settings"
            : null;
        return ((long)(left * Math.Max(0, rate) / 1000), over);
    }

    /// <summary>The strategies of a live block of a plan, from the most accurate to its take (W4).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="plan">The plan the block is live in (its keys and approximations).</param>
    /// <param name="block">The block.</param>
    /// <param name="rate">The device rate.</param>
    /// <param name="policy">Which blocks may run as an approximation; null allows all.</param>
    /// <returns>At least the take.</returns>
    public static IReadOnlyList<FuseStrategy> Strategies(
        AmpleDocument doc, SpecData spec, FusePlan plan, string block, int rate, FusePolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(plan);
        policy ??= FusePolicy.Default;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return [FuseStrategy.Take];
        Func<string, string> values = FusePlan.Reader(node, spec, null, AmpleVersions.Of(doc));
        StreamTiming timing = FusePlan.From(FusePlan.TimingOf(doc, rate), node, doc, spec);
        if (StreamingEffects.Measured(node.Type))
        {
            // the look-ahead before it is made: a denoise's frame, a convolution's longest block (its file may be shorter); the rest has none
            int ahead = StreamingEffects.MeasuredLatency(node.Type, values, timing.SongRate);
            List<FuseStrategy> measured = [new FuseStrategy("exact, with what it needs measured on its input", FuseAccuracy.Exact, ahead)];
            if (node.Type == "convolution" && ahead > StreamingEffects.DefaultPartition && policy.Allows(block))
            {
                // Z98: the partitioned convolution, the same response cut in short pieces, a look-ahead of one partition
                string size = StreamingEffects.DefaultPartition.ToString(CultureInfo.InvariantCulture);
                measured.Add(new FuseStrategy(
                    "a partitioned convolution", FuseAccuracy.Approximate, StreamingEffects.DefaultPartition, (StreamingEffects.ConvolutionPartition, size)));
            }

            measured.Add(FuseStrategy.Take);
            return measured;
        }

        bool keyed = plan.Keys?.ContainsKey(block) == true;
        bool near = plan.Approximate?.Contains(block) == true;
        IStreamingEffect? twin = StreamingEffects.Create(
            node.Type, values, rate, 2, timing: timing, keyed: keyed, approximate: near, output: plan.OutputOf(block), sections: plan.SectionsOf(block),
            host: policy.HostFor(node));
        twin ??= near && policy.Pulse ? StreamingEffects.PulseApproximation(node.Type, values, rate, 2, timing) : null;   // Pulse: its window counts too
        int latency = twin?.LatencyFrames ?? 0;
        (twin as IDisposable)?.Dispose();   // made only to measure: a twin with a thread of its own (a plugin effect) must not outlive the question
        string name = near ? "an approximation" : "its exact twin";
        List<FuseStrategy> list = [new(name, near ? FuseAccuracy.Approximate : FuseAccuracy.Exact, latency)];
        if (!near && node.Type == "limiter" && latency > 1 && policy.Allows(block))
        {
            // the limiter with the shortest look-ahead the engine allows (1 ms): the same ceiling, the peaks caught a little later
            Func<string, string> shorter = Override(values, ("lookahead", "1"));
            if (StreamingEffects.Create("limiter", shorter, rate, 2, timing: timing) is { } quick && quick.LatencyFrames < latency)
            {
                list.Add(new FuseStrategy("a 1 ms look-ahead", FuseAccuracy.Approximate, quick.LatencyFrames, ("lookahead", "1")));
            }
        }

        list.Add(FuseStrategy.Take);
        return list;
    }

    /// <summary>
    /// Whether a branch under a plan (a mixer or send input, a key) is rendered ahead on the workers (W10: a ring) when the tree has workers: one with live
    /// blocks or a live sum, the same rule as <see cref="FuseBranch.Heavy"/> for a built chain. Its look-ahead is then the worker's warm-up, never a
    /// wait of the audio thread, so the limit does not count it (Z84, owner 2026-11-27). A bare tracker is on a ring too; it has no look-ahead, so it does not matter here.
    /// </summary>
    /// <param name="branch">The plan of the branch.</param>
    /// <returns>True when it is a ring on the workers.</returns>
    public static bool OnWorker(FusePlan branch) => branch is not null && (branch.Live.Count > 0 || branch.Inputs is { Count: > 0 });

    /// <summary>The look-ahead of the whole tree of a plan, in frames (W6): its own live blocks plus its slowest branch, recursively.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="latency">The look-ahead of a live block of a plan.</param>
    /// <param name="workers">Whether the tree renders its heavy branches on workers: those then count 0 (<see cref="OnWorker"/>, Z84).</param>
    /// <returns>The frames.</returns>
    public static long Frames(FusePlan plan, Func<FusePlan, string, int> latency, bool workers = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(latency);
        long own = 0;
        foreach (string live in plan.Live) own += latency(plan, live);
        long below = 0;
        foreach ((_, _, FusePlan child) in Children(plan))
        {
            if (!(workers && OnWorker(child))) below = Math.Max(below, Frames(child, latency, workers));
        }

        return own + below;
    }

    /// <summary>Steps blocks down until the tree's look-ahead fits the limit (W8): see the class.</summary>
    /// <param name="plan">The plan as <see cref="FusePlan.For"/> made it.</param>
    /// <param name="strategies">The strategies of a live block of a plan (<see cref="Strategies"/>).</param>
    /// <param name="limitFrames">The limit, in frames.</param>
    /// <param name="rate">The rate (for the milliseconds in the reasons).</param>
    /// <param name="why">Why the tree is over, when it is not its own look-ahead (the device alone over the limit); null for the usual reason.</param>
    /// <param name="workers">Whether the tree renders its heavy branches on workers (Z84: their look-ahead does not count against the limit).</param>
    /// <returns>The plan that fits, with the reasons.</returns>
    public static FuseFit Fit(
        FusePlan plan, Func<FusePlan, string, IReadOnlyList<FuseStrategy>> strategies, long limitFrames, int rate, string? why = null, bool workers = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(strategies);
        Dictionary<string, IReadOnlyList<FuseStrategy>> known = new(StringComparer.Ordinal);
        Dictionary<string, int> steps = new(StringComparer.Ordinal);
        List<string> reasons = [];
        IReadOnlyList<FuseStrategy> Of(FusePlan p, string block)
        {
            if (!known.TryGetValue(block, out IReadOnlyList<FuseStrategy>? list)) known[block] = list = strategies(p, block);
            return list.Count > 0 ? list : [FuseStrategy.Take];
        }

        FuseStrategy Chosen(FusePlan p, string block)
        {
            IReadOnlyList<FuseStrategy> list = Of(p, block);
            return list[Math.Min(steps.GetValueOrDefault(block), list.Count - 1)];
        }

        int Latency(FusePlan p, string block) => Chosen(p, block).LatencyFrames;
        string FramesMs(long frames) => rate > 0 ? Ms(frames * 1000.0 / rate) : frames + " frames";

        // the block nearest the source with a look-ahead on the worst path steps down one strategy; null when nothing on the path can
        FusePlan? StepDown(FusePlan p, long total)
        {
            (string Kind, string Name, FusePlan Child)? worst = null;
            long most = 0;
            foreach ((string kind, string name, FusePlan child) in Children(p))
            {
                if (workers && OnWorker(child)) continue;   // Z84: rendered ahead on a worker, its look-ahead is not the audio thread's
                long f = Frames(child, Latency, workers);
                if (f > most)
                {
                    most = f;
                    worst = (kind, name, child);
                }
            }

            if (worst is { } w && StepDown(w.Child, total) is { } stepped) return Replace(p, w.Kind, w.Name, stepped);
            for (int i = 0; i < p.Live.Count; i++)
            {
                string block = p.Live[i];
                IReadOnlyList<FuseStrategy> list = Of(p, block);
                int now = Math.Min(steps.GetValueOrDefault(block), list.Count - 1);
                if (list[now].LatencyFrames <= 0) continue;
                string over = why
                    ?? $"the live tree needs {FramesMs(total)} ms of look-ahead, more than the {FramesMs(limitFrames)} ms the Fuse settings leave";
                for (int j = now + 1; j < list.Count; j++)
                {
                    if (list[j].Accuracy == FuseAccuracy.Take || list[j].LatencyFrames >= list[now].LatencyFrames) continue;
                    steps[block] = j;
                    reasons.Add($"{block} runs with {list[j].Name}, an approximation: {over}.");
                    return p;
                }

                string reason = $"{block} and the blocks before it play from their take: {over}.";
                reasons.Add(reason);
                return CutAt(p, i + 1, reason);
            }

            return null;
        }

        FusePlan current = plan;
        for (int guard = 0; guard < 10_000; guard++)
        {
            long total = Frames(current, Latency, workers);
            if (total <= Math.Max(0, limitFrames) || StepDown(current, total) is not { } next) break;
            current = next;
        }

        current = WithSteps(current, (p, b) => steps.GetValueOrDefault(b) > 0 ? Chosen(p, b).Value : null);
        return new FuseFit(current, reasons, Frames(current, Latency, workers), why);
    }

    /// <summary>
    /// The plan with its lowest <paramref name="count"/> live blocks playing from the take of the last of them (W8). The blocks that stay live keep their
    /// strategy (Z70: an approximation stays one, a stepped value stays), their keys stay; the inputs of a sum go, as the source is no longer the sum.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="count">How many live blocks from the bottom.</param>
    /// <param name="reason">Why.</param>
    /// <returns>The plan.</returns>
    public static FusePlan CutAt(FusePlan plan, int count, string reason)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (count <= 0) return plan;
        if (count >= plan.Live.Count) return new FusePlan(plan.Target, plan.Target, [], reason);
        List<string> live = [.. plan.Live.Skip(count)];
        Dictionary<string, FusePlan> keys = (plan.Keys ?? new Dictionary<string, FusePlan>())
            .Where(k => live.Contains(k.Key))
            .ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);
        Dictionary<string, (string, string)>? stepped = plan.Stepped?
            .Where(k => live.Contains(k.Key))
            .ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);
        List<string>? near = plan.Approximate is { } a ? [.. a.Where(live.Contains)] : null;
        // Z87: the new source is read at the output its block above read (a splitter's left plays that take)
        Dictionary<string, string>? reads = plan.Reads?.Where(k => live.Contains(k.Key)).ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);
        return new FusePlan(
            plan.Target, plan.Live[count - 1], live, reason, keys, SourceOutput: plan.OutputOf(plan.Live[count - 1]), Approximate: near,
            Stepped: stepped is { Count: > 0 } ? stepped : null, Reads: reads is { Count: > 0 } ? reads : null);
    }

    /// <summary>
    /// Whether two plans play the same tree (R3: the plan that plays and the plan of an edit): the same source and live blocks, the same approximations and
    /// stepped values, and the same shape in every input and key. When they do, an edit changes the chain live; when not, the tree is made again.
    /// </summary>
    /// <param name="a">One plan.</param>
    /// <param name="b">The other.</param>
    /// <returns>True when they are the same tree.</returns>
    public static bool SameShape(FusePlan? a, FusePlan? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Cut != b.Cut || a.Timed != b.Timed || a.Source != b.Source || a.SourceOutput != b.SourceOutput
            || a.PlaysOwn != b.PlaysOwn || a.NotesFrom != b.NotesFrom || a.KeyFrom != b.KeyFrom) return false;
        if (!a.Live.SequenceEqual(b.Live, StringComparer.Ordinal)) return false;
        if (!SameSet(a.Approximate, b.Approximate)) return false;
        IEnumerable<string> Steps(FusePlan p) =>
            (p.Stepped ?? new Dictionary<string, (string, string)>()).Select(s => s.Key + "=" + s.Value.Name + ":" + s.Value.Value);
        IEnumerable<string> Reads(FusePlan p) => (p.Reads ?? new Dictionary<string, string>()).Select(r => r.Key + ">" + r.Value);
        return SameSet([.. Steps(a)], [.. Steps(b)]) && SameSet([.. Reads(a)], [.. Reads(b)]) && SameMap(a.Inputs, b.Inputs) && SameMap(a.Keys, b.Keys);
    }

    /// <summary>The parameter reader of a live block with the value of the strategy the budget chose for it (W4), when it was stepped down.</summary>
    /// <param name="plan">The plan the block is live in.</param>
    /// <param name="block">The block.</param>
    /// <param name="values">Its written values.</param>
    /// <returns>The reader.</returns>
    public static Func<string, string> ReaderOf(FusePlan plan, string block, Func<string, string> values) =>
        plan?.Stepped is { } stepped && stepped.TryGetValue(block, out (string Name, string Value) v) ? Override(values, v) : values;

    private static string Ms(double ms) => Math.Round(Math.Max(0, ms)).ToString("0", CultureInfo.InvariantCulture);

    private static bool SameSet(IReadOnlyList<string>? a, IReadOnlyList<string>? b) =>
        new HashSet<string>(a ?? [], StringComparer.Ordinal).SetEquals(b ?? []);

    private static bool SameMap(IReadOnlyDictionary<string, FusePlan>? a, IReadOnlyDictionary<string, FusePlan>? b)
    {
        int count = a?.Count ?? 0;
        if (count != (b?.Count ?? 0)) return false;
        if (count == 0) return true;
        foreach ((string name, FusePlan p) in a!)
        {
            if (!b!.TryGetValue(name, out FusePlan? q) || !SameShape(p, q)) return false;
        }

        return true;
    }

    private static Func<string, string> Override(Func<string, string> values, (string Name, string Value) v) => n => n == v.Name ? v.Value : values(n);

    // the trees under a plan in a fixed order: the inputs of a sum, then the keys, each by name
    private static IEnumerable<(string Kind, string Name, FusePlan Child)> Children(FusePlan plan)
    {
        foreach (KeyValuePair<string, FusePlan> i in (plan.Inputs ?? new Dictionary<string, FusePlan>()).OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            yield return ("input", i.Key, i.Value);
        }

        foreach (KeyValuePair<string, FusePlan> k in (plan.Keys ?? new Dictionary<string, FusePlan>()).OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            yield return ("key", k.Key, k.Value);
        }
    }

    private static FusePlan Replace(FusePlan plan, string kind, string name, FusePlan child)
    {
        IReadOnlyDictionary<string, FusePlan> was = (kind == "input" ? plan.Inputs : plan.Keys) ?? new Dictionary<string, FusePlan>();
        Dictionary<string, FusePlan> map = new(was, StringComparer.Ordinal) { [name] = child };
        return kind == "input" ? plan with { Inputs = map } : plan with { Keys = map };
    }

    // every block the budget stepped to an approximation: its value in Stepped and its name in Approximate, through the whole tree; Z70: the
    // approximations the planner chose stay
    private static FusePlan WithSteps(FusePlan plan, Func<FusePlan, string, (string Name, string Value)?> value)
    {
        Dictionary<string, (string, string)> stepped = new(plan.Stepped ?? new Dictionary<string, (string, string)>(), StringComparer.Ordinal);
        foreach (string live in plan.Live)
        {
            if (value(plan, live) is { } v) stepped[live] = v;
        }

        Dictionary<string, FusePlan>? inputs = plan.Inputs?.ToDictionary(k => k.Key, k => WithSteps(k.Value, value), StringComparer.Ordinal);
        Dictionary<string, FusePlan>? keys = plan.Keys?.ToDictionary(k => k.Key, k => WithSteps(k.Value, value), StringComparer.Ordinal);
        List<string>? near = stepped.Count == 0 ? plan.Approximate?.ToList() : [.. (plan.Approximate ?? []).Union(stepped.Keys, StringComparer.Ordinal)];
        return plan with { Inputs = inputs, Keys = keys, Stepped = stepped.Count > 0 ? stepped : null, Approximate = near };
    }
}
