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
            if (line is not null && NoteFlow.ShorthandOf(node, AmpleVersions.Of(doc), doc.Project?.BeatsPerBar ?? 4.0) is { } made)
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

    private static bool HasText(Parameter p) => p.Value.Trim().Trim('"').Trim().Length > 0;
}
