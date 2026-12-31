namespace Ample.Language;

/// <summary>
/// The peaks of a loud drum voice. Up to ample 3 every voice of a <c>drum-voice</c> block, and of a <c>drums</c> block that plays such voices, was cut at full scale before anything was
/// added up: the 909 kick lies there, so a higher <c>level</c> only made it square. From ample 4 on a voice keeps its peaks up to the output of the block (<c>voice-peaks keep</c>, the
/// default); <c>voice-peaks ample-legacy-v0.3.2</c> cuts them as before. The <c>drive</c> of a voice is a part of its sound and stays in both. The browser twin is <c>keepsVoicePeaks</c>
/// in <c>web/lib/sound-words.mjs</c>.
/// </summary>
public static class VoicePeaks
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "voice-peaks";

    /// <summary>The word for voices that keep their peaks (the default from ample 4 on).</summary>
    public const string Keep = "keep";

    /// <summary>The word that cuts each voice at full scale, as ample 3 did.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing keeps the peaks of its voices.</summary>
    public const int KeepsFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(
        Parameter, Keep, Legacy, KeepsFrom, new HashSet<string>(StringComparer.Ordinal) { "drum-voice", "drums" }, PlaysVoices);

    /// <summary>
    /// Whether a block plays synthesized voices: every drum-voice block, and a drums block without a kit, with a kit of voices, or with another source for some of its lanes. How loud a
    /// voice gets is known only when it is made (its noise hangs on the seed), so this says "may differ".
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does.</returns>
    public static bool PlaysVoices(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "drums") return block.Type == "drum-voice";
        string kit = Said(block.Parameters, "kit");
        return kit.Length == 0 || DrumKitCatalog.IsTableKit(kit) || kit.StartsWith("synth:", StringComparison.Ordinal) || DrumVoiceFile.IsPath(kit)
            || Said(block.Parameters, "fallback").Length > 0 || Said(block.Parameters, "map").Length > 0
            || block.Sections.Any(s => s.Kind == "voice" && Said(s.Parameters, "source").Length > 0);
    }

    private static string Said(IEnumerable<Parameter> parameters, string name) =>
        Comments.WithoutTrailing(parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();
}
