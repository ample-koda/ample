namespace Ample.Language;

/// <summary>Where a block starts in the song: the one rule of the build, the live twins and the migration.</summary>
public static class BlockOrigin
{
    /// <summary>Whether a block plays on the time of the song (a mixer, a bus, the master): it starts at bar 1.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does.</returns>
    public static bool IsTimeline(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type is "mixer" or "bus" or "master";
    }

    /// <summary>The bar of the song a block starts at: its first placement, else the one of the block that feeds it, else 1.</summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="visited">The names that were looked at already (a loop of wires ends here).</param>
    /// <returns>The bar, from 1.</returns>
    public static int Of(BlockNode block, IReadOnlyList<BlockNode> blocks, HashSet<string> visited)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(visited);
        if (IsTimeline(block) || !visited.Add(block.Name)) return 1;
        if (block.Parts.Count > 0) return block.Parts.Min(p => p.At);
        FromLine? input = block.Froms.Where(f => !f.Disabled).FirstOrDefault(f => f.Input is "in" or "render_in" or "notes");
        BlockNode? parent = blocks.FirstOrDefault(b => b.Name == input?.Block);
        return parent is null ? 1 : Of(parent, blocks, visited);
    }
}
