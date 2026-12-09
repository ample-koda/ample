using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Stairway.Playback;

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
            foreach (FuseChainVoice under in feeds switch { MixSource m => m.Voices, SendSource s => s.Voices, _ => [] }) Walk(under);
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
    /// <returns>False when the block plays nowhere live, or its twin cannot start inside its take: the tree is then made again.</returns>
    internal bool Renote(string block, Func<IStreamingInstrument, IStreamingInstrument?> make)
    {
        bool any = false;
        foreach (FuseChainVoice v in Tree())
        {
            if (v.SourceBlock != block || (v.input is PlacedInput placed ? placed.Inner : v.input) is not InstrumentInput played) continue;
            if (make(played.Instrument) is not ISeekableInstrument fresh) return false;
            played.Renote(fresh);
            any = true;
        }

        if (any) FuseBranch.MarkHot(Branches(), [block]);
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

            if (!v.Makers.TryGetValue(node.Name, out Maker? make)) continue;
            if (make(node, values, channelMode) is not { } fresh) return false;
            // under the top the branches are lined up by their look-ahead: a turn that changes it needs the tree made again
            Stage? now = Array.Find(Volatile.Read(ref v.stages), s => s.Block == node.Name);
            if (now is null || (v != this && now.Effect.LatencyFrames != fresh.LatencyFrames)) return false;
            any |= v.Retune(node.Name, fresh);
        }

        if (any) FuseBranch.MarkHot(Branches(), [node.Name]);
        return any;
    }
}
