namespace Ample.Language;

/// <summary>
/// The rule of the <c>sampler</c> block 2.0 (plan instrument-depth M11): a sampler with sections (play, amp) reads the part of the file and the envelope from them;
/// one without sections is the 1.x sampler, byte for byte. The flat <c>release</c> of the 1.x sampler next to sections is ignored, a warning.
/// </summary>
public static class SamplerVersions
{
    /// <summary>The flat options only the 1.x sampler reads.</summary>
    public static readonly IReadOnlyList<string> OneParameters = ["release"];

    /// <summary>Whether a block is a 2.0 sampler (it has sections).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a sampler with sections.</returns>
    public static bool IsTwo(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "sampler" && block.Sections.Count > 0;
    }

    /// <summary>The flat options of the 1.x sampler written in a 2.0 sampler: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!IsTwo(block)) yield break;
        foreach (Parameter p in block.Parameters.Where(p => OneParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} {p.Value.Trim()} is an option of the 1.x sampler: this sampler has sections, so the option is ignored here.", "Write it as amp { release 30 ms }.");
        }
    }

    /// <summary>The message when a play section stands next to zones or an SFZ file (the zones play their own files whole; the twin says the same).</summary>
    public const string PlayBesideZonesMessage = "play does nothing in a sampler with zones or an SFZ file: each zone plays its own file whole.";

    /// <summary>
    /// The play section of a sampler that also has zone or sfz sections: play (start, end, reverse, fit, stretch) is read for the file of the block only, so
    /// next to zones it is ignored. A warning in ample 2; an ample 1 song keeps reading it as before (ignored, no warning).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="version">The version the song or module file states (not the block's: a block with sections is always read as the current one).</param>
    /// <returns>The play section, or null.</returns>
    public static SectionNode? PlayBesideZones(BlockNode block, int version)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (version < 2 || !IsTwo(block) || !block.Sections.Any(s => s.Kind is "zone" or "sfz")) return null;
        return block.Sections.FirstOrDefault(s => s.Kind == "play");
    }
}
