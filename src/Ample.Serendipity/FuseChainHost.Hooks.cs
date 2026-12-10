using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// What the host offers to a player of branches it does not own (PULSE2, the hooks H1 to H7 of plan/native-studio-performance.md 9 for L3
/// Performance): a song started on the grid of a set that plays (H3), and the board state of a branch made outside the song tree (H6). H1 is
/// <see cref="SwapInput.LineAfter"/>, H2 the <c>unplaced</c> option of <see cref="SubVoiceAsync"/>, H5 <see cref="PulseProject.ForClips"/>, H7
/// <see cref="SwapInput.TakeBack"/>.
/// </summary>
public sealed partial class FuseChainHost
{
    /// <summary>
    /// Gets or sets whether a song that starts now starts on the grid that runs (H3: a Performance set plays), on its next bar line, instead of setting a
    /// grid of its own at once; null or false for at once.
    /// </summary>
    public Func<bool>? StartOnGrid { get; set; }

    /// <summary>The frame of the mix clock a song starts at (H3): the next bar line of the grid that runs, a moment ahead; or at once.</summary>
    /// <param name="onGrid">Whether it starts on the grid.</param>
    /// <param name="nextBarLine">The grid's next bar line at or after a frame.</param>
    /// <param name="now">The frame of the mix clock now.</param>
    /// <param name="deviceRate">The device's rate (the moment ahead is a tenth of a second).</param>
    /// <returns>The frame, or <see cref="QuantizedStart.Now"/>.</returns>
    internal static long OnGridStart(bool onGrid, Func<long, long> nextBarLine, long now, int deviceRate)
    {
        ArgumentNullException.ThrowIfNull(nextBarLine);
        return onGrid ? nextBarLine(now + (Math.Max(1, deviceRate) / 10)) : QuantizedStart.Now;
    }

    /// <summary>
    /// The board states of a branch that is not the host's tree (H6: a clip of a Performance set), by the same rule as the song: live blocks LIVE (or
    /// APPROX), a take TAKE, a take Pulse builds in the background RENDER or STALE, the blocks of a ring that fills RENDER.
    /// </summary>
    /// <param name="plan">The branch's plan.</param>
    /// <param name="takes">How the takes of Pulse stand (<see cref="PulseProject.States"/>), or null outside Pulse.</param>
    /// <param name="rings">The rings of the branch (<see cref="FuseChainVoice.Branches"/>), or null.</param>
    /// <param name="toTake">The planned live instruments that play from their take after all, or null.</param>
    /// <returns>The states by block.</returns>
    public static IReadOnlyDictionary<string, FuseKind> BranchStates(
        FusePlan plan,
        IReadOnlyDictionary<string, PulseTake>? takes = null,
        IReadOnlyList<FuseBranch>? rings = null,
        IReadOnlyDictionary<string, string>? toTake = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Dictionary<string, FuseKind> states = StatesOf(plan, new HashSet<string>(plan.AllApproximate(), StringComparer.Ordinal), toTake ?? new Dictionary<string, string>());
        if (takes is not null) states = WithPulseTakes(states, takes);
        return rings is { Count: > 0 } ? FillingStates(states, rings) : states;
    }

    /// <summary>The one state of a whole branch (H6, a clip's pad): RENDER while anything in it renders, else STALE, TAKE, APPROX, and LIVE when all of it runs live.</summary>
    /// <param name="states">The states of its blocks (<see cref="BranchStates"/>).</param>
    /// <returns>The state.</returns>
    public static FuseKind BranchState(IReadOnlyDictionary<string, FuseKind> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        FuseKind[] order = [FuseKind.Rendering, FuseKind.Stale, FuseKind.Cached, FuseKind.Approximation];
        foreach (FuseKind kind in order)
        {
            if (states.Values.Contains(kind)) return kind;
        }

        return FuseKind.Realtime;
    }
}
