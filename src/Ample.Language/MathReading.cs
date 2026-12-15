namespace Ample.Language;

/// <summary>
/// Which maths a block's samples are made with (#2515). <c>math exact</c> (ample 3) uses the engine's own functions (<c>EngineMath</c>), which give the same bits
/// on every machine; <c>math ample-legacy-v0.2.2</c> keeps the functions of the platform's C library, as ample 1 and 2 played them (they may differ in the last
/// bit between Windows, Linux and arm64). A block that says nothing plays the reading of its version. One rule for the build, the live twins and the migration.
/// </summary>
public static class MathReading
{
    /// <summary>The word of the reading from ample 3 on: the engine's own functions.</summary>
    public const string Exact = "exact";

    /// <summary>The word of the reading of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which a block without a math line plays <see cref="Exact"/>.</summary>
    public const int Since = 3;

    /// <summary>The block types whose samples go through a function the platform and the engine compute differently in the last bit.</summary>
    public static IReadOnlySet<string> Types { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        // the map of the call sites (#2515): effects and instruments whose own maths make samples, import-audio (the loop crossfade);
        // the master and the Delay Llama have no word: the master's tail is cut with constants, the Llama sings with the engine's maths in every reading (#2790),
        // and every block that plays notes, because a pitch bend that comes with its notes is applied with the maths of that block
        "ace-music", "ai-voice", "ambience", "autotune", "bass", "convolution", "denoise",
        "drum-voice", "drums", "gm", "granular", "guitar", "import-audio", "macro",
        "mda-dx10", "mda-epiano", "mda-piano", "miauw", "midi-render", "modal", "normalize", "orbitkick",
        "physical", "piano", "pitch", "rewind", "ringmod", "sampler", "sequencer",
        "speech", "synth", "talkbox", "trim", "vocoder",
    };

    /// <summary>Whether a block makes its samples with the engine's own functions: its own <c>math</c> line decides, else its version.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True for <see cref="Exact"/>.</returns>
    public static bool IsExact(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string word = Clean(block.Parameters.LastOrDefault(p => p.Name == "math")?.Value);
        return word.Length > 0 ? !word.Equals(Legacy, StringComparison.OrdinalIgnoreCase) : AmpleVersions.OfBlock(block, songVersion) >= Since;
    }

    /// <summary>Whether a resolved word (what a live reader answers for <c>math</c>) is the exact reading: anything but the legacy word, empty included.</summary>
    /// <param name="word">The word, as written (quotes and a comment are left out).</param>
    /// <returns>True for <see cref="Exact"/>.</returns>
    public static bool IsExactWord(string? word) => !Clean(word).Equals(Legacy, StringComparison.OrdinalIgnoreCase);

    /// <summary>The word a block plays: its own <c>math</c> line, else the one of its version. The live readers answer <c>math</c> with it (#2515).</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns><see cref="Exact"/> or <see cref="Legacy"/>.</returns>
    public static string WordOf(BlockNode block, int songVersion) => IsExact(block, songVersion) ? Exact : Legacy;

    /// <summary>The step from ample 2: a block of one of the <see cref="Types"/> that says no math gets the legacy word, so the migrated song keeps its bits.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "math")) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("math", Legacy, block.Line)]);
    }

    private static string Clean(string? value) => Comments.WithoutTrailing(value ?? string.Empty).Trim().Trim('"').Trim();
}
