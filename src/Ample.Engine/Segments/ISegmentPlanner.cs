namespace Ample.Engine.Segments;

/// <summary>A request for frames [From, To) of one block's take, in the block's own frames.</summary>
/// <param name="Block">The block's name.</param>
/// <param name="From">The first frame.</param>
/// <param name="To">The frame after the last one.</param>
/// <param name="RequireExact">When true, a result that is not Build's bit for bit is refused instead of returned.</param>
/// <param name="Obsolete">Asked at every chunk and between bars of a state pass: when it answers true nobody waits for the range any more and it is dropped
/// with an <see cref="OperationCanceledException"/>, like a cancelled token (a seek moved the place; plan 10.3).</param>
public readonly record struct SegmentRequest(string Block, long From, long To, bool RequireExact = true, Func<bool>? Obsolete = null);

/// <summary>The frames of a request (two channels) and whether they are exactly what Build makes.</summary>
/// <param name="Frames">Two channels of 16-bit samples, <c>To - From</c> frames each.</param>
/// <param name="Exact">False when a warm-up stood in for a saved state (the sound is close, not Build's).</param>
public sealed record SegmentResult(short[][] Frames, bool Exact);

/// <summary>
/// Makes ranges of a block's take without a whole bake (plan/pulse/segments-on-demand.md 5.1). One caller at a time per planner.
/// A shape that cannot be made exactly yet throws <see cref="NotSupportedException"/> with the reason; it is never guessed.
/// </summary>
public interface ISegmentPlanner
{
    /// <summary>The length of a block's take in frames.</summary>
    /// <param name="block">The block's name.</param>
    /// <returns>The frame count.</returns>
    long Length(string block);

    /// <summary>Makes a range; checks the token between chunks of work and throws <see cref="OperationCanceledException"/>; a cancelled range is dropped, never published.</summary>
    /// <param name="request">The range.</param>
    /// <param name="token">Cancellation, checked at chunk boundaries.</param>
    /// <returns>The frames and their exactness.</returns>
    SegmentResult Range(SegmentRequest request, CancellationToken token);
}

/// <summary>
/// A planner that can also walk the song in the background and make checkpoints (plan/pulse/segments-on-demand.md T1b): the state of every instrument and effect at the
/// bar lines, so that a seek far into the song starts from the nearest one. The walk is one bar of one block at a time, so a caller that waits is never kept for more than that.
/// </summary>
public interface ICheckpointPlanner : ISegmentPlanner
{
    /// <summary>Gets the blocks the walk reads (an edit of one of them makes the walk stale).</summary>
    IReadOnlyList<string> WalkReads { get; }

    /// <summary>
    /// Takes one bar of the block that is furthest behind. One caller at a time, like <see cref="ISegmentPlanner.Range"/>. A bar that was stopped (the token, or
    /// <paramref name="isObsolete"/> turning true) throws <see cref="OperationCanceledException"/> and leaves every bar that was finished.
    /// </summary>
    /// <param name="isObsolete">Asked between bars and chunks; true when a caller waits for the planner.</param>
    /// <param name="cancel">Stops the walk.</param>
    /// <returns>False when every block has reached the end of its take.</returns>
    bool WalkOne(Func<bool>? isObsolete, CancellationToken cancel);
}

/// <summary>
/// A planner whose fronts several threads may use at the same time, each front by one thread (plan/pulse/parallel-planner.md S1 and S2): <see cref="Fork"/> makes the front of
/// one worker, and <see cref="WarmTo"/> brings the chains of all the blocks a key reads up to the place of the key on the threads of a <see cref="PlanPool"/>.
/// </summary>
public interface IConcurrentPlanner : ISegmentPlanner
{
    /// <summary>Makes another front over the same shared tables, for one thread.</summary>
    /// <returns>The front.</returns>
    IConcurrentPlanner Fork();

    /// <summary>The content key of a range; stops (throws <see cref="OperationCanceledException"/>) between bars when <paramref name="isObsolete"/> turns true.</summary>
    /// <param name="block">The block.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <param name="isObsolete">True when the key is not wanted any more.</param>
    /// <returns>The key.</returns>
    string SegKey(string block, long start, long limit, Func<bool>? isObsolete);

    /// <summary>
    /// The parallel warm-up of a cold key: works out, on the pool, the state or key chain of every block under <paramref name="block"/> up to the bar where the range
    /// <c>[start, end)</c> reads it, inputs first and the longest chain first. It changes nothing the serial pass would not do itself (the chains, the ledger and the segments
    /// they need), so the key that is asked for afterwards is the same, found in the tables. Must not be called from a task of <paramref name="pool"/>.
    /// </summary>
    /// <param name="block">The block whose range is wanted.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <param name="pool">The pool the branches run on.</param>
    /// <param name="priority">Foreground for a place a person waits for.</param>
    /// <param name="isObsolete">True when nobody waits for the key any more.</param>
    /// <param name="minBars">The warm-up is skipped when fewer bars than this are missing in all the chains together (a near key is cheaper alone).</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>How many branches were handed to the pool (0: nothing was cold enough).</returns>
    int WarmTo(string block, long start, long limit, PlanPool pool, PlanPriority priority, Func<bool>? isObsolete, int minBars, CancellationToken token);
}

/// <summary>
/// A checkpoint planner whose walk can run on several lanes at once, and can be pointed at a seek (plan/pulse/segments-on-demand.md T11 S5). The lanes use fronts of their own
/// (<see cref="IConcurrentPlanner.Fork"/>) over the shared chains; the order in which block-bars are taken never changes a state, only who makes it first.
/// </summary>
public interface IParallelWalkPlanner : ICheckpointPlanner, IConcurrentPlanner
{
    /// <summary>
    /// Points the walk at the place of a seek: from now on the blocks that the range <c>[start, limit)</c> of <paramref name="block"/> reads (and what they read) are advanced first,
    /// each towards the bar its key reads, starting from the state it already has. A newer call replaces the older one; the bars that were finished stay.
    /// </summary>
    /// <param name="block">The block whose range is wanted.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <returns>The epoch of the new target (0 when nothing is missing or a newer request published first: the target is then unchanged).</returns>
    int Retarget(string block, long start, long limit);

    /// <summary>Gets a value indicating whether a block the target needs has not yet reached the bar the target asks for (a cold seek is waiting for the walk's work).</summary>
    bool TargetPending { get; }

    /// <summary>
    /// Runs one lane of the walk: takes block-bars that are ready, one at a time (the blocks the target needs first, then the block furthest behind), until
    /// <paramref name="drop"/> or <paramref name="pause"/> turns true, the slice is over, or nothing is ready.
    /// </summary>
    /// <param name="drop">True when the bar in hand must be dropped (a caller waits, or the walk is stopped); it is asked between chunks of the bar.</param>
    /// <param name="pause">True when this lane must take no new bar (asked between bars only: the bar in hand is finished).</param>
    /// <param name="slice">How long the lane may keep taking bars.</param>
    /// <param name="cancel">Stops the walk.</param>
    /// <param name="finished">True when every block has reached the end of its take (or was given up on).</param>
    /// <returns>How many block-bars this lane took.</returns>
    int WalkLane(Func<bool> drop, Func<bool> pause, TimeSpan slice, CancellationToken cancel, out bool finished);
}

/// <summary>What an Adaptive Live range is: frames made from a short pre-roll, never Build's by promise, and not a <see cref="SegmentResult"/> (which can be exact), so nothing can
/// hand it to the exact store by mistake.</summary>
/// <param name="Frames">Two channels of 16-bit samples, <c>To - From</c> frames each.</param>
/// <param name="StartFrame">The frame the state of every stateful block started at (the pre-roll before the range, clamped to the block's own start).</param>
/// <param name="RenderedFrames">The frames the instruments and effects computed for it (pre-roll included).</param>
/// <param name="BlocksMade">How many block ranges were made.</param>
/// <param name="ApproximateStarts">How many instruments and effects started from a fresh state after their own first frame (0: every state started where Build's does).</param>
/// <param name="Refused">The blocks the mode left silent (a vocoder, a shape the planner refuses), with the reason.</param>
public sealed record ApproximateResult(short[][] Frames, long StartFrame, long RenderedFrames, int BlocksMade, int ApproximateStarts, IReadOnlyDictionary<string, string> Refused)
{
    /// <summary>Gets a value indicating whether the frames are Build's: never. A result with no approximate start may still differ from Build (a shape that is not exact).</summary>
    public const bool Exact = false;

    /// <summary>Gets what each block under the range gave (from its own first frame), kept only when the caller asked: what a check afterwards compares with the exact blocks.</summary>
    public IReadOnlyDictionary<string, (long From, short[][] Frames)>? Blocks { get; init; }

    /// <summary>Gets the follow blocks whose control was estimated from the part played, not yet measured over the whole song.</summary>
    public IReadOnlyList<string> Estimated { get; init; } = [];

    /// <summary>Gets the same frames as floats when the song is a float song (ample 3, <see cref="Frames"/> are then their 16-bit steps), else null.</summary>
    public float[][]? FloatFrames { get; init; }
}

/// <summary>
/// A planner that can make a range approximately and at once from a short pre-roll (Adaptive Live, plan/pulse/segments-on-demand.md 8 and 9.6): every stateful block of the chain
/// starts from its fresh initial state a number of bars before the range. It reads and writes no segment store, no ledger and no checkpoint.
/// </summary>
public interface IApproximatePlanner : ISegmentPlanner
{
    /// <summary>Gets or sets the most bars an echo or a reverb of an approximate range starts earlier than the rest, to hear it ring (0: none).</summary>
    int QuickTailBars { get; set; }

    /// <summary>Makes the frames <c>[from, to)</c> of a block with a pre-roll.</summary>
    /// <param name="block">The block.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <param name="preRollBars">How many bars before <paramref name="start"/> every stateful block starts (clamped to the block's own start).</param>
    /// <param name="parallelism">How many inputs of a mixer or bus are made at the same time (1: one after the other).</param>
    /// <param name="isObsolete">True when nobody waits for the range any more.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The frames; they are never exact.</returns>
    ApproximateResult ApproxRange(string block, long start, long limit, int preRollBars, int parallelism, Func<bool>? isObsolete, CancellationToken token);

    /// <summary>The same, and when <paramref name="keepBlocks"/> is true the result also holds what every block gave (<see cref="ApproximateResult.Blocks"/>).</summary>
    /// <param name="block">The block.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <param name="preRollBars">The bars of pre-roll.</param>
    /// <param name="parallelism">The threads for the inputs of a mixer.</param>
    /// <param name="keepBlocks">Whether to keep every block's frames.</param>
    /// <param name="isObsolete">True when nobody waits any more.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The frames.</returns>
    ApproximateResult ApproxRange(string block, long start, long limit, int preRollBars, int parallelism, bool keepBlocks, Func<bool>? isObsolete, CancellationToken token);

    /// <summary>Compares what an approximate range gave with the exact blocks over [start, limit); the exact side is made as it is needed (call it when the range is warm).</summary>
    /// <param name="top">The block that was heard.</param>
    /// <param name="made">The approximate result, with its blocks.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The blocks that differ; empty when what was heard is the exact sound.</returns>
    IReadOnlyList<QuickDeviation> CheckApproximate(string top, ApproximateResult made, long start, long limit, CancellationToken token);

    /// <summary>Gets a value indicating whether the content key of a range is worked out already (asking for it makes no state pass), so an exact segment may be held.</summary>
    /// <param name="block">The block.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="limit">The frame after the last one.</param>
    /// <returns>True when the chains the key reads are worked out up to its bar.</returns>
    bool IsWarm(string block, long start, long limit);
}
