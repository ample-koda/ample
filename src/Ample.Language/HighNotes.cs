namespace Ample.Language;

/// <summary>
/// The high notes of the flute presets <c>velvet</c> and <c>velvet-pure</c> of a physical block. Up to ample 3 their breath and jet were too weak above b5: a held note lost its tone and only
/// breath was left. From ample 4 on both rise with the pitch (<c>high-notes held</c>, the default); <c>high-notes ample-legacy-v0.3.2</c> keeps the old reading. Notes up to g5 are the same in
/// both. The browser twin is in <c>web/lib/stk/stk-group1.mjs</c>.
/// </summary>
public static class HighNotes
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "high-notes";

    /// <summary>The word for high notes that hold their tone (the default from ample 4 on).</summary>
    public const string Held = "held";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing holds its high notes.</summary>
    public const int HeldFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, Held, Legacy, HeldFrom, new HashSet<string>(StringComparer.Ordinal) { "physical" }, IsVelvet);

    private static bool IsVelvet(BlockNode block)
    {
        string Text(string name) => Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();
        return Text("model") == "flute" && Text("preset") is "velvet" or "velvet-pure";
    }
}
