namespace Ample.Language;

/// <summary>
/// Whether swing and humanize move the hits of the built-in <c>beat-A</c> and <c>beat-B</c> of the sound of 0.1.32 (one rule for the build, the live twins and the
/// migration, #2601). <c>feel all</c> (ample 3) swings and humanizes those bars as it does a grid; <c>feel ample-legacy-v0.2.2</c> keeps them exactly on the
/// step, as ample 1 and 2 played them (the grid bars of the same block were moved in every version). A block that says nothing plays the reading of its version.
/// Swing moves odd steps only and every hit of the two beats is on an even step, so humanize is what is heard; swing follows the same rule for one reading.
/// </summary>
public static class DrumFeel
{
    /// <summary>The word of the reading from ample 3 on: every bar follows swing and humanize.</summary>
    public const string All = "all";

    /// <summary>The word of the reading of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which a block without a feel line plays <see cref="All"/>.</summary>
    public const int Since = 3;

    /// <summary>Whether the built-in beats of a drums block follow swing and humanize: its own <c>feel</c> line decides, else its version.</summary>
    /// <param name="block">The drums block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when they do.</returns>
    public static bool Moves(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string word = Clean(block.Parameters.LastOrDefault(p => p.Name == "feel")?.Value);
        return word.Length > 0 ? !word.Equals(Legacy, StringComparison.OrdinalIgnoreCase) : AmpleVersions.OfBlock(block, songVersion) >= Since;
    }

    /// <summary>
    /// The step from ample 2: a drums block of the built-in sound (kit ample-legacy-v0.1.32, builtin or kit/tape) that humanizes, and says no feel,
    /// gets the legacy word. Where the block plays no built-in beat the word changes nothing; swing alone moves no hit of the beats and needs no word.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "drums" || block.Parameters.Any(p => p.Name == "feel")) return block;
        string kit = Clean(block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value);
        // only the sound of 0.1.32 has the built-in beats: no kit is ample-circuit, a kit of voices or a folder plays grids (a folder that is missing plays silence)
        if (kit != DrumKitCatalog.Legacy && !DrumKitCatalog.LegacySpellings.Contains(kit, StringComparer.Ordinal)) return block;
        if (!Moved(block, "humanize")) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("feel", Legacy, block.Line)]);
    }

    // a humanize that is not 0 (a curve or a control counts as moving)
    private static bool Moved(BlockNode block, string name)
    {
        string value = Clean(block.Parameters.LastOrDefault(p => p.Name == name)?.Value).TrimEnd('%', ' ');
        return value.Length > 0
            && !(double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) && number == 0);
    }

    private static string Clean(string? value) => Comments.WithoutTrailing(value ?? string.Empty).Trim().Trim('"').Trim();
}
