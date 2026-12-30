namespace Ample.Language;

/// <summary>
/// The curves of a delay (time, feedback), a reverb (size, decay) and a distortion (mix) on a float take (one rule for the build, the migration and the browser twin). The 16-bit
/// path followed them from the start (curves step 9, #1787); the float path of ample 3 (v0.3.0) did not: a parameter with a curve there played the block's
/// default (reverb size 50 % and decay 60 %, delay time 250 ms and feedback 35 %; measured on v0.3.0, the same bytes), and a distortion played a mix curve
/// (auto, lfo, env, a fade or a control) at 100 %, its default, without the dry sound. From ample 4 the float path follows
/// them too. <c>curves ample-legacy-v0.3.0</c> keeps the float reading of ample 3 in a block; <c>curves follow</c> asks for the curves.
/// A block that says nothing plays the reading of its version. A delay or reverb with sections does not take the line (its room has its own path); a
/// distortion with sections does (saturation { model ample } runs the plain options).
/// </summary>
public static class RoomCurves
{
    /// <summary>The word of the curves (the default from ample 4 on).</summary>
    public const string Follow = "follow";

    /// <summary>The word of the float reading of ample 3: a parameter with a curve plays the block's default (0.3.0 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.3.0";

    /// <summary>The version from which a float delay or reverb without a curves line follows its curves.</summary>
    public const int FollowsFrom = 4;

    /// <summary>The block types the line belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "delay", "reverb", "distortion" };

    /// <summary>The parameters of a type that can follow a curve on this path (delay: time, feedback; reverb: size, decay; distortion: mix).</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The names, or none.</returns>
    public static IReadOnlyList<string> Parameters(string type) => type switch
    {
        "delay" => ["time", "feedback"],
        "reverb" => ["size", "decay"],
        "distortion" => ["mix"],
        _ => [],
    };

    /// <summary>Whether a block of <see cref="Types"/> takes the line: a delay or reverb without sections, any distortion.</summary>
    /// <param name="block">The block.</param>
    public static bool TakesLine(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && (block.Type == "distortion" || block.Sections.Count == 0);
    }

    /// <summary>Whether the float path of a block follows its curves: its own curves line, else its version.</summary>
    /// <param name="block">The block.</param>
    /// <param name="version">The version the block is read as.</param>
    public static bool Follows(BlockNode block, int version)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "curves")?.Value;
        string word = Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
        if (word.Equals(Legacy, StringComparison.OrdinalIgnoreCase)) return false;
        if (word.Equals(Follow, StringComparison.OrdinalIgnoreCase)) return true;
        return version >= FollowsFrom;
    }

    /// <summary>
    /// The curves word of a block as a reader of its values gives it: its own line, else the word of its version. The template's default is the word of ample 4,
    /// so a reader never gives that one.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="version">The version the block is read as.</param>
    /// <returns><see cref="Follow"/> or <see cref="Legacy"/>.</returns>
    public static string WordOf(BlockNode block, int version) => Follows(block, version) ? Follow : Legacy;

    /// <summary>Whether a block has a curve (auto, lfo, env, a fade on a mix, or a control) on one of its <see cref="Parameters(string)"/>.</summary>
    /// <param name="block">The block.</param>
    public static bool HasCurve(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        IReadOnlyList<string> names = Parameters(block.Type);
        if (block.ControlRefs.Any(c => names.Contains(c.Parameter))) return true;
        return block.Parameters.Any(p => names.Contains(p.Name) && IsCurve(p.Name, p.Value));
    }

    /// <summary>
    /// The step from ample 3: a block that takes the line (<see cref="TakesLine"/>), has no curves line and has a curve gets the old reading, written; any other block is left
    /// as it is (it sounds the same). A 16-bit block keeps its sound either way, so the word is written whatever the takes of the song.
    /// </summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !TakesLine(block) || block.Parameters.Any(p => p.Name == "curves") || !HasCurve(block)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("curves", Legacy, block.Line)]);
    }

    // a mix also takes fadein(...) and fadeout(...), which the build reads as a curve on it
    private static bool IsCurve(string name, string value)
    {
        string text = Comments.WithoutTrailing(value).Trim().Trim('"').Trim();
        return NoteCatalog.CurveFunctions.Any(f => text.StartsWith(f + "(", StringComparison.Ordinal))
            || (name == "mix" && (text.StartsWith("fadein(", StringComparison.Ordinal) || text.StartsWith("fadeout(", StringComparison.Ordinal)));
    }
}
