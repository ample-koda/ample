namespace Ample.Language;

/// <summary>
/// The key input of a gate and a limiter without sections. Up to ample 3 they took the connection and listened to their own sound; from ample 4 on the key decides, as in a compressor and
/// in the same blocks with sections (<c>key-input used</c>, the default). <c>key-input ample-legacy-v0.3.2</c> keeps the old reading.
/// The browser twin is <c>listensToKey</c> in <c>web/lib/sound-words.mjs</c>.
/// </summary>
public static class KeyInput
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "key-input";

    /// <summary>The word for a key that decides (the default from ample 4 on).</summary>
    public const string Used = "used";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing listens to its key.</summary>
    public const int UsedFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, Used, Legacy, UsedFrom, new HashSet<string>(StringComparer.Ordinal) { "gate", "limiter" }, HasKey);

    private static bool HasKey(BlockNode block) => block.Sections.Count == 0 && block.Froms.Any(f => !f.Disabled && f.Input == "key");
}
