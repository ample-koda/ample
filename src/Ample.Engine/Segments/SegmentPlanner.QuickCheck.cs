using System.Globalization;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>How a block under a quick start (the effects begun a few bars before the place) is off from the exact sound.</summary>
/// <param name="Block">The block.</param>
/// <param name="Type">Its type.</param>
/// <param name="Cause">True when it is off while everything it reads is not: the place to fix.</param>
/// <param name="Samples">How many samples differ (both channels).</param>
/// <param name="Largest">The largest difference, of 32767.</param>
/// <param name="From">The first frame of the range compared.</param>
/// <param name="To">The frame after the last one.</param>
public sealed record QuickDeviation(string Block, string Type, bool Cause, int Samples, int Largest, long From, long To)
{
    /// <summary>The one line a log or a test failure shows; the marker is what to search for.</summary>
    /// <returns>The line.</returns>
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"PULSE-QUICK-DIFF {(Cause ? "cause" : "follows")} block={Block} type={Type} samples={Samples} largest={Largest} frames={From}..{To}");
}

/// <summary>
/// The check on a quick start. A quick start is not exact by construction: an effect with a long memory (an echo, a reverb) that begins a few bars before the place
/// has not heard what came before. So it is compared, block by block, with the planner that starts at the beginning, and the block where the difference begins is named.
/// </summary>
internal sealed partial class SegmentPlanner
{
    /// <summary>Compares every block under <paramref name="name"/> over [a, b), what is read before what reads it, and lists those that differ.</summary>
    /// <param name="quick">The planner that starts the effects near the place.</param>
    /// <param name="exact">The planner that starts them at the beginning.</param>
    /// <param name="name">The block heard (the master).</param>
    /// <param name="a">The first frame.</param>
    /// <param name="b">The frame after the last one.</param>
    /// <returns>The blocks that differ; empty when the quick start is the exact sound here.</returns>
    public static IReadOnlyList<QuickDeviation> QuickDeviations(SegmentPlanner quick, SegmentPlanner exact, string name, long a, long b)
    {
        ArgumentNullException.ThrowIfNull(quick);
        ArgumentNullException.ThrowIfNull(exact);
        return Deviations(exact.Block, exact.doc, name, a, b, (block, from, to) => quick.Range(block, from, to), (block, from, to) => exact.Range(block, from, to), exact.Length, exact.PlaceOfInput);
    }

    /// <inheritdoc/>
    public IReadOnlyList<QuickDeviation> CheckApproximate(string top, ApproximateResult made, long start, long limit, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(made);
        IReadOnlyDictionary<string, (long From, short[][] Frames)> kept = made.Blocks ?? throw new ArgumentException("the result kept no blocks", nameof(made));
        SegmentPlanner exact = Fork();
        // a block the quick start did not make (silent, refused, outside the range) has nothing to compare
        short[][]? Heard(string block, long from, long to)
        {
            if (!kept.TryGetValue(block, out (long From, short[][] Frames) have) || from < have.From || to > have.From + have.Frames[0].Length) return null;
            int at = (int)(from - have.From), count = (int)(to - from);
            return [have.Frames[0].AsSpan(at, count).ToArray(), have.Frames[1].AsSpan(at, count).ToArray()];
        }

        // the exact side with the caller's token inside it too: a cold exact range can take minutes, and closing the jobs must not wait for it
        return Deviations(
            exact.Block, exact.doc, top, start, limit, Heard, (block, from, to) => exact.Range(new PlanContext(token: token), block, from, to), exact.Length, exact.PlaceOfInput);
    }

    // how many frames later than in the input's own take a block reads it: a summed input where it is placed, an effect where its placement says (as the warm plan)
    private long PlaceOfInput(BlockNode node, FromLine from) => IsSumming(node) ? ReadShift(node, from) : Shift(node);

    // every block is compared over the frames of its own take that are heard: a placed input is read earlier than the block that sums it
    private static List<QuickDeviation> Deviations(
        Func<string, BlockNode> blockOf, AmpleDocument song, string name, long a, long b, Func<string, long, long, short[][]?> quickRange,
        Func<string, long, long, short[][]> exactRange, Func<string, long> lengthOf, Func<BlockNode, FromLine, long> placeOf)
    {
        short[][]? heard = quickRange(name, a, b);
        if (heard is null) return [];
        short[][] truth = exactRange(name, a, b);
        if (heard[0].AsSpan().SequenceEqual(truth[0]) && heard[1].AsSpan().SequenceEqual(truth[1])) return [];   // what is heard is right: nothing to look for

        List<QuickDeviation> found = [];
        HashSet<string> named = new(StringComparer.Ordinal);
        Dictionary<(string, long, long), bool> off = [];
        bool Visit(string block, long x, long y)
        {
            long from = Math.Max(0, x), to = Math.Min(y, lengthOf(block));
            if (to <= from) return false;   // silence: nothing of this block is heard here
            if (off.TryGetValue((block, from, to), out bool known)) return known;
            off[(block, from, to)] = false;
            BlockNode node = blockOf(block);
            bool below = false;
            foreach (FromLine line in node.Froms.Where(f => !f.Disabled && f.Input != "notes"))
            {
                if (!song.Blocks.Any(v => v.Name == line.Block)) continue;
                long shift = placeOf(node, line);
                below |= Visit(line.Block, from - shift, to - shift);
            }

            short[][]? one = quickRange(block, from, to);
            if (one is null) return off[(block, from, to)] = below;
            short[][] two = exactRange(block, from, to);
            int samples = 0, largest = 0;
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < one[c].Length; i++)
                {
                    if (one[c][i] == two[c][i]) continue;
                    samples++;
                    largest = Math.Max(largest, Math.Abs(one[c][i] - two[c][i]));
                }
            }

            if (samples > 0 && named.Add(block)) found.Add(new QuickDeviation(block, node.Type, !below, samples, largest, from, to));
            return off[(block, from, to)] = below || samples > 0;
        }

        Visit(name, a, b);
        return found;
    }
}
