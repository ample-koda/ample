namespace Ample.Engine.Pulse;

/// <summary>
/// The three execution policies of Pulse (plan/pulse/segments-on-demand.md 8.1). They run the same planner, twins and caches; they differ in what the
/// planner may choose and what it does when the best choice is not available.
/// </summary>
public enum ExecutionPolicy
{
    /// <summary>What plays, plays live now: a branch that is not realtime is excluded (silent, marked); no bake is started for playback.</summary>
    StrictRealtime,

    /// <summary>The default: everything plays as soon as it can, as close to Build as possible; approximations and background work are marked.</summary>
    AdaptiveLive,

    /// <summary>Build's samples and nothing else: only exact strategies, a branch that needs preparation waits for it.</summary>
    ExactPlayback,
}

/// <summary>The state of a block or branch under a policy (plan 14.2, with the waiting of Exact Playback and the exclusion of Strict Realtime).</summary>
public enum BranchState
{
    /// <summary>Plays live now (an exact twin, an instrument, a source or an existing take).</summary>
    Live,

    /// <summary>A bounded range is made ahead (segments); plays after a short start.</summary>
    Prepared,

    /// <summary>Needs an analysis of its input; plays from the previous analysis (Adaptive Live) or after the new one (Exact Playback).</summary>
    NeedsAnalysis,

    /// <summary>Waits for something: a preparation (Exact Playback) or a take that does not exist yet.</summary>
    Waiting,

    /// <summary>Silent in Pulse, with a reason; Build still renders it. Strict Realtime and the person's own exclusion.</summary>
    Excluded,
}

/// <summary>What decided a verdict (a stable key for tests, the board and the editor marker; the text is <see cref="PulseReason.Message"/>).</summary>
public enum PulseReasonKind
{
    /// <summary>The person excluded the block from realtime.</summary>
    UserExcluded,

    /// <summary>The block type has no Pulse contract in the spec (a component, an unknown type).</summary>
    NoContract,

    /// <summary>The block needs the end of its input (reverse, rewind, scratch).</summary>
    UnboundedLookahead,

    /// <summary>The block needs an analysis of its whole input.</summary>
    Analysis,

    /// <summary>No live twin exists for these values.</summary>
    NoTwin,

    /// <summary>The twin is not exact (an approximation).</summary>
    ApproximateTwin,

    /// <summary>A source that is made outside the song (AI, speech, plugin) has no take yet.</summary>
    NoTake,

    /// <summary>An input that the block cannot do without is excluded.</summary>
    InputExcluded,

    /// <summary>An input is not live yet.</summary>
    InputNotLive,

    /// <summary>The block plays, but some of its inputs are excluded.</summary>
    InputsDropped,
}

/// <summary>Why a block is not plainly live: what blocks it and what to change.</summary>
/// <param name="Kind">The key.</param>
/// <param name="Message">One actionable sentence or two.</param>
public sealed record PulseReason(PulseReasonKind Kind, string Message);

/// <summary>
/// The policy settings a person has, passed explicitly to every evaluation (never read from a static: two projects have two scopes). The project default is kept
/// with the user's settings for the project, not in the song text, so Build is unaffected (plan 8.2).
/// </summary>
public sealed record ExecutionPolicyScope
{
    /// <summary>Gets the global default.</summary>
    public ExecutionPolicy GlobalDefault { get; init; } = ExecutionPolicy.AdaptiveLive;

    /// <summary>Gets the default of this project, or null to use the global one.</summary>
    public ExecutionPolicy? ProjectDefault { get; init; }

    /// <summary>Gets the blocks that must never be approximated (the existing <c>ExactBlocks</c> setting of Fuse, by block name).</summary>
    public IReadOnlySet<string> ExactBlocks { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Gets the blocks the person excluded from realtime (their branch is silent in Pulse, whatever the policy).</summary>
    public IReadOnlySet<string> ExcludedBlocks { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Gets the default that applies to this project: the project's own, else the global one.</summary>
    public ExecutionPolicy Effective => ProjectDefault ?? GlobalDefault;

    /// <summary>
    /// The policy that applies to one block. A block in <see cref="ExactBlocks"/> never gets an approximation: under Adaptive Live it follows Exact Playback;
    /// Strict Realtime has no approximations to begin with and stays as it is.
    /// </summary>
    /// <param name="block">The block name.</param>
    /// <returns>The policy.</returns>
    public ExecutionPolicy PolicyFor(string block) =>
        Effective == ExecutionPolicy.AdaptiveLive && ExactBlocks.Contains(block) ? ExecutionPolicy.ExactPlayback : Effective;
}
