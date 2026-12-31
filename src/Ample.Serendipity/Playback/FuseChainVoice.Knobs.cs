using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The knobs of a whole tree: a block that runs live in a mixer input, a send or a key takes new values as one on the main chain does.</summary>
public sealed partial class FuseChainVoice
{
    /// <summary>Makes the twin of one of this voice's live blocks from new values, as it was made at the start (its rate, channels, timing, plan).</summary>
    /// <param name="node">The block as it is now.</param>
    /// <param name="values">Its values.</param>
    /// <param name="channelMode">Its channel mode.</param>
    /// <returns>The twin, or null when these values have none.</returns>
    internal delegate IStreamingEffect? Maker(BlockNode node, Func<string, string> values, string channelMode);

    /// <summary>Gets how this voice's own live blocks are made again, by block.</summary>
    internal Dictionary<string, Maker> Makers { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets what was turned in this tree, for the branches that come into it later (Pulse), or null.</summary>
    internal TreeTurns? Turns { get; init; }

    /// <summary>Gets this voice and every voice under it: mixer and send inputs, keys, shared and late branches.</summary>
    /// <returns>The voices, each once.</returns>
    internal IReadOnlyList<FuseChainVoice> Tree()
    {
        List<FuseChainVoice> all = [];
        void Walk(FuseChainVoice v)
        {
            if (all.Contains(v)) return;
            all.Add(v);
            IFuseInput feeds = v.input is PlacedInput placed ? placed.Inner : v.input;
            if (feeds is SwapInput swap) Walk(swap.Current);
            foreach (FuseChainVoice under in (feeds as IBranched)?.Voices ?? []) Walk(under);
            if (SharedBranch.Under(v) is { } shared) Walk(shared.Branch);
            foreach (Stage s in Volatile.Read(ref v.stages))
            {
                if (s.Key is { } key) Walk(key);
            }
        }

        Walk(this);
        return all;
    }

    /// <summary>Gives every place the instrument of a block plays live in this tree an instrument with new notes (any thread).</summary>
    /// <param name="block">The instrument's block.</param>
    /// <param name="make">Makes one from the one that plays there now (each place needs its own); null when there is no twin.</param>
    /// <param name="notes">The new notes (kept with the instrument, so a knob makes its twin from them).</param>
    /// <returns>False when the block plays nowhere live, or its twin cannot start inside its take: the tree is then made again.</returns>
    internal bool Renote(string block, Func<InstrumentInput, IStreamingInstrument?> make, byte[]? notes = null)
    {
        if (FollowedBy(block)) return false;
        bool any = false;
        foreach (FuseChainVoice v in Tree())
        {
            if (v.SourceBlock != block || (v.input is PlacedInput placed ? placed.Inner : v.input) is not InstrumentInput played) continue;
            if (make(played) is not ISeekableInstrument fresh) return false;
            lock (newTwins)
            {
                if (!played.Renote(fresh)) return false;
                if (notes is not null) played.Notes = notes;
            }

            any = true;
        }

        if (any) HearSoon(block);
        return any;
    }

    private readonly Lock newTwins = new();   // new notes and new values come from two threads; the playing thread takes no lock for them

    // whether a synth 2.0 in this tree follows a key made from the block: its key take would stay the old one, so the tree is made again
    private bool FollowedBy(string block) =>
        Tree().Any(v => (v.input is PlacedInput placed ? placed.Inner : v.input) is InstrumentInput { KeyReads: { } reads } && reads.Contains(block));

    /// <summary>Gets every place of this tree where an instrument plays live, with the name of its block.</summary>
    /// <returns>The places.</returns>
    internal IReadOnlyList<(string Block, InstrumentInput Played)> InstrumentInputs() =>
        [.. Tree().Select(v => (Block: v.SourceBlock ?? string.Empty, Played: (v.input is PlacedInput placed ? placed.Inner : v.input) as InstrumentInput))
            .Where(p => p.Block.Length > 0 && p.Played is not null).Select(p => (p.Block, p.Played!))];

    /// <summary>Gets the names of the instruments that play live in this tree (not from their take): a knob on one of them is turned while it plays.</summary>
    /// <returns>The block names.</returns>
    internal HashSet<string> LiveInstruments()
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (FuseChainVoice v in Tree())
        {
            if (v.SourceBlock is { } name && (v.input is PlacedInput placed ? placed.Inner : v.input) is InstrumentInput) names.Add(name);
        }

        return names;
    }

    /// <summary>The live instruments of the tree that are close to their take and not equal to it: the trackers whose plugins play live.</summary>
    /// <returns>The names of the blocks.</returns>
    internal HashSet<string> NearInstruments()
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (FuseChainVoice v in Tree())
        {
            if (v.SourceBlock is { } name && (v.input is PlacedInput placed ? placed.Inner : v.input) is InstrumentInput played
                && Ample.Audio.Tracker.TrackerLive.IsApproximate(played.Instrument)) names.Add(name);
        }

        return names;
    }

    /// <summary>
    /// Gives every place an instrument plays live in this tree a twin of its new values (plan/pulse-live P2; any thread but the audio thread): the twin is made
    /// from the notes that place plays, and takes over at its next buffer (the sounding notes go on) or fades in. No build, no new tree.
    /// </summary>
    /// <param name="block">The instrument's block.</param>
    /// <param name="make">Makes a twin of the new values from a place (its notes and key) and the twin that plays there; null when the values have no twin.</param>
    /// <returns>False when the block plays nowhere live, or a place cannot take the twin (no twin, other channels or length): the tree is then made again.</returns>
    internal bool RetuneInstrument(string block, Func<InstrumentInput, IStreamingInstrument, IStreamingInstrument?> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        IReadOnlyList<InstrumentInput> places = PlacesOf(block);
        if (places.Count == 0) return false;
        List<(InstrumentInput Place, IStreamingInstrument Twin)> made = [];
        while (true)
        {
            made.Clear();
            byte[]?[] notes = [.. places.Select(p => p.Notes)];
            foreach (InstrumentInput place in places)
            {
                if (make(place, place.Instrument) is not { } fresh) return Unheard(0);
                made.Add((place, fresh));
            }

            lock (newTwins)
            {
                // new notes came in while the twins were made: these have the old ones, so they are made again
                if (places.Where((p, i) => !ReferenceEquals(p.Notes, notes[i])).Any())
                {
                    Unheard(0);
                    continue;
                }

                for (int i = 0; i < made.Count; i++)
                {
                    if (!made[i].Place.Retune(made[i].Twin)) return Unheard(i);
                }

                break;
            }
        }

        HearSoon(block);
        return true;

        // a twin that no place takes is closed: one of speech goes on working out its take otherwise
        bool Unheard(int first)
        {
            foreach ((_, IStreamingInstrument twin) in made.Skip(first)) (twin as IDisposable)?.Dispose();
            return false;
        }
    }

    /// <summary>The places where an instrument plays live in this tree (any thread but the audio thread).</summary>
    /// <param name="block">The instrument's block.</param>
    /// <returns>The places; none when a key that the tree follows is made from the block, because its take would stay the old one.</returns>
    internal IReadOnlyList<InstrumentInput> PlacesOf(string block)
    {
        if (FollowedBy(block)) return [];
        List<InstrumentInput> places = [];
        foreach (FuseChainVoice v in Tree())
        {
            if (v.SourceBlock == block && (v.input is PlacedInput placed ? placed.Inner : v.input) is InstrumentInput played) places.Add(played);
        }

        return places;
    }

    /// <summary>Makes the rings ahead of a block short, so that what it plays now is heard soon; what a source played ahead of it for another order is played again.</summary>
    /// <param name="block">The block.</param>
    internal void HearSoon(string block)
    {
        FuseBranch.MarkHot(Branches(), [block]);
        foreach (FuseChainVoice v in Tree())
        {
            if ((v.input is PlacedInput placed ? placed.Inner : v.input) is TimeSource turned) turned.Changed(block);
        }
    }

    /// <summary>
    /// Hands changed plugin parameters to the plugin-instrument twin of a block wherever it plays in this tree (any thread but the audio thread): no new twin and no
    /// new plugin process; every place gets them, in the order they are given.
    /// </summary>
    /// <param name="block">The instrument's block.</param>
    /// <param name="values">The wire key and the value of each changed parameter.</param>
    /// <returns>False when the block plays nowhere live, a place has a twin that takes no parameters, or a change was dropped: the tree or the twin is made again.</returns>
    internal bool TurnPlugin(string block, IReadOnlyList<(string Key, double Value)> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        bool any = false;
        foreach (FuseChainVoice v in Tree())
        {
            if (v.SourceBlock != block || (v.input is PlacedInput placed ? placed.Inner : v.input) is not InstrumentInput played) continue;
            foreach ((string key, double value) in values)
            {
                if (!played.SetParam(key, value)) return false;
            }

            any = true;
        }

        if (any) HearSoon(block);
        return any;
    }

    /// <summary>
    /// Turns the knobs of one live block wherever it runs in the tree under this voice (any thread but the audio thread). The echo that rings goes on; a ring
    /// ahead of the block is made short, so the turn is heard soon.
    /// </summary>
    /// <param name="node">The block as it is now.</param>
    /// <param name="values">Its values.</param>
    /// <param name="channelMode">Its channel mode.</param>
    /// <returns>False when the block runs nowhere live, or a place under the top cannot take these values while it plays.</returns>
    internal bool Turn(BlockNode node, Func<string, string> values, string channelMode)
    {
        Turns?.Keep(node, values, channelMode);   // first: a branch that is made meanwhile finds it
        bool any = false;
        foreach (FuseChainVoice v in Tree())
        {
            if ((v.input is PlacedInput placed ? placed.Inner : v.input) is MixSource mix && mix.Name == node.Name)
            {
                mix.Turn(node, values);   // its levels are applied after the rings: no ring to shorten
                any = true;
                continue;
            }

            if ((v.input is PlacedInput held ? held.Inner : v.input) is SendSource send && send.Name == node.Name)
            {
                send.Turn(node, values);
                any = true;
                continue;
            }

            if (!v.Makers.TryGetValue(node.Name, out Maker? make)) continue;
            if (StreamingEffects.WithPlaces(() => make(node, values, channelMode), out PlacesAhead ahead) is not { } fresh) return false;
            // under the top the branches are lined up by their look-ahead: a turn that changes it needs the tree made again
            Stage? now = Array.Find(Volatile.Read(ref v.stages), s => s.Block == node.Name);
            if (now is null || (v != this && now.Effect.LatencyFrames != fresh.LatencyFrames))
            {
                Unused(fresh);   // made and not handed over
                return false;
            }

            any |= v.RetuneWhenKnown(node.Name, fresh, ahead, () => FuseBranch.MarkHot(Branches(), [node.Name]), TurnNotHeard);
        }

        if (any) HearSoon(node.Name);
        return any;
    }

    // the turns that wait for their running counts, by block
    private readonly Dictionary<string, WaitingTurn> waitingTurns = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets who is told that a turn is not heard (the block, and why): the running counts of its twin are not worked out any further, so the block
    /// plays on as it was. Set on the top voice; called on another thread.
    /// </summary>
    internal Action<string, string>? TurnNotHeard { get; set; }

    /// <summary>How long a twin waits for counts of which no further place is worked out, in milliseconds; a count that comes nearer is waited for.</summary>
    internal static int StandStillMs { get; set; } = 30_000;

    // closes a twin that is never handed over
    private static void Unused(IStreamingEffect twin) => (twin as IDisposable)?.Dispose();

    /// <summary>A twin that is worked out, and the newest one that came meanwhile.</summary>
    private sealed class WaitingTurn
    {
        public (IStreamingEffect Fresh, PlacesAhead Ahead)? Next { get; set; }
    }

    /// <summary>
    /// Retunes a block once the running counts of its new twin reach the place that is heard; until then the block plays on as it was. While a value is
    /// dragged the twin that is worked out is heard when it is ready, and then the newest one: the ones between are left out.
    /// </summary>
    /// <remarks>
    /// The twin is handed to the audio thread only when its counts are known there: a twin whose counts are not walks from the last known place in its first
    /// buffer, on the audio thread (late in a long song that is minutes of sound). When they will not come (a count that threw, counts that stand still, a
    /// block that left the chain) the turn is given up: the block plays on as it was and <paramref name="notHeard"/> is told why.
    /// </remarks>
    private bool RetuneWhenKnown(string block, IStreamingEffect fresh, PlacesAhead ahead, Action heard, Action<string, string>? notHeard = null)
    {
        bool Known(PlacesAhead counts) => counts.Reach(Own(Interlocked.Read(ref lastFrame)));
        WaitingTurn mine = new();
        // a twin that is not handed over is closed, after the lock is left: closing one with a host of its own can take a while, and a turn on the
        // thread of the window takes the same lock
        IStreamingEffect? unused = null;
        bool? done = null;
        lock (waitingTurns)
        {
            if (Known(ahead))
            {
                waitingTurns.Remove(block);
                done = Retune(block, fresh);
                if (done == false) unused = fresh;
            }
            else if (Array.FindIndex(Volatile.Read(ref stages), s => s.Block == block) < 0)
            {
                (done, unused) = (false, fresh);
            }
            else if (waitingTurns.TryGetValue(block, out WaitingTurn? waiting))
            {
                unused = waiting.Next?.Fresh;   // never heard: the newer turn goes in its place
                waiting.Next = (fresh, ahead);
                done = true;
            }
            else
            {
                waitingTurns[block] = mine;
            }
        }

        if (unused is not null) Unused(unused);
        if (done is { } answer) return answer;

        async Task Later()
        {
            (IStreamingEffect Fresh, PlacesAhead Ahead) now = (fresh, ahead);
            while (true)
            {
                now.Ahead.Ask();
                long seen = now.Ahead.Done, least = long.MaxValue, until = Environment.TickCount64 + StandStillMs;
                string? gaveUp = null;
                while (gaveUp is null && !Known(now.Ahead))
                {
                    // it comes nearer when fewer places are still to come: a long song takes its time. Places that come while the song runs on as fast
                    // do not bring it nearer, and would be waited for without an end
                    long behind = now.Ahead.Behind(Own(Interlocked.Read(ref lastFrame)));
                    if (behind < least) (least, seen, until) = (behind, now.Ahead.Done, Environment.TickCount64 + StandStillMs);
                    if (now.Ahead.Fault is { } fault) gaveUp = "its running counts could not be worked out (" + fault + ")";
                    else if (Array.FindIndex(Volatile.Read(ref stages), s => s.Block == block) < 0) gaveUp = "the block is not in the chain any more";
                    else if (Environment.TickCount64 >= until)
                    {
                        gaveUp = now.Ahead.Done == seen ? "its running counts stand still" : "its running counts do not catch up with the song";
                    }
                    else await Task.Delay(5).ConfigureAwait(false);
                }

                bool more, passed;
                IStreamingEffect? left = null, never = null;
                lock (waitingTurns)
                {
                    passed = waitingTurns.GetValueOrDefault(block) != mine;   // a turn that had to wait for nothing went before it
                    if (passed) (left, never, more) = (now.Fresh, mine.Next?.Fresh, false);
                    else
                    {
                        // a twin that is not handed over is closed: one with a thread or a host of its own (a plugin effect) must not wait for the collector
                        if (gaveUp is not null || !Retune(block, now.Fresh)) left = now.Fresh;
                        more = mine.Next is not null;
                        if (mine.Next is { } next) (now, mine.Next) = (next, null);
                        else waitingTurns.Remove(block);
                    }
                }

                if (left is not null) Unused(left);
                if (never is not null) Unused(never);
                if (passed) return;
                if (gaveUp is null) heard();
                else notHeard?.Invoke(block, gaveUp);
                if (!more) return;
            }
        }

        async Task Told()
        {
            try
            {
                await Later().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // whatever a twin throws: the block must take the next turn, and the person hears that this one is not heard
            catch (Exception ex)
#pragma warning restore CA1031
            {
                IStreamingEffect? never = null;
                lock (waitingTurns)
                {
                    if (waitingTurns.GetValueOrDefault(block) == mine)
                    {
                        waitingTurns.Remove(block);   // else every later turn of the block waits behind this one for good
                        never = mine.Next?.Fresh;
                    }
                }

                LiveFault.Tell("The turn of " + block + " is not heard", ex);
                notHeard?.Invoke(block, ex.GetType().Name + ": " + ex.Message);
                if (never is not null) Unused(never);
            }
        }

        // fire-and-forget-ok: it only waits and hands the twin over; what it throws is told
        _ = Told();
        return true;
    }
}
