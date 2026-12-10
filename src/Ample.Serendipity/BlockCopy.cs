using System.Globalization;
using System.Text;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Copy, paste, duplicate and delete-and-disconnect of blocks on the board (plan/native-studio-gaps.md B1, B9), as text changes of the song.
/// A copy is plain song text: the blocks as they are written and their layout lines, so it can be pasted into another song or into the source editor too.
/// A paste gives every block a free name ("riff" becomes "riff-copy", then "riff-copy2"); a link between two pasted blocks follows the new names, a link from a block that was not
/// copied is left out (the web Studio does the same for Duplicate), and the pasted blocks land a little lower right of where they were.
/// </summary>
public static class BlockCopy
{
    /// <summary>How far a pasted block lands from where it was (board units).</summary>
    public const int Offset = 30;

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
    /// Pastes copied blocks into a song: each under a free name, the links between pasted blocks renamed with them, links from other blocks left out, placed at their old place plus
    /// the offset (a block without a place goes where the board puts new blocks).
    /// </summary>
    /// <param name="doc">The song now.</param>
    /// <param name="text">Its text.</param>
    /// <param name="copied">The text of the copy (from <see cref="Copy"/>, or song text from elsewhere).</param>
    /// <param name="parse">Parses a text the way the song is parsed (for the copy, which has no composition line, and for the song after the insert).</param>
    /// <param name="offset">How far the blocks land from their old place.</param>
    /// <returns>The new text and the names of the pasted blocks, or the reason nothing was pasted.</returns>
    public static (string? Text, IReadOnlyList<string> Names, string? Error) Paste(
        AmpleDocument doc, string text, string copied, Func<string, AmpleDocument> parse, int offset = Offset)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(parse);
        AmpleDocument clip = parse(copied ?? string.Empty);
        List<BlockNode> blocks = [.. clip.Blocks.Where(b => b.CloseLine >= 0 && !b.Skipped).OrderBy(b => b.Line)];
        if (blocks.Count == 0) return (null, [], "There are no blocks to paste.");
        HashSet<string> taken = new(doc.Blocks.Select(b => b.Name), StringComparer.Ordinal);
        Dictionary<string, string> renamed = new(StringComparer.Ordinal);
        foreach (BlockNode b in blocks)
        {
            string name = FreeName(b.Name, taken);
            taken.Add(name);
            renamed[b.Name] = name;
        }

        StringBuilder insert = new();
        foreach (BlockNode b in blocks)
        {
            Dictionary<int, FromLine> froms = b.Froms.ToDictionary(f => f.Line);
            for (int i = b.Line; i <= b.CloseLine; i++)
            {
                string line = clip.Lines[i];
                if (i == b.Line) line = RenameHeader(line, b, renamed[b.Name]);
                else if (froms.TryGetValue(i, out FromLine? from))
                {
                    if (!renamed.TryGetValue(from.Block, out string? source)) continue;   // a link from a block that was not copied stays behind
                    line = RenameSource(line, from, source);
                }

                insert.Append(line.TrimEnd()).Append('\n');
            }

            insert.Append('\n');
        }

        EditResult added = Edits.InsertBlocks(doc, insert.ToString());
        if (!added.Ok) return (null, [], added.Error ?? "The blocks could not be added.");
        string next = Edits.Apply(text, added.Edits);
        List<(string Block, int X, int Y)> places = [];
        foreach (BlockNode b in blocks)
        {
            if (clip.Layout.TryGetValue(b.Name, out (int X, int Y) at)) places.Add((renamed[b.Name], at.X + offset, at.Y + offset));
        }

        if (places.Count > 0)
        {
            AmpleDocument after = parse(next);
            EditResult placed = Edits.SetLayouts(after, places);
            if (placed.Ok) next = Edits.Apply(next, placed.Edits);
        }

        return (next, [.. blocks.Select(b => renamed[b.Name])], null);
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

    /// <summary>Gives a name that is not taken: the name itself when free, else "name-copy", "name-copy2", ... (as the web Studio names a duplicate).</summary>
    /// <param name="name">The name of the copied block.</param>
    /// <param name="taken">The names in use.</param>
    /// <returns>The free name.</returns>
    public static string FreeName(string name, IReadOnlySet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        if (!taken.Contains(name)) return name;
        string stem = name + "-copy";
        if (!taken.Contains(stem)) return stem;
        for (int n = 2; ; n++)
        {
            string candidate = stem + n.ToString(CultureInfo.InvariantCulture);
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    private static string RenameHeader(string header, BlockNode b, string name)
    {
        int typeEnd = header.IndexOf(b.Type, StringComparison.Ordinal);
        if (typeEnd < 0) return header;
        typeEnd += b.Type.Length;
        int at = header.IndexOf(b.RawName, typeEnd, StringComparison.Ordinal);
        return at < 0 ? header : header[..at] + Edits.Quote(name) + header[(at + b.RawName.Length)..];
    }

    private static string RenameSource(string line, FromLine from, string source)
    {
        int at = line.IndexOf("from", StringComparison.Ordinal);
        int raw = at < 0 ? -1 : line.IndexOf(from.RawBlock + ".", at + 4, StringComparison.Ordinal);
        return raw < 0 ? line : line[..raw] + Edits.Quote(source) + line[(raw + from.RawBlock.Length)..];
    }
}
