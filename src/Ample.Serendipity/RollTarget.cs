using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the piano roll edits: the pinned block when one is pinned, else the selected block, with the reason when there is nothing to edit.</summary>
/// <param name="Node">The block the roll shows, or null.</param>
/// <param name="Notes">Its <c>notes</c> parameter, or null when the block has none.</param>
/// <param name="PinGone">True when a pin was asked for but its block no longer exists (removed or renamed).</param>
/// <param name="Message">Why there is nothing to edit; empty when <paramref name="Notes"/> is there.</param>
public sealed record RollTarget(BlockNode? Node, Parameter? Notes, bool PinGone, string Message)
{
    /// <summary>Gets the line a midi-clip without <c>notes</c> is written in (<c>melody</c> or <c>chords</c>), or null.</summary>
    public string? Written { get; init; }

    /// <summary>Gets the notes that line plays, as note text, for the roll to show read-only; null when the clip is not written so.</summary>
    public string? WrittenNotes { get; init; }

    /// <summary>Gets the length in bars the written clip says, or null.</summary>
    public int? WrittenBars { get; init; }

    /// <summary>Picks the block the roll shows.</summary>
    /// <param name="doc">The parsed song, or null while it does not parse.</param>
    /// <param name="selected">The block selected on the board, or null.</param>
    /// <param name="pinned">The pinned block, or null.</param>
    /// <returns>The target; a pinned block that is gone falls back to the selection and says so.</returns>
    public static RollTarget Resolve(AmpleDocument? doc, string? selected, string? pinned)
    {
        BlockNode? node = null;
        bool gone = false;
        if (pinned is not null)
        {
            node = doc?.Blocks.FirstOrDefault(b => b.Name == pinned);
            gone = node is null;
        }

        if (node is null && selected is not null) node = doc?.Blocks.FirstOrDefault(b => b.Name == selected);
        Parameter? notes = node?.Parameters.LastOrDefault(p => p.Name == "notes");
        if (node is { Type: "midi-clip" } && notes is null && doc is not null)
        {
            // a clip written with melody or chords (a melody wins over chords): the roll shows what it plays, read-only (the melody editor changes the line)
            string? line = node.Parameters.LastOrDefault(p => p.Name == "melody" && HasText(p)) is not null ? "melody"
                : node.Parameters.LastOrDefault(p => p.Name == "chords" && HasText(p)) is not null ? "chords" : null;
            if (line is not null && NoteFlow.ShorthandOf(node, AmpleVersions.Of(doc), ClipBars.Of(doc.Project, node)) is { } made)
            {
                string how = $"{node.Name} is written as {line}: the roll shows it read-only. Change the {line} line in the source or in the melody editor (Ctrl+click the line).";
                return new RollTarget(node, null, gone, how) { Written = line, WrittenNotes = made.Text, WrittenBars = made.Bars };
            }
        }

        string message = node is null
            ? "Select a block with notes (for example a midi-clip) on the Blocks tab."
            : notes is null ? $"{node.Name} ({node.Type}) has no notes of its own: the notes come through its connections." : string.Empty;
        return new RollTarget(node, notes, gone, message);
    }

    // the blocks that pass notes on, as the web Studio has them (web/lib/roll-target.mjs)
    private static readonly HashSet<string> NoteSteps = new(StringComparer.Ordinal) { "transpose", "chord", "quantize", "midi-humanize", "arpeggiator", "strum", "marbles" };

    /// <summary>
    /// Picks the block the roll shows for a selection: as <see cref="Resolve"/>, and for an instrument the clip whose notes it plays, also when a block that changes notes
    /// stands between them. The first one, when there are more: the list beside the title has the others.
    /// </summary>
    /// <param name="doc">The parsed song, or null while it does not parse.</param>
    /// <param name="selected">The block selected on the board, or null.</param>
    /// <param name="pinned">The pinned block, or null.</param>
    /// <returns>The target.</returns>
    public static RollTarget ForSelection(AmpleDocument? doc, string? selected, string? pinned)
    {
        RollTarget own = Resolve(doc, selected, pinned);
        if (doc is null || own.Node is null || own.Notes is not null || own.Written is not null || own.Node.Type is "midi-clip" or "midi" or "sequencer") return own;
        return FeedingClip(doc, own.Node, []) is { } clip ? Resolve(doc, clip.Name, null) with { PinGone = own.PinGone } : own;
    }

    private static BlockNode? FeedingClip(AmpleDocument doc, BlockNode node, HashSet<string> seen)
    {
        if (!seen.Add(node.Name)) return null;
        foreach (FromLine from in node.Froms.Where(f => !f.Disabled))
        {
            BlockNode? source = doc.Blocks.FirstOrDefault(b => b.Name == from.Block);
            if (source is { Type: "midi-clip" }) return source;
            if (source is not null && NoteSteps.Contains(source.Type) && FeedingClip(doc, source, seen) is { } further) return further;
        }

        return null;
    }

    private static bool HasText(Parameter p) => p.Value.Trim().Trim('"').Trim().Length > 0;
}
