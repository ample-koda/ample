using Ample.Language;

namespace Ample.Engine.Pulse;

/// <summary>What the compile-time facts say about the live twin of an effect block for the values the song gives it.</summary>
/// <param name="Exists">False when <c>StreamingEffects.Create</c> gives no twin for these values.</param>
/// <param name="Exact">True when the twin's samples equal Build's.</param>
/// <param name="LatencyFrames">The look-ahead the twin adds.</param>
/// <param name="MemoryFrames">How long the block remembers its input (the warm-up).</param>
/// <param name="Measured">True when the twin is made from something the host measures first (a normalize's gain, a vocoder's scale): it plays once that analysis exists.</param>
/// <param name="Why">The engine's own reason when there is no twin (<c>StreamingEffects.TakeReason</c> or <c>MeasuredReason</c>), a sentence part after the block name.</param>
public sealed record TwinFact(bool Exists, bool Exact, int LatencyFrames, int MemoryFrames, bool Measured = false, string? Why = null);

/// <summary>The facts the evaluator reads besides the song and the templates (plan 8.3, "compile").</summary>
public interface IPulseFacts
{
    /// <summary>The twin of an effect block, or null when the question does not apply to this block type (instruments, mixers, sources, notes).</summary>
    /// <param name="block">The block.</param>
    /// <param name="blockSpec">Its template.</param>
    /// <returns>The fact.</returns>
    TwinFact? TwinOf(BlockNode block, TemplateSpec blockSpec);

    /// <summary>Whether a block that is made outside the song (AI, speech, a plugin) already has a take that can play as a sample source.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when a take exists.</returns>
    bool HasTake(BlockNode block);

    /// <summary>Whether the analysis a measured twin needs (see <see cref="TwinFact.Measured"/>) is already there, so the twin can play now.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when a valid analysis exists.</returns>
    bool HasAnalysis(BlockNode block);
}

/// <summary>What one block gets under a policy.</summary>
/// <param name="Block">The block name.</param>
/// <param name="Type">The block type.</param>
/// <param name="Policy">The policy that applied to this block (a per-block exact override can differ from the default).</param>
/// <param name="Own">The state of the block itself, with its inputs ignored.</param>
/// <param name="State">The state of the branch that ends at this block: the worst of its own and its inputs'.</param>
/// <param name="Approximate">True when the sound is not Build's (an approximate twin, the previous analysis).</param>
/// <param name="Reason">Why the state is not plainly live, or null.</param>
/// <param name="BlockedBy">The block that decides <see cref="State"/> (this block when it is its own).</param>
/// <param name="DroppedInputs">The inputs left out because their branch is excluded (a mixer lane); the block itself still plays.</param>
/// <param name="LatencyFrames">The latency of a live twin.</param>
public sealed record BlockVerdict(
    string Block, string Type, ExecutionPolicy Policy, BranchState Own, BranchState State, bool Approximate, PulseReason? Reason, string BlockedBy,
    IReadOnlyList<string> DroppedInputs, int LatencyFrames);

/// <summary>The verdicts of a song under one scope.</summary>
public sealed class PulseEvaluation
{
    private readonly Dictionary<string, BlockVerdict> byName;

    internal PulseEvaluation(IReadOnlyList<BlockVerdict> blocks, IReadOnlyList<string> listeningPoints, Dictionary<string, List<string>> upstream)
    {
        Blocks = blocks;
        ListeningPoints = listeningPoints;
        Upstream = upstream;
        byName = blocks.ToDictionary(b => b.Block, StringComparer.Ordinal);
    }

    /// <summary>Gets the verdict of every block, in the order of the song.</summary>
    public IReadOnlyList<BlockVerdict> Blocks { get; }

    /// <summary>Gets the blocks nothing else listens to (the masters and loose ends): where a person listens.</summary>
    public IReadOnlyList<string> ListeningPoints { get; }

    private Dictionary<string, List<string>> Upstream { get; }

    /// <summary>The verdict of one block.</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The verdict, or null for an unknown block.</returns>
    public BlockVerdict? Of(string block) => byName.GetValueOrDefault(block);

    /// <summary>The verdicts of a listening point and everything that feeds it, sources first.</summary>
    /// <param name="listeningPoint">The block name.</param>
    /// <returns>The branch.</returns>
    public IReadOnlyList<BlockVerdict> Branch(string listeningPoint)
    {
        List<BlockVerdict> list = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        void Walk(string name)
        {
            if (!seen.Add(name) || !byName.TryGetValue(name, out BlockVerdict? v)) return;
            foreach (string up in Upstream.GetValueOrDefault(name) ?? []) Walk(up);
            list.Add(v);
        }

        Walk(listeningPoint);
        return list;
    }
}

/// <summary>
/// The pure evaluator of phase 6 (plan 8.1 to 8.3, 14.2, 20.2b): the song, the templates' Pulse contracts and the compile-time facts, under a policy scope that
/// is passed in, give every block and every branch to a listening point one state with an actionable reason. It reads nothing from a static, starts nothing and
/// changes nothing; Strict Realtime excludes (never rejects) and starts no bake, Exact Playback allows only exact strategies, Adaptive Live allows everything and
/// marks it.
/// </summary>
public static class ExecutionPolicyEvaluator
{
    /// <summary>Evaluates a song.</summary>
    /// <param name="document">The parsed song.</param>
    /// <param name="spec">The spec with the templates (their <c>pulse</c> contracts).</param>
    /// <param name="scope">The policy settings of this person and project.</param>
    /// <param name="facts">The compile-time facts.</param>
    /// <returns>The verdicts.</returns>
    public static PulseEvaluation Evaluate(AmpleDocument document, SpecData spec, ExecutionPolicyScope scope, IPulseFacts facts)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(facts);
        Dictionary<string, BlockNode> blocks = new(StringComparer.Ordinal);
        foreach (BlockNode b in document.Blocks) blocks.TryAdd(b.Name, b);
        Dictionary<string, BlockVerdict> done = new(StringComparer.Ordinal);
        HashSet<string> active = new(StringComparer.Ordinal);
        Dictionary<string, List<string>> upstream = new(StringComparer.Ordinal);

        BlockVerdict Verdict(BlockNode block)
        {
            if (done.TryGetValue(block.Name, out BlockVerdict? known)) return known;
            ExecutionPolicy policy = scope.PolicyFor(block.Name);
            spec.Templates.TryGetValue(block.Type, out TemplateSpec? template);
            Own own = OwnRule(block, template, policy, scope, facts);
            // a cycle: the parser refuses it, the guard only stops the walk
            if (!active.Add(block.Name)) return new BlockVerdict(block.Name, block.Type, policy, own.State, own.State, own.Approximate, own.Reason, block.Name, [], own.Latency);
            List<(FromLine From, BlockVerdict Source)> inputs = [];
            foreach (FromLine from in block.Dependencies().Concat(ChokeGroup.Links(block, blocks.Values)))
            {
                if (blocks.TryGetValue(from.Block, out BlockNode? source) && source != block) inputs.Add((from, Verdict(source)));
            }

            active.Remove(block.Name);
            upstream[block.Name] = [.. inputs.Select(i => i.Source.Block).Distinct(StringComparer.Ordinal)];
            BlockVerdict result = Combine(block, template, policy, own, inputs, n => done.GetValueOrDefault(n));
            done[block.Name] = result;
            return result;
        }

        List<BlockVerdict> all = [.. document.Blocks.Select(Verdict)];
        HashSet<string> listenedTo = new(upstream.Values.SelectMany(u => u), StringComparer.Ordinal);
        List<string> points = [.. document.Blocks.Select(b => b.Name).Where(n => !listenedTo.Contains(n)).Distinct(StringComparer.Ordinal)];
        return new PulseEvaluation(all, points, upstream);
    }

    private sealed record Own(BranchState State, bool Approximate, PulseReason? Reason, int Latency = 0);

    private static int Severity(BranchState s) => s switch
    {
        BranchState.Live => 0,
        BranchState.Prepared => 1,
        BranchState.NeedsAnalysis => 2,
        BranchState.Waiting => 3,
        _ => 4,
    };

    private static BlockVerdict Combine(BlockNode block, TemplateSpec? template, ExecutionPolicy policy, Own own, List<(FromLine From, BlockVerdict Source)> inputs,
        Func<string, BlockVerdict?> verdictOf)
    {
        List<string> dropped = [];
        List<BlockVerdict> kept = [];
        int audioLanes = inputs.Count(i => RoleOf(template, i.From) == "audio");
        foreach ((FromLine from, BlockVerdict source) in inputs)
        {
            bool lane = DroppableLane(template, from) && audioLanes > 1;
            if (source.State == BranchState.Excluded && lane)
            {
                dropped.Add(from.RawInput + " <- " + source.Block);
                audioLanes--;
            }
            else
            {
                kept.Add(source);
            }
        }

        // the worst state wins; of equal states the block's own comes first, then the first input in the song
        BlockVerdict? worst = null;
        foreach (BlockVerdict v in kept)
        {
            if (v.State != BranchState.Live && (worst is null || Severity(v.State) > Severity(worst.State))) worst = v;
        }

        Own effective = own;
        string blockedBy = block.Name;
        if (worst is not null && Severity(worst.State) > Severity(own.State))
        {
            effective = new Own(worst.State, worst.Approximate, InputReason(block, worst, verdictOf(worst.BlockedBy) ?? worst), own.Latency);
            blockedBy = worst.BlockedBy;
        }
        else if (own.State != BranchState.Live || own.Reason is not null)
        {
            effective = own with { Approximate = own.Approximate || kept.Any(k => k.Approximate) };
        }
        else if (kept.Any(k => k.Approximate))
        {
            effective = own with { Approximate = true };
        }

        if (effective.Reason is null && dropped.Count > 0)
        {
            effective = effective with
            {
                Reason = new PulseReason(PulseReasonKind.InputsDropped,
                    $"{block.Name} plays without {string.Join(", ", dropped)}: that branch is excluded. Fix the excluded branch to hear it in the mix."),
            };
        }

        return new BlockVerdict(block.Name, block.Type, policy, own.State, effective.State, effective.Approximate, effective.Reason, blockedBy, dropped, own.Latency);
    }

    private static PulseReason InputReason(BlockNode block, BlockVerdict source, BlockVerdict root)
    {
        // the root's own reason, not the text of the chain in between (each block of a chain would add a sentence)
        string why = root.Reason?.Message ?? string.Empty;
        if (source.State == BranchState.Excluded)
        {
            return new PulseReason(PulseReasonKind.InputExcluded, $"{block.Name} is excluded because its input '{root.Block}' is: {why} Fix that branch first.");
        }

        return new PulseReason(PulseReasonKind.InputNotLive, $"{block.Name} is {Word(source.State)} because its input '{root.Block}' is. {why}".TrimEnd());
    }

    private static string Word(BranchState s) => s switch
    {
        BranchState.Prepared => "prepared in the background",
        BranchState.NeedsAnalysis => "waiting for an analysis",
        BranchState.Waiting => "waiting",
        BranchState.Excluded => "excluded",
        _ => "live",
    };

    private static PortSpec? PortOf(TemplateSpec? template, FromLine from)
    {
        if (template is null) return null;
        string name = from.Input.StartsWith('~') ? string.Empty : from.Input;
        return template.Inputs.FirstOrDefault(p => p.Name == name || p.Stream == name || p.Name == from.RawInput || p.Stream == from.RawInput);
    }

    private static string RoleOf(TemplateSpec? template, FromLine from) => PortOf(template, from)?.Pulse?.Role ?? string.Empty;

    private static bool DroppableLane(TemplateSpec? template, FromLine from) =>
        PortOf(template, from)?.Pulse is { Role: "audio", Optional: true };

    private static Own OwnRule(BlockNode block, TemplateSpec? template, ExecutionPolicy policy, ExecutionPolicyScope scope, IPulseFacts facts)
    {
        string who = $"{block.Type} '{block.Name}'";
        bool strict = policy == ExecutionPolicy.StrictRealtime;
        if (scope.ExcludedBlocks.Contains(block.Name))
        {
            return new Own(BranchState.Excluded, false, new PulseReason(PulseReasonKind.UserExcluded,
                $"{who} is excluded from realtime by you: its branch is silent in Pulse (Build still renders it). Remove it from the exclude list to hear it."), 0);
        }

        PulseContract? contract = template?.Pulse;
        if (template is null || contract is null || contract.RealtimeClasses.Count == 0)
        {
            return Fallback(strict, PulseReasonKind.NoContract,
                $"{who} has no Pulse contract (a component or a type the spec does not list), so Pulse cannot tell if it plays live. Bounce it, or add a pulse section to its template.");
        }

        if (contract.Has(RealtimeClass.Cannot))
        {
            return facts.HasTake(block)
                ? new Own(BranchState.Live, false, null, 0)   // an existing take is a sample source
                : Fallback(strict, PulseReasonKind.NoTake,
                    $"{who} is made outside the song (not a function of it inside a time budget) and has no take yet. Build or generate it once; it then plays as a sample source."
                    + (strict ? " Strict Realtime never starts that work for playback." : " It is made in the background and joins when ready."));
        }

        TwinFact? twin = facts.TwinOf(block, template);
        if (twin is { Exists: true })
        {
            if (twin.Exact && twin.Measured && !facts.HasAnalysis(block)) return Analysis(who, policy);
            if (twin.Exact) return new Own(BranchState.Live, false, null, twin.LatencyFrames);
            string approx = $"{who} only has an approximate live twin (not Build's samples).";
            return policy switch
            {
                ExecutionPolicy.StrictRealtime => new Own(BranchState.Excluded, false, new PulseReason(PulseReasonKind.ApproximateTwin,
                    approx + " Strict Realtime allows no approximation: switch this branch to Adaptive Live, or bounce it.")),
                ExecutionPolicy.AdaptiveLive => new Own(BranchState.Live, true, new PulseReason(PulseReasonKind.ApproximateTwin,
                    approx + " Marked approximate until the exact result exists; add it to the exact blocks to always get Build's samples."), twin.LatencyFrames),
                _ => new Own(BranchState.Waiting, false, new PulseReason(PulseReasonKind.ApproximateTwin,
                    approx + " Exact Playback waits for its exact preparation; the other branches play.")),
            };
        }

        bool noTwin = twin is { Exists: false };
        if (contract.Has(RealtimeClass.Analysis) && (noTwin || twin is null))
        {
            return Analysis(who, policy);
        }

        if (noTwin && contract.Has(RealtimeClass.Lookahead))
        {
            return Prepare(policy, PulseReasonKind.UnboundedLookahead,
                $"{who} needs the end of its input (a look-ahead over the whole signal). Move it after a bounce so it reads a take, or accept preparation.");
        }

        if (noTwin)
        {
            string detail = AutomatedValues(block) is { Length: > 0 } auto ? $"automated {auto}" : "these settings";
            string why = twin!.Why is { Length: > 0 } engine ? $" ({who} {engine.TrimEnd('.')})" : string.Empty;
            return Prepare(policy, PulseReasonKind.NoTwin,
                $"{who} has no live twin for {detail}{why}. Use a fixed value or another setting that has a twin, or bounce it, or accept preparation.");
        }

        if (contract.Has(RealtimeClass.NotYet) && !contract.Has(RealtimeClass.History) && !contract.Has(RealtimeClass.Live))
        {
            // a source made outside the realtime path (speech, a plugin, miauw): realtime-capable later, a take today
            return facts.HasTake(block)
                ? new Own(BranchState.Live, false, null, 0)
                : Fallback(strict, PulseReasonKind.NoTake,
                    $"{who} is not available live yet (the planner lacks it) and has no take. Build it once; it then plays as a sample source."
                    + (strict ? " Strict Realtime starts no bake for playback." : " It is made in the background and joins when ready."));
        }

        return new Own(BranchState.Live, false, null, 0);
    }

    private static Own Fallback(bool strict, PulseReasonKind kind, string message) =>
        new(strict ? BranchState.Excluded : BranchState.Waiting, false, new PulseReason(kind, message), 0);

    private static Own Prepare(ExecutionPolicy policy, PulseReasonKind kind, string message) => policy switch
    {
        ExecutionPolicy.StrictRealtime => new Own(BranchState.Excluded, false, new PulseReason(kind,
            message + " Excluded from realtime: Strict Realtime starts no preparation for playback.")),
        ExecutionPolicy.AdaptiveLive => new Own(BranchState.Prepared, false, new PulseReason(kind,
            message + " It is prepared in bounded segments in the background and plays after a short start.")),
        _ => new Own(BranchState.Waiting, false, new PulseReason(kind, message + " Exact Playback waits for its preparation; the other branches play.")),
    };

    private static Own Analysis(string who, ExecutionPolicy policy)
    {
        string message = $"{who} needs an analysis of its whole input. Place it after a bounce, or accept the analysis.";
        return policy switch
        {
            ExecutionPolicy.StrictRealtime => new Own(BranchState.Excluded, false, new PulseReason(PulseReasonKind.Analysis,
                message + " Excluded from realtime: Strict Realtime starts no analysis for playback.")),
            ExecutionPolicy.AdaptiveLive => new Own(BranchState.NeedsAnalysis, true, new PulseReason(PulseReasonKind.Analysis,
                message + " Plays from the previous analysis (marked approximate) until the new one is in.")),
            _ => new Own(BranchState.NeedsAnalysis, false, new PulseReason(PulseReasonKind.Analysis,
                message + " Exact Playback waits for the exact analysis, then plays it exactly.")),
        };
    }

    private static string AutomatedValues(BlockNode block) =>
        string.Join(", ", block.Parameters.Where(p => p.Value.TrimStart().StartsWith("auto(", StringComparison.Ordinal)).Select(p => p.Name).Distinct());
}
