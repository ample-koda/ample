namespace Ample.Language;

/// <summary>
/// The tuning of the physical block (one rule for the build, Pulse, the live voices and the migration): <c>tuning exact</c> (ample 3) takes every delay of
/// the loop off the length of a string or a bore (the sample a loop reads late, the loss and stiffness filters, the jet of the flute, the open tonehole of
/// blowhole) and plays percflut at the note instead of a fifth up, so the note sounds at its pitch; <c>tuning ample-legacy-v0.2.2</c> plays the lengths of
/// STK 5.0.1, as ample 1 and 2 did (plucked strings up to 40 cents flat at C6, flute 26-30 cents sharp, blowhole up to 210 cents sharp). A block that says
/// nothing plays the reading of its version.
/// </summary>
public static class PhysicalTuning
{
    /// <summary>The word of the exact tuning (the default from ample 3 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word of the tuning of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which a physical block without a tuning line plays <see cref="Exact"/>.</summary>
    public const int ExactSince = 3;

    /// <summary>The block types the tuning belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "physical" };

    /// <summary>The models whose sound the tuning changes; the step writes the legacy word only into blocks of these.</summary>
    public static readonly IReadOnlySet<string> Models = new HashSet<string>(StringComparer.Ordinal)
    {
        "stifkarp", "flute", "saxofony", "blowhole", "bowed", "plucked", "sitar", "mandolin", "guitar", "percflut",
    };

    /// <summary>
    /// Whether a physical block plays the exact tuning: the block's own <c>tuning</c> line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).
    /// Read from the block's own parameters, never through a reader that fills in the template default (the default is the ample 3 word).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsExact(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "tuning")?.Value;
        return IsExact(written, AmpleVersions.OfBlock(block, songVersion));
    }

    /// <summary>Whether a tuning word (null or empty when not written) plays the exact tuning in a block of <paramref name="blockVersion"/>.</summary>
    /// <param name="written">The value of the tuning line as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static bool IsExact(string? written, int blockVersion)
    {
        string word = Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
        return word.Length > 0 ? word != Legacy : blockVersion >= ExactSince;
    }

    /// <summary>The step from ample 2: a physical block of a model the tuning changes, with no tuning line, gets the legacy word written.</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "tuning")) return block;
        // the model as the renderer reads it: the written word, else the template default (clarinet, which the tuning does not change)
        string model = Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == "model")?.Value ?? string.Empty).Trim().Trim('"').Trim();
        if (!Models.Contains(model)) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("tuning", Legacy, block.Line)]);
    }
}
