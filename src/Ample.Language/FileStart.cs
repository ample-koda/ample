using System.Globalization;

namespace Ample.Language;

/// <summary>
/// Where the file of an <c>import-audio</c> block begins. <c>file-start exact</c> (the default from ample 4 on): at the block's first written placement, after its <c>offset</c>. In ample 3 a WAV of
/// 24 bits or more at the song's rate, played once, counted both the other way: <c>offset 1 s</c> cut a second off the file, and a block written <c>at 5 for 2, 1 for 2</c> began four bars into it.
/// <c>file-start ample-legacy-v0.3.2</c> keeps that. A 16-bit file, a loop and <c>takes 16</c> were always right. The twin is web/lib/file-start.mjs. @ample:file-start
/// </summary>
public static class FileStart
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "file-start";

    /// <summary>The word of the right place (the default from ample 4 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing begins its file in the right place.</summary>
    public const int ExactFrom = 4;

    /// <summary>The block types the word belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "import-audio" };

    /// <summary>Whether a line of a block is the <c>file-start</c> line. It is left out of the identity of a take: the plan names the new reading only where it is heard.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    /// <returns>True when it is.</returns>
    public static bool IsLine(string type, string name) => name == Parameter && Types.Contains(type);

    /// <summary>Whether the block says the old word: all that a renderer asks, for the build and the live chain read an older song through the steps (<see cref="AmpleVersions.ForBuild"/>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the reading of ample 3.</returns>
    public static bool IsLegacy(BlockNode block) => Word(block) == Legacy;

    /// <summary>
    /// Whether the file begins in the right place: the block's own line decides, else its version. <c>placements restart</c> is newer than ample 3, so a block that says it is right in every version.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it does.</returns>
    public static bool IsExact(BlockNode block, int songVersion) =>
        Word(block) is { Length: > 0 } word ? word != Legacy : ClipPlaces.Restarts(block) || AmpleVersions.OfBlock(block, songVersion) >= ExactFrom;

    /// <summary>
    /// Whether the two readings can differ for a block: it has an offset, or its first written placement is not its earliest, and it does not loop. The bits of the file are not known here.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True when they can.</returns>
    public static bool Matters(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return PlaysOnce(block) && (HasOffset(block) || (block.Parts.Count > 1 && !ClipPlaces.Restarts(block) && block.Parts[0].At != block.Parts.Min(p => p.At)));
    }

    /// <summary>Whether <c>placements restart</c> would move the sound of a block of ample 3, because it brings the right reading of the offset along: the edit then writes the old word too.</summary>
    /// <param name="block">The block, without the word.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it would.</returns>
    public static bool MovesWithRestart(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return AmpleVersions.OfBlock(block, songVersion) == ExactFrom - 1 && !IsExact(block, songVersion) && Word(block).Length == 0 && PlaysOnce(block) && HasOffset(block);
    }

    /// <summary>Whether a song may have such a block (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may be.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => line.Contains("import-audio", StringComparison.Ordinal));
    }

    /// <summary>The step from ample 3: a block that the two readings can play differently and that says nothing gets the old word.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !Types.Contains(block.Type) || !Matters(block) || ClipPlaces.Restarts(block) || block.Parameters.Any(p => p.Name == Parameter)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    private static string Word(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value.Trim().Trim('"').Trim() ?? string.Empty;
    }

    private static bool PlaysOnce(BlockNode block) =>
        block.Parameters.FirstOrDefault(p => p.Name == "loop")?.Value != "on" && block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value.Trim().Trim('"') != "16";

    // the number as the renderer reads it (ImportAudioRenderer.ShiftOf); 0 seconds and 0 beats are no offset
    private static bool HasOffset(BlockNode block)
    {
        string text = (block.Parameters.FirstOrDefault(p => p.Name == "offset")?.Value ?? string.Empty).Trim().Trim('"');
        string number = new([.. text.TakeWhile(c => char.IsDigit(c) || c is '.' or '-' or '+')]);
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double shift) && shift != 0;
    }
}
