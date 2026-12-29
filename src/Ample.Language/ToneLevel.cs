namespace Ample.Language;

/// <summary>
/// The level of the built-in tones of a sequencer (a notes, bass or piano channel without a <c>set</c>). Up to ample 3 one note at a velocity above 91 was louder than full scale, and notes
/// that sound together were louder still. From ample 4 on the tones are 6 dB softer, so a note at velocity 127 stays below full scale (<c>tone-level headroom</c>, the default);
/// <c>tone-level ample-legacy-v0.3.2</c> keeps the old level. The browser twin is <c>playTone</c> in <c>web/lib/clientside-sequencer.mjs</c>.
/// </summary>
public static class ToneLevel
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "tone-level";

    /// <summary>The word for tones with headroom (the default from ample 4 on).</summary>
    public const string Headroom = "headroom";

    /// <summary>The word that keeps the level of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a sequencer that says nothing has headroom.</summary>
    public const int HeadroomFrom = 4;

    /// <summary>What one step of velocity adds with headroom.</summary>
    public const long Step = 45;

    /// <summary>What one step of velocity added up to ample 3.</summary>
    public const long LegacyStep = 90;

    /// <summary>The rule. A sequence in a file may have such a channel.</summary>
    public static readonly SoundWord Word = new(Parameter, Headroom, Legacy, HeadroomFrom, new HashSet<string>(StringComparer.Ordinal) { "sequencer" }, MayHaveTones);

    /// <summary>What one step of velocity adds for a block, as the build reads it.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The step.</returns>
    public static long StepOf(BlockNode block) => Word.IsLegacy(block) ? LegacyStep : Step;

    // `channel <name> <type> key=value ...`: a type that plays notes, without a sample set
    private static bool MayHaveTones(BlockNode block)
    {
        string text = block.Parameters.LastOrDefault(p => p.Name == "sequence")?.Value ?? string.Empty;
        return text.Trim().Length == 0 || text.Split('\n').Select(line => line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
            .Any(words => words.Length > 2 && words[0] == "channel" && words[2] is "notes" or "bass" or "piano"
                && !words.Any(w => w.StartsWith("set=", StringComparison.Ordinal) && w["set=".Length..].Trim('"').Length > 0));   // an empty set is no set: the tone plays
    }
}
