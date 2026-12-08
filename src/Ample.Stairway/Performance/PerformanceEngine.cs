namespace Ample.Stairway.Performance;

/// <summary>
/// What plays the clips of a set: the engine says what comes in on which frame, the player makes it heard (the set's lanes, or a fake in a test).
/// Every frame is a frame of the set (plan/native-studio-performance.md 3).
/// </summary>
public interface IClipPlayer
{
    /// <summary>Whether a clip can be heard now (its branch is made); a clip that is not ready waits as pending.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>True when it is ready.</returns>
    bool IsReady(string lane, string clip);

    /// <summary>The frames of one lap of a clip (its own length), or 0 when it is not known yet.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>The frames.</returns>
    long LengthOf(string lane, string clip);

    /// <summary>The clip comes in on a lane at a frame; what played on the lane ends on that same frame.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="at">The frame.</param>
    /// <returns>False when the frame can no longer be had (the player passed it): the engine asks again on the next point.</returns>
    bool Start(string lane, string clip, long at);

    /// <summary>The lane is silent from a frame on.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="at">The frame.</param>
    /// <returns>False when the frame can no longer be had.</returns>
    bool Stop(string lane, long at);

    /// <summary>Takes back a start or stop that has not happened yet; what plays now plays on.</summary>
    /// <param name="lane">The lane.</param>
    void Withdraw(string lane);
}

/// <summary>What happened on a lane, confirmed on the clock of the set (the capture takes only these).</summary>
/// <param name="Kind">Start or stop.</param>
/// <param name="Lane">The lane.</param>
/// <param name="Clip">The clip that started or stopped.</param>
/// <param name="Frame">The frame of the set it happened on.</param>
public readonly record struct LaneEvent(LaneEventKind Kind, string Lane, string Clip, long Frame);

/// <summary>The kind of a <see cref="LaneEvent"/>.</summary>
public enum LaneEventKind
{
    /// <summary>A clip started.</summary>
    Start,

    /// <summary>A clip stopped.</summary>
    Stop,
}

/// <summary>What a pad shows.</summary>
public enum ClipStatus
{
    /// <summary>It can be launched.</summary>
    Ready,

    /// <summary>It was launched and waits for its sound (RENDER), then comes in on the next point.</summary>
    Pending,

    /// <summary>It comes in on a frame that has not been heard yet.</summary>
    Queued,

    /// <summary>It is heard.</summary>
    Playing,
}

/// <summary>
/// The launch model of the Performance workspace (L3), the twin of the web's <c>createPerformance</c> (<c>web/app/performance.js</c>): per lane what plays,
/// what is queued and what waits for its sound; a launch on the next beat or bar line, a scene of several lanes on one bar line, a stop, Stop all. Pure: the
/// clock and the player are given, so a test drives it frame by frame. The UI thread calls it (it is not thread-safe).
/// </summary>
public sealed class PerformanceEngine
{
    private readonly LaunchGrid grid;
    private readonly Func<long> horizon;
    private readonly Func<long> heard;
    private readonly IClipPlayer player;
    private readonly Dictionary<string, LaneState> lanes = new(StringComparer.Ordinal);
    private readonly List<LaneEvent> confirmed = [];

    /// <summary>Initializes a new instance of the <see cref="PerformanceEngine"/> class.</summary>
    /// <param name="grid">The quantize points.</param>
    /// <param name="horizon">The first frame a start can still land on (the lanes' rings have not rendered it yet).</param>
    /// <param name="heard">The frame of the set that is heard now (what has happened).</param>
    /// <param name="player">What plays the clips.</param>
    public PerformanceEngine(LaunchGrid grid, Func<long> horizon, Func<long> heard, IClipPlayer player)
    {
        this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
        this.horizon = horizon ?? throw new ArgumentNullException(nameof(horizon));
        this.heard = heard ?? throw new ArgumentNullException(nameof(heard));
        this.player = player ?? throw new ArgumentNullException(nameof(player));
    }

    /// <summary>Gets or sets what a launch waits for (a scene always waits for a bar line).</summary>
    public Quantize LaunchOn { get; set; } = Quantize.Bar;

    /// <summary>Gets the quantize points.</summary>
    public LaunchGrid Grid => grid;

    /// <summary>The most times a start is asked again on a later point when the player passed the frame.</summary>
    public const int Retries = 8;

    /// <summary>Adds a lane (or sets the mode of one that is there).</summary>
    /// <param name="name">The lane.</param>
    /// <param name="mode">How it plays.</param>
    public void AddLane(string name, LaneMode mode)
    {
        if (lanes.TryGetValue(name, out LaneState? lane)) lane.Mode = mode;
        else lanes[name] = new LaneState { Mode = mode };
    }

    /// <summary>
    /// Launches a clip on the next point. Returns the frame it comes in on; null when it already plays (a queued replacement is taken back) or when it
    /// waits for its sound (pending: it comes in on the first point after it is ready, see <see cref="Tick"/>).
    /// </summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>The frame, or null.</returns>
    public long? Launch(string lane, string clip)
    {
        Advance();
        LaneState l = Lane(lane);
        if (l.Queued is { } q && q.Clip == clip) return q.At;   // a double launch: it is queued already
        if (l.Pending == clip) return null;
        if (Holds(l, clip))
        {
            Unqueue(lane, l);   // launching what plays takes a queued replacement back
            return null;
        }

        Unqueue(lane, l);
        if (!player.IsReady(lane, clip))
        {
            l.Pending = clip;
            return null;
        }

        return Schedule(lane, l, clip, LaunchOn, null);
    }

    /// <summary>
    /// A scene: every entry on one bar line, the first one at or after the horizon. The whole scene is checked first (an unknown lane changes nothing).
    /// A clip that is not ready waits as pending; the others come in on the frame. When the player passed the frame for one lane, the whole scene moves to
    /// the next bar line, so it never lands on two frames.
    /// </summary>
    /// <param name="entries">What each lane does.</param>
    /// <returns>The frame of the scene.</returns>
    /// <exception cref="ArgumentException">A lane of the scene is not in the set.</exception>
    public long LaunchScene(IReadOnlyList<SceneEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Advance();
        foreach (SceneEntry e in entries)
        {
            if (!lanes.ContainsKey(e.Lane)) throw new ArgumentException($"There is no lane \"{e.Lane}\".", nameof(entries));
            if (e.Intent == SceneIntent.Start && string.IsNullOrEmpty(e.Clip)) throw new ArgumentException($"The scene starts nothing on \"{e.Lane}\".", nameof(entries));
        }

        long at = grid.Next(horizon(), Quantize.Bar);
        for (int tries = 0; tries < Retries; tries++)
        {
            bool all = true;
            foreach (SceneEntry e in entries)
            {
                LaneState l = lanes[e.Lane];
                if (e.Intent == SceneIntent.Keep) continue;
                if (e.Intent == SceneIntent.Start && Holds(l, e.Clip!))
                {
                    Unqueue(e.Lane, l);
                    continue;
                }

                Unqueue(e.Lane, l);
                if (e.Intent == SceneIntent.Start && !player.IsReady(e.Lane, e.Clip!))
                {
                    l.Pending = e.Clip;
                    continue;
                }

                bool ok = e.Intent == SceneIntent.Start ? player.Start(e.Lane, e.Clip!, at) : StopAt(e.Lane, l, at);
                if (!ok)
                {
                    all = false;
                    break;
                }

                if (e.Intent == SceneIntent.Start) l.Queued = new Planned(e.Clip!, at, l.Playing is not null);
            }

            if (all) return at;
            foreach (SceneEntry e in entries) Unqueue(e.Lane, lanes[e.Lane]);   // one lane missed it: the whole scene goes to the next bar line
            at = grid.Next(at + 1, Quantize.Bar);
        }

        return at;
    }

    /// <summary>Stops a lane on the next point (a momentary lane at the horizon); returns the frame, or null when nothing plays or waits.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>The frame.</returns>
    public long? Stop(string lane)
    {
        Advance();
        LaneState l = Lane(lane);
        l.Pending = null;
        Unqueue(lane, l);
        if (l.Playing is null) return null;
        long at = l.Mode == LaneMode.Momentary ? horizon() : grid.Next(horizon(), LaunchOn);
        for (int tries = 0; tries < Retries && !StopAt(lane, l, at); tries++) at = grid.Next(at + 1, LaunchOn);
        return at;
    }

    /// <summary>Stops every lane on the first frame it can (at once, as the web's Stop all), and drops every queued and pending launch.</summary>
    public void StopAll()
    {
        Advance();
        foreach ((string name, LaneState l) in lanes)
        {
            l.Pending = null;
            Unqueue(name, l);
            if (l.Playing is not null) StopAt(name, l, horizon());
        }
    }

    /// <summary>Gets the clips that are heard now and not on their way out (lane and clip), for a restart.</summary>
    /// <returns>The clips.</returns>
    public IReadOnlyList<(string Lane, string Clip)> PlayingClips()
    {
        Advance();
        List<(string, string)> playing = [];
        foreach ((string name, LaneState l) in lanes)
        {
            if (l.Playing is { } p && l.StopAt is null) playing.Add((name, p.Clip));
        }

        return playing;
    }

    /// <summary>
    /// H4 (owner, 2026-11-26, "maybe"): the set starts again on a new transport. Every lane forgets what it played, queued and waited for; the clips given
    /// come in on the one frame (a clip whose sound is not there waits as pending), every other lane is silent from that frame. Nothing is reported as
    /// stopped: the capture is finished before a restart.
    /// </summary>
    /// <param name="at">The frame of the set bar 1 of the new transport is on.</param>
    /// <param name="clips">The clips that come in again (lane and clip).</param>
    public void Restart(long at, IEnumerable<(string Lane, string Clip)> clips)
    {
        ArgumentNullException.ThrowIfNull(clips);
        Dictionary<string, string> again = new(StringComparer.Ordinal);
        foreach ((string lane, string clip) in clips) again[lane] = clip;
        confirmed.Clear();
        foreach ((string name, LaneState l) in lanes)
        {
            l.Playing = null;
            l.Queued = null;
            l.StopAt = null;
            l.Pending = null;
            if (!again.TryGetValue(name, out string? clip))
            {
                player.Stop(name, at);   // silent from the new bar 1
                continue;
            }

            if (player.IsReady(name, clip) && player.Start(name, clip, at)) l.Queued = new Planned(clip, at, false);
            else l.Pending = clip;   // it comes in on the first point after it can
        }
    }

    /// <summary>Takes back the queued or pending launch of a lane; what plays plays on.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>Whether something was taken back.</returns>
    public bool CancelQueued(string lane)
    {
        Advance();
        LaneState l = Lane(lane);
        bool had = l.Queued is not null || l.Pending is not null;
        l.Pending = null;
        Unqueue(lane, l);
        return had;
    }

    /// <summary>
    /// Moves what was heard on: a queued start whose frame was heard plays, a stop or a one-shot's end that was heard ends the clip, and a pending clip
    /// that became ready is scheduled on the next point. Call it from the UI timer; every other call does it first.
    /// </summary>
    /// <returns>The events heard since the last call, in the order of their frames.</returns>
    public IReadOnlyList<LaneEvent> Tick()
    {
        Advance();
        if (confirmed.Count == 0) return [];
        LaneEvent[] events = [.. confirmed.OrderBy(e => e.Frame).ThenBy(e => e.Kind == LaneEventKind.Start ? 1 : 0)];
        confirmed.Clear();
        return events;
    }

    // moves what was heard on and keeps its events for the next Tick (every call does it first, so nothing heard is lost to the capture)
    private void Advance()
    {
        long now = heard();
        foreach ((string name, LaneState l) in lanes)
        {
            if (l.Playing is { } p && l.Mode == LaneMode.OneShot && p.Length > 0 && p.At + p.Length <= now && l.StopAt is null)
            {
                confirmed.Add(new LaneEvent(LaneEventKind.Stop, name, p.Clip, p.At + p.Length));   // a one-shot ends on its own
                l.Playing = null;
            }

            if (l.StopAt is { } stop && stop <= now)
            {
                if (l.Playing is { } was) confirmed.Add(new LaneEvent(LaneEventKind.Stop, name, was.Clip, stop));
                l.Playing = null;
                l.StopAt = null;
            }

            if (l.Queued is { } q && q.At <= now)
            {
                if (l.Playing is { } old) confirmed.Add(new LaneEvent(LaneEventKind.Stop, name, old.Clip, q.At));
                l.Playing = new Heard(q.Clip, q.At, player.LengthOf(name, q.Clip));
                l.Queued = null;
                confirmed.Add(new LaneEvent(LaneEventKind.Start, name, q.Clip, q.At));
            }

            if (l.Pending is { } waiting && l.Queued is null && player.IsReady(name, waiting))
            {
                l.Pending = null;
                Schedule(name, l, waiting, LaunchOn, null);
            }
        }
    }

    /// <summary>What a clip of a lane shows.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>The status.</returns>
    public ClipStatus StatusOf(string lane, string clip)
    {
        if (!lanes.TryGetValue(lane, out LaneState? l)) return ClipStatus.Ready;
        if (l.Pending == clip) return ClipStatus.Pending;
        if (l.Queued?.Clip == clip) return ClipStatus.Queued;
        return l.Playing?.Clip == clip && l.StopAt is null ? ClipStatus.Playing : ClipStatus.Ready;
    }

    /// <summary>The clip that is heard on a lane and the frame it started on, or null.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>The clip and its start.</returns>
    public (string Clip, long At)? PlayingOn(string lane) =>
        lanes.TryGetValue(lane, out LaneState? l) && l.Playing is { } p ? (p.Clip, p.At) : null;

    /// <summary>The clip that is queued on a lane and the frame it comes in on, or null (the countdown of a pad).</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>The clip and its frame.</returns>
    public (string Clip, long At)? QueuedOn(string lane) =>
        lanes.TryGetValue(lane, out LaneState? l) && l.Queued is { } q ? (q.Clip, q.At) : null;

    /// <summary>The length in frames of the clip that is heard on a lane (one lap), or 0.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>The frames.</returns>
    public long LapOf(string lane) => lanes.TryGetValue(lane, out LaneState? l) && l.Playing is { } p ? p.Length : 0;

    /// <summary>Gets whether anything plays, is queued or waits.</summary>
    public bool Busy => lanes.Values.Any(l => l.Playing is not null || l.Queued is not null || l.Pending is not null);

    private LaneState Lane(string name) =>
        lanes.TryGetValue(name, out LaneState? l) ? l : throw new ArgumentException($"There is no lane \"{name}\".", nameof(name));

    // the clip of a lane plays on, apart from a stop that only a queued replacement made (the web's holds)
    private static bool Holds(LaneState l, string clip) => l.Playing?.Clip == clip && l.StopAt is null;

    private long? Schedule(string lane, LaneState l, string clip, Quantize q, long? fixedAt)
    {
        long at = fixedAt ?? grid.Next(horizon(), q);
        for (int tries = 0; tries < Retries; tries++)
        {
            if (player.Start(lane, clip, at))
            {
                l.Queued = new Planned(clip, at, l.Playing is not null);
                return at;
            }

            at = grid.Next(at + 1, q);
        }

        return null;
    }

    private bool StopAt(string lane, LaneState l, long at)
    {
        if (!player.Stop(lane, at)) return false;
        l.StopAt = at;
        return true;
    }

    private void Unqueue(string lane, LaneState l)
    {
        if (l.Queued is null && l.StopAt is null) return;
        if (l.StopAt is { } s && s <= heard()) return;   // a stop that was heard is not taken back (Tick ends the clip)
        player.Withdraw(lane);
        l.Queued = null;
        l.StopAt = null;
    }

    private sealed class LaneState
    {
        public LaneMode Mode { get; set; }

        public Heard? Playing { get; set; }

        public Planned? Queued { get; set; }

        public long? StopAt { get; set; }

        public string? Pending { get; set; }
    }

    private sealed record Planned(string Clip, long At, bool Replaces);

    private sealed record Heard(string Clip, long At, long Length);
}
