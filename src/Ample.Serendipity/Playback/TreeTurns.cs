using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// What was turned or written in a tree since it was made: the newest values of each effect, mixer and send. A branch that comes in later (Pulse) is made from the text
/// the tree was made from; it takes these before it is heard, and once more when it is, for what came in between.
/// </summary>
internal sealed class TreeTurns
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, (long Number, BlockNode Node, Func<string, string> Values, string ChannelMode)> newest = new(StringComparer.Ordinal);
    private long count;

    /// <summary>Keeps the values of a block in the place of older ones (any thread but the audio thread).</summary>
    /// <param name="node">The block as it is now.</param>
    /// <param name="values">Its values.</param>
    /// <param name="channelMode">Its channel mode.</param>
    public void Keep(BlockNode node, Func<string, string> values, string channelMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (gate) newest[node.Name] = (++count, node, values, channelMode);
    }

    /// <summary>Gives a branch that was made for the tree what was turned (off the audio thread), now and when it is heard.</summary>
    /// <param name="branch">The branch; it does not play yet.</param>
    public void Follow(FuseChainVoice branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        // one look: what comes in meanwhile is for the look when it is heard, or a knob that goes on turning would keep the branch out
        long given = GiveTo(branch, 0, untilNothingIsNewer: false);
        Action? heard = branch.Heard;
        branch.Heard = () =>
        {
            GiveTo(branch, given, untilNothingIsNewer: true);
            heard?.Invoke();
        };
    }

    // the ones after a number, in the order they came. A value that is turned meanwhile may have reached the branch already, before the older one that is given
    // here: so what came in between is given again, until nothing is newer
    private long GiveTo(FuseChainVoice branch, long after, bool untilNothingIsNewer)
    {
        while (true)
        {
            (long Number, BlockNode Node, Func<string, string> Values, string ChannelMode)[] turned;
            lock (gate)
            {
                if (count == after) return after;
                turned = [.. newest.Values.Where(t => t.Number > after).OrderBy(t => t.Number)];
                after = count;
            }

            foreach ((_, BlockNode node, Func<string, string> values, string channelMode) in turned) branch.Turn(node, values, channelMode);
            if (!untilNothingIsNewer) return after;
        }
    }
}
