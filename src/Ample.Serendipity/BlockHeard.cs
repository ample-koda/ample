using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Which block sounds when a block is played on its own: a block that only gives notes has no sound, the instrument that reads it has.</summary>
internal static class BlockHeard
{
    /// <summary>The block to play.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="block">The block that was asked for.</param>
    /// <returns>The block itself when it gives sound (or is not known), the first instrument its notes reach, or null when its notes go nowhere.</returns>
    public static string? Of(AmpleDocument? doc, SpecData spec, string block)
    {
        if (doc?.Blocks.FirstOrDefault(b => b.Name == block) is not { } own || !NotesOnly(spec, own)) return block;
        HashSet<string> seen = new(StringComparer.Ordinal) { block };
        Queue<string> wave = new([block]);
        while (wave.TryDequeue(out string? from))
        {
            foreach (BlockNode reader in doc.Blocks.Where(b => !b.Skipped && b.Froms.Any(f => f.Block == from)))
            {
                if (!seen.Add(reader.Name)) continue;
                if (NotesOnly(spec, reader)) wave.Enqueue(reader.Name);
                else if (Gives(spec, reader, "audio")) return reader.Name;
            }
        }

        return null;
    }

    private static bool NotesOnly(SpecData spec, BlockNode node) => Gives(spec, node, "midi") && !Gives(spec, node, "audio");

    private static bool Gives(SpecData spec, BlockNode node, string kind) =>
        spec.Templates.TryGetValue(node.Type, out TemplateSpec? template) && template.Outputs.Any(o => o.Type == kind);
}
