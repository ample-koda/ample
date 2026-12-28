using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A block on the way of a sound.</summary>
/// <param name="Name">The block.</param>
/// <param name="Type">Its type.</param>
/// <param name="More">How many other blocks go into it.</param>
/// <param name="Sends">The blocks beside the way that it also goes into.</param>
internal sealed record SoundStep(string Name, string Type, int More, IReadOnlyList<string> Sends);

/// <summary>The way of a sound to the master: its notes, the instrument, the effects, the mixers and the master, in that order. Pure, without WPF.</summary>
internal static class SoundPath
{
    /// <summary>Finds the way that goes through a block.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The steps; empty when the block is not in the song.</returns>
    public static IReadOnlyList<SoundStep> Of(AmpleDocument doc, string? block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        Dictionary<string, BlockNode> blocks = new(StringComparer.Ordinal);
        Dictionary<string, List<string>> into = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks) blocks.TryAdd(b.Name, b);
        foreach (BlockNode b in doc.Blocks)
        {
            foreach (FromLine from in b.Froms.Where(f => !f.Disabled && f.Input is not ("key" or "sidechain")))
            {
                if (!into.TryGetValue(from.Block, out List<string>? targets)) into[from.Block] = targets = [];
                if (!targets.Contains(b.Name)) targets.Add(b.Name);
            }
        }

        if (block is null || !blocks.ContainsKey(block)) return [];

        // up: the one block that goes into it, until a block with none or with more than one
        List<string> way = [block];
        while (Inputs(blocks[way[0]]) is [string only] && blocks.ContainsKey(only) && !way.Contains(only)) way.Insert(0, only);

        // down: the shortest way to the master, else as far as it goes
        way.AddRange(Down(block, blocks, into).Where(n => !way.Contains(n)).ToList());
        return
        [
            .. way.Select((name, i) => new SoundStep(name, blocks[name].Type, Math.Max(0, Inputs(blocks[name]).Count - (i > 0 ? 1 : 0)),
                [.. into.GetValueOrDefault(name, []).Where(n => i + 1 >= way.Count || n != way[i + 1])])),
        ];
    }

    private static List<string> Inputs(BlockNode node) =>
        [.. node.Froms.Where(f => !f.Disabled && f.Input is not ("key" or "sidechain")).Select(f => f.Block).Distinct(StringComparer.Ordinal)];

    private static List<string> Down(string from, Dictionary<string, BlockNode> blocks, Dictionary<string, List<string>> into)
    {
        Dictionary<string, string> before = new(StringComparer.Ordinal);
        Queue<string> open = new([from]);
        string last = from;
        while (open.TryDequeue(out string? at))
        {
            last = at;
            if (blocks[at].Type == "master") break;
            foreach (string next in into.GetValueOrDefault(at, []))
            {
                if (next != from && before.TryAdd(next, at)) open.Enqueue(next);
            }
        }

        List<string> way = [];
        for (string at = last; at != from; at = before[at]) way.Insert(0, at);
        return way;
    }
}
