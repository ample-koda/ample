using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

// New music while it plays (plan/tracker/PRODUCT-ENGINE.md section 7). The player of the new music walks to a frame just ahead of what is played, from the last state that both
// have in common; there every output of the block goes over to it at one frame. Up to the first difference the two are the same sound, so a change ahead is not heard as a change.
internal sealed partial class TrackerTiles
{
    private long change;

    /// <summary>Tests: called when the players of an edit are ready, before they take over.</summary>
    internal Action? BeforeSwap { get; set; }

    /// <summary>Whether this block can go on as another version of its music: the same bars, clock and lanes.</summary>
    /// <param name="next">The version.</param>
    /// <returns>True when <see cref="Change"/> can do it.</returns>
    public bool Follows(TrackerPrepared next)
    {
        TrackerPrepared now = Prepared;
        return now.Places.Restart == next.Places.Restart && now.Places.Frames == next.Places.Frames && now.Places.Parts.SequenceEqual(next.Places.Parts)
            && now.Settings.Clock == next.Settings.Clock && TrackerLiveRack.KeyOf(now) == TrackerLiveRack.KeyOf(next)
            && now.Settings.Routing.LaneItems.Count == next.Settings.Routing.LaneItems.Count
            && now.Settings.Routing.LaneItems.Keys.All(k => next.Settings.Routing.LaneItems.ContainsKey(k) && now.Settings.Routing.IsWhole(k) == next.Settings.Routing.IsWhole(k));
    }

    /// <summary>
    /// Goes on as another version of the music. It works on the calling thread (never the audio thread); the readers play on meanwhile. An edit that began later wins: this one
    /// then changes nothing.
    /// </summary>
    /// <param name="next">The block after the edit.</param>
    /// <param name="token">Ends the work; nothing is changed then.</param>
    /// <returns>What came of it.</returns>
    public TrackerEditOutcome Change(TrackerPrepared next, CancellationToken token)
    {
        long mine = Interlocked.Increment(ref change);
        TrackerValues was = Volatile.Read(ref values), to = TrackerValues.Of(next);
        if (was.Key == to.Key) return TrackerEditOutcome.Same;
        if (!Follows(next)) return TrackerEditOutcome.Other;
        bool Over() => Interlocked.Read(ref change) != mine;

        Ring[] played;
        lock (table) played = [.. rings.Where(r => r.Readers > 0)];
        Dictionary<Ring, TrackerRun> ready = [];
        foreach (Ring ring in played)
        {
            if (ring.Follow(next, Over, token) is not { } run) return TrackerEditOutcome.Overtaken;
            ready[ring] = run;
        }

        BeforeSwap?.Invoke();
        token.ThrowIfCancellationRequested();
        lock (table)
        {
            if (Over()) return TrackerEditOutcome.Overtaken;
            if (!ReferenceEquals(values, was)) return TrackerEditOutcome.Other;   // a knob was turned in between: the chain is made again, with both
            Volatile.Write(ref values, to);
            rings.RemoveAll(r => r.Readers == 0);
            foreach (Ring ring in rings) ring.Swap(ready.GetValueOrDefault(ring), token);
            states?.Keep((of, frame) => Shares(of, next, frame));
            return TrackerEditOutcome.Taken;
        }
    }

    /// <summary>
    /// Makes a state of another version of the music at a frame, for the players that take over these states (<see cref="Inherit"/>): the jump to that frame is then a short one.
    /// Nothing changes for the readers.
    /// </summary>
    /// <param name="next">The version.</param>
    /// <param name="frame">The frame of the block.</param>
    /// <param name="token">Ends the work.</param>
    public void Prepare(TrackerPrepared next, long frame, CancellationToken token)
    {
        if (states is not { } keep || !Follows(next)) return;
        TrackerRun run = new(next);
        Walk(run, frame, static () => false, token);
        if (frame > 0) keep.Add(frame, run.SaveState(), next);
    }

    /// <summary>Takes over the states of the block as it was before an edit, as far as they are states of this one too.</summary>
    /// <param name="before">The players of the block before the edit.</param>
    public void Inherit(TrackerTiles before)
    {
        if (states is not { } mine || before.states is not { } old || !before.Follows(Prepared)) return;
        TrackerPrepared now = Prepared;
        foreach ((long frame, long[] state, TrackerPrepared? of) in old.All())
        {
            if (Shares(of, now, frame)) mine.Add(frame, state, of);
        }
    }

    // walks from the nearest state it may use
    private bool Walk(TrackerRun run, long goal, Func<bool> over, CancellationToken token)
    {
        if (!run.SkipTo(goal) && Nearest(run.Prepared, goal) is { } near && (run.Position > goal || near.Frame > run.Position)) Stand(run, near);
        if (run.Position > goal) run.SkipTo(0);
        int step = Math.Max(Tile, run.Prepared.Settings.Clock.Rate);
        while (run.Position < goal)
        {
            token.ThrowIfCancellationRequested();
            if (over()) return false;
            long count = Math.Min(step, goal - run.Position);
            run.Advance(count, token);
            Interlocked.Add(ref walked, count);
            if (states is { } keep && keep.Wants(run.Position)) keep.Add(run.Position, run.SaveState(), run.Prepared);
        }

        return true;
    }

    private (long Frame, long[] State, TrackerPrepared? Of)? Nearest(TrackerPrepared plays, long frame) => states?.At(frame, (of, at) => Shares(of, plays, at));

    // a state of the block itself, or of the one before an edit
    private static bool Stand(TrackerRun run, (long Frame, long[] State, TrackerPrepared? Of) near)
    {
        try
        {
            if (near.Of is null || ReferenceEquals(near.Of, run.Prepared)) run.RestoreState(near.State);
            else run.AdoptState(near.State, near.Of);
            return true;
        }
        catch (AmpleException)
        {
            return false;   // the core refuses it: the walk begins earlier, the sound is the same
        }
    }

    private readonly Lock shared = new();
    private readonly List<(TrackerPlan From, TrackerPlan To, long Until)> differences = [];

    // whether a state of one version at a frame of the block is a state of another version too
    private bool Shares(TrackerPrepared? of, TrackerPrepared now, long frame)
    {
        if (of is null || ReferenceEquals(of, now)) return true;
        if (of.Places.Restart != now.Places.Restart || !of.Places.Parts.SequenceEqual(now.Places.Parts)) return false;
        return ModuleFrame(now.Places, frame) <= SameUntil(of.PlanAt(frame), now.PlanAt(frame));
    }

    private long SameUntil(TrackerPlan from, TrackerPlan to)
    {
        lock (shared)
        {
            foreach ((TrackerPlan From, TrackerPlan To, long Until) known in differences)
            {
                if (ReferenceEquals(known.From, from) && ReferenceEquals(known.To, to)) return known.Until;
            }

            long until = TrackerPlan.SameUntil(from, to);
            if (differences.Count >= 64) differences.RemoveRange(0, 32);
            differences.Add((from, to, until));
            return until;
        }
    }

    /// <summary>The frame of the module that sounds at a frame of the block.</summary>
    /// <param name="places">Where the block sounds.</param>
    /// <param name="frame">The frame of the block.</param>
    /// <returns>The frame of the module.</returns>
    internal static long ModuleFrame(TrackerPlaces places, long frame)
    {
        if (!places.Restart) return frame;
        long start = 0;
        for (int i = 0; i < places.Parts.Count && places.Parts[i].Start <= frame; i++) start = places.Parts[i].Start;
        return frame - start;
    }

    private bool Held(TrackerPlayer player)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i] >= 0 && ReferenceEquals(keyOf[i], player)) return true;
        }

        return false;
    }

    private sealed partial class Ring
    {
        private const int MostTails = 4;

        private readonly List<(TrackerRun Run, long Until)> tails = [];
        private float[]?[]? other;
        private TrackerRun? coming;   // the player of the new music; it stands at comingAt and plays from there
        private long comingAt;
        private TrackerRun? leaving;   // the one before it, heard less and less from leftAt
        private long leftAt;

        private TrackerGrip? grip, comingGrip, leavingGrip;   // what the players have of the plugins, when the block has some
        private long ends = long.MaxValue;   // where a player that began in the middle has nothing more to play
        private long comingEnds;
        private (TrackerRun Run, TrackerGrip Grip, long Ends)? offered;   // the newest player that FollowLive made

        private int Fade => Math.Max(1, run.Prepared.Settings.Clock.Rate / 100);

        /// <summary>A player of the new music just ahead of this one; null when a newer edit came.</summary>
        public TrackerRun? Follow(TrackerPrepared next, Func<bool> over, CancellationToken token)
        {
            if (tiles.rack is { } plugins) return FollowLive(plugins, next, over, token);
            TrackerRun fresh = new(next);
            lock (gate)
            {
                // the change lies ahead: the state it stands in is one of the new music too, and no walk is needed
                if (!aimed && !stale && tiles.Shares(run.Prepared, next, to) && !ReferenceEquals(run.Prepared, next)) Stand(fresh, (to, run.SaveState(), run.Prepared));
            }

            // it plays on meanwhile, so the walk is done again over what it played, each time shorter
            for (int turn = 0; turn < 8; turn++)
            {
                if (!tiles.Walk(fresh, Volatile.Read(ref to) + (2 * Tile), over, token)) return null;
                if (fresh.Position >= Volatile.Read(ref to)) return fresh;
            }

            return fresh;   // Swap walks the last bit while the reader waits
        }

        /// <summary>Goes over to the player of the new music where that stands; null: it goes there itself at the next read (a reader that came just now).</summary>
        public void Swap(TrackerRun? fresh, CancellationToken token)
        {
            lock (gate)
            {
                Array.Clear(saved);
                if (aimed || fresh is null || (tiles.rack is not null && !ReferenceEquals(offered?.Run, fresh)))
                {
                    // it has not begun, or nobody made a player for it: its frames stay and it walks from the nearest state
                    stale = aimed = true;
                    restore = null;
                    return;
                }

                // no token for these two: the edit is taken by now and the other players of the block go over too, so this one may not stop halfway; it is a few tiles
                if (fresh.Position < to) fresh.Advance(to - fresh.Position, CancellationToken.None);
                if (leaving is not null && fresh.Position < leftAt + Fade) fresh.Advance(leftAt + Fade - fresh.Position, CancellationToken.None);
                other ??= new float[TrackerRun.Outputs][];
                if (offered is { } offer && ReferenceEquals(offer.Run, fresh)) (comingGrip, comingEnds) = (offer.Grip, offer.Ends);
                offered = null;
                coming = fresh;
                // with plugins it waits a little behind the place: the last frames it walks with what the plugins gave the player before it
                comingAt = fresh.Position + (tiles.rack?.Lag ?? 0);
            }
        }

        // the frames that can be played in one go; at the frame of a new player it goes over
        private int Turn(int count)
        {
            if (leaving is not null && to >= leftAt + Fade) leaving = null;
            if (coming is not { } next) return count;
            if (to < comingAt) return (int)Math.Min(count, comingAt - to);
            if (tiles.rack is { } plugins && comingGrip is { } takes)
            {
                // no token: the audio of this turn waits for it, and it is the few frames that the player stood behind
                next.Advance(to - next.Position, CancellationToken.None);
                if (grip is { } had) plugins.Hand(had, takes);
                leavingGrip = grip;
                grip = takes;
                comingGrip = null;
                ends = comingEnds;
            }

            // up to the first difference they are the same sound: nothing to fade
            bool same = !stale && tiles.Shares(run.Prepared, next.Prepared, to);
            if (tiles.Held(run.Player))
            {
                // a key that is held sounds on in the old player, whose music goes silent
                for (int channel = 1; channel <= run.Prepared.Loaded.Module.Channels.Length; channel++) run.Player.SetMute(channel, true);
                if (tails.Count >= MostTails) tails.RemoveAt(0);
                tails.Add((run, long.MaxValue));
                if (leavingGrip is { } alone) alone.Way = TrackerGripWay.Alone;   // else the plugins are heard twice
                leaving = null;
                leftAt = to;
                fading = true;
            }
            else
            {
                leaving = same ? null : run;
                leftAt = to;
                fading = !same;
            }

            run = next;
            coming = null;
            stale = false;
            return count;
        }

        private bool fading;   // the new player comes in over Fade frames from leftAt

        // the player before an edit goes out while the new one comes in: out = new * k / F + old * (F - k) / F; and the keys that are still held on older ones
        private void Blend(int count)
        {
            if (!fading && tails.Count == 0) return;
            if (fading)
            {
                int fade = Fade, begun = (int)(to - leftAt), n = Math.Min(count, fade - begun);
                if (n > 0)
                {
                    bool old = leaving is not null;
                    if (old) Other(leaving!, n);
                    for (int o = 0; o < data.Length; o++)
                    {
                        if (data[o] is null || fresh[o] is not { } into) continue;
                        for (int f = 0; f < n; f++)
                        {
                            double k = (begun + f) / (double)fade;
                            into[2 * f] = (float)((into[2 * f] * k) + (old ? other![o]![2 * f] * (1 - k) : 0));
                            into[(2 * f) + 1] = (float)((into[(2 * f) + 1] * k) + (old ? other![o]![(2 * f) + 1] * (1 - k) : 0));
                        }
                    }
                }

                if (begun + count >= fade)
                {
                    fading = false;
                    leaving = null;
                }
            }

            for (int i = tails.Count - 1; i >= 0; i--)
            {
                (TrackerRun tail, long until) = tails[i];
                if (until == long.MaxValue && !tiles.Held(tail.Player)) tails[i] = (tail, until = to + (2L * tail.Prepared.Settings.Clock.Rate));   // the release of its instrument
                if (to >= until)
                {
                    tails.RemoveAt(i);
                    continue;
                }

                Other(tail, count);
                for (int o = 0; o < data.Length; o++)
                {
                    if (data[o] is null || fresh[o] is not { } into) continue;
                    float[] more = other![o]!;
                    for (int s = 0; s < 2 * count; s++) into[s] += more[s];
                }
            }
        }

        // a player with plugins begins at the row that sounds at the place, and has the plugins from that row on
        private bool Near(TrackerLiveRack plugins, Func<bool> closed)
        {
            if (!plugins.Wait(closed)) return false;
            (run, grip, ends) = Begin(plugins, tiles.Prepared, to);
            coming = leaving = null;
            comingGrip = leavingGrip = null;
            tails.Clear();
            stale = fading = false;
            restore = null;
            plugins.Take(grip, begins: run.Prepared.Places.Restart);
            // the rest of the row, or a module that has no rows to begin at
            // no token: a row at most
            if (!run.SkipTo(to)) run.Advance(to - run.Position, CancellationToken.None);
            aimed = false;
            return true;
        }

        private static (TrackerRun Run, TrackerGrip Grip, long Ends) Begin(TrackerLiveRack plugins, TrackerPrepared whole, long frame)
        {
            TrackerPrepared plays = TrackerNear.Of(whole, frame) ?? whole;
            bool near = !ReferenceEquals(plays, whole);
            long start = near ? plays.Places.Parts[0].Start : 0, end = near ? plays.Places.Parts[0].End : long.MaxValue;
            if (near && !whole.Places.Parts.Any(p => p.Start >= end)) end = long.MaxValue;
            TrackerGrip grip = plugins.Grip(whole, near ? ModuleFrame(whole.Places, start) : 0);
            grip.Plan = whole.PlanAt(start);
            return (new TrackerRun(plays, grip) { Turns = plan => grip.Plan = plan }, grip, end);
        }

        // the player of the new music begins at the row where the one that plays began, and hears the plugins without having them
        private TrackerRun? FollowLive(TrackerLiveRack plugins, TrackerPrepared next, Func<bool> over, CancellationToken token)
        {
            long began;
            lock (gate)
            {
                if (aimed) return new TrackerRun(next);   // it has not begun: Swap lets it begin with the new music
                began = run.Prepared.Places.Parts.Count > 0 ? run.Prepared.Places.Parts[0].Start : 0;
            }

            (TrackerRun fresh, TrackerGrip hold, long end) = Begin(plugins, next, began);
            for (int turn = 0; turn < 8 && (turn == 0 || fresh.Position < Volatile.Read(ref to)); turn++)
            {
                if (!tiles.Walk(fresh, Volatile.Read(ref to) + (2 * Tile), over, token)) return null;
            }

            lock (gate) offered = (fresh, hold, end);
            return fresh;
        }

        private void Other(TrackerRun old, int count)
        {
            for (int o = 0; o < data.Length; o++)
            {
                if (data[o] is not null) other![o] ??= new float[2 * Tile];
            }

            old.Render(other, count);
        }
    }
}

/// <summary>What came of an edit of a tracker that plays.</summary>
public enum TrackerEditOutcome
{
    /// <summary>It plays the new music.</summary>
    Taken,

    /// <summary>Nothing that sounds is different.</summary>
    Same,

    /// <summary>A newer edit came first; nothing was changed.</summary>
    Overtaken,

    /// <summary>It cannot go on with it (other bars, lanes or a knob in between): the chain is made again.</summary>
    Other,
}
