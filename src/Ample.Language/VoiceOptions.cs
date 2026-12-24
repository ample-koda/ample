namespace Ample.Language;

/// <summary>
/// The options of <c>synth</c> and <c>sampler</c> that came with ample 4 (what a new note does to the one before it, a loop while the key is held and a Scala
/// tuning): a block that writes one of them is read as ample 4, also in an older song. Nothing written keeps the block as it was. The browser twin is
/// <c>hasVoiceOptions</c> in web/lib/drum-grid.mjs.
/// </summary>
public static class VoiceOptions
{
    /// <summary>The version a block with one of these options is read as at least.</summary>
    public const int Since = 4;

    /// <summary>The section of a loop that plays while the key is held.</summary>
    public const string SustainLoop = "sustain-loop";

    private static readonly HashSet<string> Names = new(["new-note", "duplicate", "duplicate-action", "fade-out", "tuning", "tuning-root"], StringComparer.Ordinal);

    /// <summary>Whether a block writes one of the options.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a synth or sampler with a sustain-loop section or with one of the options in its voice section.</returns>
    public static bool Has(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type is not ("synth" or "sampler")) return false;
        foreach (SectionNode section in block.Sections)
        {
            if (section.Kind == SustainLoop) return true;
            if (section.Kind == "voice" && section.Parameters.Any(p => Names.Contains(p.Name))) return true;
        }

        return false;
    }
}
