using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>
/// Copy, paste, duplicate and delete-and-disconnect of blocks on the board (plan/native-studio-gaps.md B1, B9), as text changes of the song.
/// A copy is plain song text: the blocks as they are written and their layout lines, so it can be pasted into another song or into the source editor too.
/// The Studio keeps the song it came from beside it; what a paste makes of it is worked out in <see cref="BlockPaste"/>.
/// </summary>
public static class BlockCopy
{
    /// <summary>Makes the text of a copy of some blocks: each block as written, in the order of the song, then a layout line for each block that has a place.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="blocks">The blocks to copy.</param>
    /// <param name="place">Where a block is on the board (its layout line or the place the board gave it), or null.</param>
    /// <returns>The text, or empty when none of the blocks is there.</returns>
    public static string Copy(AmpleDocument doc, IEnumerable<string> blocks, Func<string, (double X, double Y)?> place)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(place);
        HashSet<string> wanted = new(blocks, StringComparer.Ordinal);
        List<BlockNode> chosen = [.. doc.Blocks.Where(b => wanted.Contains(b.Name) && b.CloseLine >= 0 && !b.Skipped).OrderBy(b => b.Line)];
        if (chosen.Count == 0) return string.Empty;
        StringBuilder text = new();
        foreach (BlockNode b in chosen)
        {
            for (int i = b.Line; i <= b.CloseLine; i++) text.Append(doc.Lines[i].TrimEnd()).Append('\n');
            text.Append('\n');
        }

        foreach (BlockNode b in chosen)
        {
            if (place(b.Name) is not { } at) continue;
            text.Append("layout ").Append(Edits.Quote(b.Name)).Append(' ')
                .Append(((int)Math.Round(at.X)).ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(((int)Math.Round(at.Y)).ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// Deletes blocks and first takes away the links that go from them to blocks that stay (Ctrl+Delete; a plain Delete refuses a block that another block still reads). The blocks go
    /// in an order where none is still read when it goes. One text: one change that Undo takes back.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="text">Its text.</param>
    /// <param name="blocks">The blocks to delete.</param>
    /// <param name="parse">Parses a text the way the song is parsed.</param>
    /// <returns>The new text, or the reason.</returns>
    public static (string? Text, string? Error) DeleteAndDisconnect(AmpleDocument doc, string text, IEnumerable<string> blocks, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(parse);
        HashSet<string> gone = new(blocks, StringComparer.Ordinal);
        gone.IntersectWith(doc.Blocks.Select(b => b.Name));
        if (gone.Count == 0) return (null, "There is no block to delete.");
        string next = text;
        AmpleDocument now = doc;
        // the links that leave the blocks for blocks that stay
        foreach ((string to, string input) in now.Blocks.Where(b => !gone.Contains(b.Name)).SelectMany(b => b.Froms.Where(f => gone.Contains(f.Block)).Select(f => (b.Name, f.Input))).ToList())
        {
            EditResult cut = Edits.Disconnect(now, to, input);
            if (!cut.Ok) return (null, cut.Error);
            next = Edits.Apply(next, cut.Edits);
            now = parse(next);
        }

        List<string> left = [.. gone];
        while (left.Count > 0)
        {
            string? free = left.FirstOrDefault(name => !now.Blocks.Any(b => b.Name != name && b.Froms.Any(f => f.Block == name)));
            if (free is null) return (null, "The blocks read each other in a circle; delete one link first.");
            EditResult removed = Edits.RemoveBlock(now, free);
            if (!removed.Ok) return (null, removed.Error);
            next = Edits.Apply(next, removed.Edits);
            now = parse(next);
            left.Remove(free);
        }

        return (next, null);
    }

    /// <summary>What a copy says: the blocks, and how much belongs to them.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="blocks">The chosen blocks.</param>
    /// <returns>One line.</returns>
    public static string Copied(AmpleDocument doc, SpecData spec, IReadOnlyList<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        BlockNeeds needs = BlockNeeds.Of(doc, spec, blocks);
        IReadOnlyList<BlockNeed> own = [.. needs.Needs.Where(BlockPasteChoices.OtherSong.Takes)];
        List<string> parts = [];
        foreach ((BlockNeedKind kind, string one, string more) in Words)
        {
            int count = own.Count(n => n.Kind == kind);
            if (count > 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? one : more)}"));
        }

        string all = parts.Count > 1 ? string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1] : string.Concat(parts);
        return parts.Count == 0
            ? $"Copied {Count(blocks)}."
            : $"Copied {Count(blocks)}: {all} {(own.Count == 1 ? "belongs" : "belong")} to {(blocks.Count == 1 ? "it" : "them")}.";
    }

    /// <summary>What a paste says: the new blocks, then what changed or stayed behind.</summary>
    /// <param name="verb">What was done.</param>
    /// <param name="plan">The paste.</param>
    /// <returns>One line.</returns>
    public static string Pasted(string verb, BlockPastePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return string.Join(' ', [Done(verb, plan), .. plan.Notes.Select(n => n.Text)]);
    }

    /// <summary>The name of the change for the history.</summary>
    /// <param name="verb">What was done.</param>
    /// <param name="plan">The paste.</param>
    /// <returns>One line.</returns>
    public static string Done(string verb, BlockPastePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return $"{verb} {Count([.. plan.Names.Select(n => n.To)])}.";
    }

    private static readonly (BlockNeedKind Kind, string One, string More)[] Words =
    [
        (BlockNeedKind.Notes, "clip", "clips"),
        (BlockNeedKind.Control, "control", "controls"),
        (BlockNeedKind.Voice, "voice", "voices"),
        (BlockNeedKind.Effect, "effect", "effects"),
        (BlockNeedKind.Send, "send", "sends"),
    ];

    /// <summary>One block by its name, more by their number.</summary>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The words.</returns>
    public static string Count(IReadOnlyList<string> blocks) => blocks.Count == 1 ? blocks[0] : string.Create(CultureInfo.InvariantCulture, $"{blocks.Count} blocks");
}
