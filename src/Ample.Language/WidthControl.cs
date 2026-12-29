namespace Ample.Language;

/// <summary>
/// A control on the <c>width</c> of a width block (<c>width 90 + 70 * k.level</c>). Up to ample 3 the build read the first number and nothing else; from ample 4 on the width follows the control
/// (<c>width-control follow</c>, the default). <c>width-control ample-legacy-v0.3.2</c> keeps the first number.
/// </summary>
public static class WidthControl
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "width-control";

    /// <summary>The word for a width that follows (the default from ample 4 on).</summary>
    public const string Follow = "follow";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing follows its control.</summary>
    public const int FollowsFrom = 4;

    /// <summary>The rule. A width that follows has the control as an input, which its take is named after already.</summary>
    public static readonly SoundWord Word = new(Parameter, Follow, Legacy, FollowsFrom, new HashSet<string>(StringComparer.Ordinal) { "width" }, HasControl) { NamesTheTake = false };

    /// <summary>Whether a parameter of a block is a width that keeps the first number of its expression.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The name of the parameter.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it does not follow.</returns>
    public static bool Ignores(BlockNode block, string parameter, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "width" && parameter == "width" && !Word.IsNew(block, songVersion);
    }

    private static bool HasControl(BlockNode block) =>
        block.Sections.Count == 0 && block.Parameters.LastOrDefault(p => p.Name == "width") is { } width && ControlExpression.LooksLike(width.Value.Trim().Trim('"'));
}
