namespace Ample.Audio.Voice;

/// <summary>Reads the <c>shaper</c> section of a synth or sampler 2.0 block (plan instrument-depth M8).</summary>
public static partial class SynthPatchReader
{
    /// <summary>The shaper of a block, or null when it has none.</summary>
    /// <param name="block">The block name (for messages).</param>
    /// <param name="sections">The sections of the block.</param>
    /// <param name="specs">The section specs of the template.</param>
    /// <returns>The shaper or null.</returns>
    internal static ShaperSpec? ReadShaper(string block, IReadOnlyList<Ample.Language.SectionNode> sections, IReadOnlyList<Ample.Language.SectionSpec> specs)
    {
        if (sections.Count(s => s.Kind == "shaper") > 1) throw new Ample.Core.Abstractions.AmpleException("AMP5351", $"{block}: there is more than one shaper section");
        if (One(sections, "shaper") is not { } node) return null;
        Reader r = For(block, specs, "shaper", node);
        string type = r.Choice("type");
        double bits = r.Num("bits"), down = r.Num("downsample"), steps = r.Num("steps");
        return new ShaperSpec(type, r.Num("drive"), r.Num("bias"), r.Num("mix"), r.Choice("place") == "after", (int)bits, (int)down, (int)steps, r.Choice("quality"));
    }
}
