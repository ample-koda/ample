using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// How often <c>loop N</c> plays a midi-clip whose notes are a pipeline (<c>notes riff.notes |> transpose(5)</c>, <c>loop 2</c>). From ample 4 on it plays N times (<c>loop-count exact</c>),
/// like a clip with written notes and like what another block reads from the clip. In a build of ample 3 and older the pipeline wrote its notes with the loop in them and the clip looped them
/// again: N times N, as far as the clip is long. <c>loop-count ample-legacy-v0.3.1</c> keeps that. <c>loop on</c>, <c>loop until</c> and <c>placements restart</c> were always right. The
/// twin is web/lib/clip-loop.mjs; spec-tests/clip-loop/cases.json holds both to it.
/// </summary>
public static partial class LoopCount
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "loop-count";

    /// <summary>The word of N times (the default from ample 4 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word that keeps the N times N of ample 3 and older.</summary>
    public const string Legacy = "ample-legacy-v0.3.1";

    /// <summary>The version from which a clip that says nothing plays N times.</summary>
    public const int ExactFrom = 4;

    /// <summary>The block types the word belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "midi-clip" };

    /// <summary>Whether the clip plays its loop once over (N times): its own line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).</summary>
    /// <param name="block">The clip.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it plays N times, false when it plays N times N.</returns>
    public static bool IsExact(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string word = block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        return word.Length > 0 ? word != Legacy : AmpleVersions.OfBlock(block, songVersion) >= ExactFrom;
    }

    /// <summary>The times a clip with a pipeline and <c>loop N</c> plays (2 or more), or null for a clip the two readings play the same.</summary>
    /// <param name="block">The clip, with its notes as they are written.</param>
    /// <returns>N, or null.</returns>
    public static int? Times(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || ClipPlaces.Restarts(block)) return null;
        string? Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value;
        return Value("notes") is { } notes && NotePipeline.IsExpression(notes) && ClipLoop.TryParse(Value("loop"), out ClipLoop? loop) && loop is { Plays: > 1 and < int.MaxValue } counted
            ? counted.Plays : null;
    }

    /// <summary>Whether a line of the song may be a loop of a clip (<see cref="UpgradeStep.InText"/>): without one no clip can be read in two ways.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may be.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => LoopLine().IsMatch(line));
    }

    [GeneratedRegex(@"(?:^|[;{])\s*loop\s", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LoopLine();

    /// <summary>The step from ample 3: a clip that the two readings play differently and that says nothing gets the word of the old one.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block) =>
        Times(block) is null || block.Parameters.Any(p => p.Name == Parameter)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
}
