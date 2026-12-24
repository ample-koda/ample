using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>What a chain of live notes asks of the graph (plan M25, round 2): the look-ahead per block, and new values for a block wherever it is in the tree.</summary>
public sealed partial class FuseChainVoice
{
    /// <summary>Gets this chain and every chain under it: the inputs of the sums, the keys and the shared branches (off the audio thread).</summary>
    /// <returns>The chains, each once.</returns>
    internal IReadOnlyList<FuseChainVoice> AllChains()
    {
        List<FuseChainVoice> found = [];
        Stack<FuseChainVoice> todo = new([this]);
        while (todo.TryPop(out FuseChainVoice? v))
        {
            if (found.Contains(v)) continue;
            found.Add(v);
            IReadOnlyList<FuseChainVoice> under = v.input switch
            {
                MixSource mix => mix.Voices,
                SendSource send => send.Voices,
                JoinSource join => join.Voices,
                _ => [],
            };
            foreach (FuseChainVoice u in under) todo.Push(u);
            if (SharedBranch.Under(v) is { } shared) todo.Push(shared.Branch);
            foreach (Stage s in Volatile.Read(ref v.stages))
            {
                if (s.Key is { } key) todo.Push(key);
            }
        }

        return found;
    }

    /// <summary>Gets the look-ahead of every live block of the tree that has one, in frames.</summary>
    /// <returns>The blocks.</returns>
    internal IReadOnlyList<(string Block, int Frames)> LookAheads() =>
        [.. AllChains().SelectMany(v => Volatile.Read(ref v.stages)).Where(s => s.Effect.LatencyFrames > 0).Select(s => (s.Block, s.Effect.LatencyFrames)).Distinct()];

    /// <summary>Gives a block new values, wherever it is in the tree (off the audio thread): an effect glides or fades to them, a sum ramps.</summary>
    /// <param name="node">The block with its new values.</param>
    /// <param name="values">Its values as the chain reads them.</param>
    /// <param name="mode">Its channel mode.</param>
    /// <returns>True when a chain took them.</returns>
    internal bool TurnAnywhere(BlockNode node, Func<string, string> values, string mode)
    {
        ArgumentNullException.ThrowIfNull(node);
        bool taken = false;
        foreach (FuseChainVoice v in AllChains())
        {
            if (v.input is MixSource mix && mix.Name == node.Name)
            {
                mix.Turn(node);
                taken = true;
            }

            if (!v.Makers.TryGetValue(node.Name, out Maker? make) || make(node, values, mode) is not { } fresh) continue;
            taken |= v.Retune(node.Name, fresh);
        }

        return taken;
    }
}
