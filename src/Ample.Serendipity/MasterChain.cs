using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The effects on the whole song: the line of effects that ends in the master (issue 34). The web reads the same in <c>web/app/mixer-view.js</c>.</summary>
/// <param name="Master">The master block.</param>
/// <param name="From">What plays into the line, or null when nothing does.</param>
/// <param name="Effects">The effects from the first to the one in front of the master.</param>
public sealed record MasterChain(string Master, string? From, IReadOnlyList<string> Effects)
{
    /// <summary>Reads it from a song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The blocks.</param>
    /// <returns>The chain, or null for a song without a master.</returns>
    public static MasterChain? Of(AmpleDocument doc, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        if (doc.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped) is not { } master) return null;
        List<string> effects = [];
        BlockNode? at = Into(doc, spec, master);
        while (at is not null && !effects.Contains(at.Name) && EffectList.Fits(spec.Templates.GetValueOrDefault(at.Type))
            && doc.Blocks.Sum(b => b.Froms.Count(f => !f.Disabled && f.Block == at.Name)) <= 1)
        {
            effects.Insert(0, at.Name);
            at = Into(doc, spec, at);
        }

        return new MasterChain(master.Name, at?.Name, effects);
    }

    // the block whose sound goes into a block (never its key)
    private static BlockNode? Into(AmpleDocument doc, SpecData spec, BlockNode block)
    {
        HashSet<string> audio = [.. spec.Templates.GetValueOrDefault(block.Type)?.Inputs.Where(i => i.Type == "audio" && i.Name != "key").Select(i => i.Name) ?? []];
        return block.Froms.FirstOrDefault(f => !f.Disabled && audio.Contains(f.Input)) is { } from ? doc.Blocks.FirstOrDefault(b => b.Name == from.Block) : null;
    }
}
