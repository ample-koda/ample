using Ample.Language;

namespace Ample.Stairway;

/// <summary>What the piano roll edits: the pinned block when one is pinned, else the selected block, with the reason when there is nothing to edit.</summary>
/// <param name="Node">The block the roll shows, or null.</param>
/// <param name="Notes">Its <c>notes</c> parameter, or null when the block has none.</param>
/// <param name="PinGone">True when a pin was asked for but its block no longer exists (removed or renamed).</param>
/// <param name="Message">Why there is nothing to edit; empty when <paramref name="Notes"/> is there.</param>
public sealed record RollTarget(BlockNode? Node, Parameter? Notes, bool PinGone, string Message)
{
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
        string message = node is null
            ? "Select a block with notes (for example a midi-clip) on the Blocks tab."
            : notes is null ? $"{node.Name} ({node.Type}) has no notes of its own: the notes come through its connections." : string.Empty;
        return new RollTarget(node, notes, gone, message);
    }
}
