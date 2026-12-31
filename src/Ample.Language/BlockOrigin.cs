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

    /// <summary>
    /// The bar of the song a block starts at: its first placement, else the one of the block that feeds it, else 1. A block without a main sound (<see cref="InputPlaces"/>) starts with
    /// the earliest of its sounds.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="songVersion">The version the blocks are in (<see cref="AmpleVersions.Of(AmpleDocument)"/>): a block that says nothing is read as that version reads it.</param>
    /// <returns>The bar, from 1.</returns>
    public static int Of(BlockNode block, IReadOnlyList<BlockNode> blocks, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        // the earliest beginning of all ways back from the block: each block is looked at once, so a song with many ways costs no more (and a loop of wires ends)
        int? earliest = null;
        HashSet<string> seen = new(StringComparer.Ordinal) { block.Name };
        Stack<BlockNode> open = new([block]);
        while (open.TryPop(out BlockNode? at))
        {
            List<BlockNode> feeding = IsTimeline(at) || at.Parts.Count > 0 ? [] : [.. Feeding(at, songVersion).Select(f => blocks.FirstOrDefault(b => b.Name == f.Block)).OfType<BlockNode>()];
            if (feeding.Count == 0)
            {
                int bar = IsTimeline(at) || at.Parts.Count == 0 ? 1 : at.Parts.Min(p => p.At);
                earliest = Math.Min(earliest ?? bar, bar);
            }

            foreach (BlockNode source in feeding.Where(b => seen.Add(b.Name))) open.Push(source);
        }

        return earliest ?? 1;
    }

    // what says where a block without a placement begins
    private static IEnumerable<FromLine> Feeding(BlockNode block, int songVersion)
    {
        IEnumerable<FromLine> lines = block.Froms.Where(f => !f.Disabled);
        return InputPlaces.BeginsWithEarliest(block, songVersion) ? lines.Where(f => InputPlaces.IsSound(block, f)) : lines.Where(f => f.Input is "in" or "render_in" or "notes").Take(1);
    }
}
