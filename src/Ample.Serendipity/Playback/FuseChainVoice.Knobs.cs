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
            if (make(played) is not ISeekableInstrument fresh || !played.Renote(fresh)) return false;
            if (notes is not null) played.Notes = notes;
            any = true;
        }

        if (any) HearSoon(block);
        return any;
    }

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
        foreach (InstrumentInput place in places)
        {
            if (make(place, place.Instrument) is not { } fresh) return false;
            made.Add((place, fresh));
        }

        foreach ((InstrumentInput place, IStreamingInstrument twin) in made)
        {
            if (!place.Retune(twin)) return false;
        }

        HearSoon(block);
        return true;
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
            if (now is null || (v != this && now.Effect.LatencyFrames != fresh.LatencyFrames)) return false;
            any |= v.RetuneWhenKnown(node.Name, fresh, ahead, () => FuseBranch.MarkHot(Branches(), [node.Name]));
        }

        if (any) HearSoon(node.Name);
        return any;
    }

    // the turns that wait for their running counts, by block
    private readonly Dictionary<string, WaitingTurn> waitingTurns = new(StringComparer.Ordinal);

    /// <summary>A twin that is worked out, and the newest one that came meanwhile.</summary>
    private sealed class WaitingTurn
    {
        public (IStreamingEffect Fresh, PlacesAhead Ahead)? Next { get; set; }
    }

    /// <summary>
    /// Retunes a block once the running counts of its new twin reach the place that is heard; until then the block plays on as it was. While a value is
    /// dragged the twin that is worked out is heard when it is ready, and then the newest one: the ones between are left out.
    /// </summary>
    private bool RetuneWhenKnown(string block, IStreamingEffect fresh, PlacesAhead ahead, Action heard)
    {
        bool Known(PlacesAhead counts) => counts.Reach(Own(Interlocked.Read(ref lastFrame)));
        WaitingTurn mine = new();
        lock (waitingTurns)
        {
            if (Known(ahead))
            {
                waitingTurns.Remove(block);
                return Retune(block, fresh);
            }

            if (Array.FindIndex(Volatile.Read(ref stages), s => s.Block == block) < 0) return false;
            if (waitingTurns.TryGetValue(block, out WaitingTurn? waiting))
            {
                waiting.Next = (fresh, ahead);
                return true;
            }

            waitingTurns[block] = mine;
        }

        async Task Later()
        {
            (IStreamingEffect Fresh, PlacesAhead Ahead) now = (fresh, ahead);
            while (true)
            {
                now.Ahead.Ask();
                long until = Environment.TickCount64 + 30_000;   // a hang limit: the twin then walks there itself
                while (!Known(now.Ahead) && Environment.TickCount64 < until) await Task.Delay(5).ConfigureAwait(false);
                bool more;
                lock (waitingTurns)
                {
                    if (waitingTurns.GetValueOrDefault(block) != mine) return;   // a turn that had to wait for nothing went before it
                    Retune(block, now.Fresh);
                    more = mine.Next is not null;
                    if (mine.Next is { } next) (now, mine.Next) = (next, null);
                    else waitingTurns.Remove(block);
                }

                heard();
                if (!more) return;
            }
        }

        // fire-and-forget-ok: it only waits and hands the twin over; nothing in it throws
        _ = Later();
        return true;
    }
}
