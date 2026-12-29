using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// How many beats a bar has where the note language works out the notes of a clip: with a helper, a constant, a sum, a condition or <c>Note()</c>. It counts for a length
/// (<c>place(riff.notes, 4bars)</c>), for the steps in a helper (<c>bars</c>, <c>repeat</c>, <c>concat</c>), for notes that are written or baked there, and for the span of the result.
/// From ample 4 on it is the bar of the song's meter (<c>helper-bars meter</c>), as in a pipeline of steps alone; ample 3 and older counted four beats there in every meter, and
/// <c>helper-bars ample-legacy-v0.3.2</c> keeps that in a midi-clip. In 4/4 the two are the same. The twin is web/lib/helper-bars.mjs. @ample:helper-bars
/// </summary>
public static partial class HelperBars
{
    /// <summary>The name of the line.</summary>
    public const string Parameter = "helper-bars";

    /// <summary>The word of the song's meter (the default from ample 4 on).</summary>
    public const string Meter = "meter";

    /// <summary>The word that keeps the four beats of ample 3 and older; 0.3.2 is the last release that counted them.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The block types the word belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "midi-clip" };

    /// <summary>Whether a line of a block is this one. It is left out of the identity of a take: the notes it makes are in it.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    /// <returns>True for the line.</returns>
    public static bool IsLine(string type, string name) => name == Parameter && Types.Contains(type);

    /// <summary>Whether such a bar is one of the song's meter: the clip's own line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).</summary>
    /// <param name="block">The clip.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True for the song's meter, false for four beats.</returns>
    public static bool InMeter(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string word = WordOf(block);
        if (word.Equals(Legacy, StringComparison.OrdinalIgnoreCase)) return false;
        return word.Equals(Meter, StringComparison.OrdinalIgnoreCase) || AmpleVersions.OfBlock(block, songVersion) >= AmpleVersions.HelperBarsMeterFrom;
    }

    /// <summary>
    /// Whether the two readings may put the notes of a clip, or of a clip that reads it, in other places: the song is not in 4/4 and the language works out the notes. What an expression
    /// does with its bars is not looked for: also one that names none has a span in whole bars, which a loop, a repeat or another clip counts with.
    /// </summary>
    /// <param name="block">The clip, with its notes as they are written.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>True when they may; also when the declarations of the song are not known.</returns>
    public static bool MayChange(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        if (song.FourBeats || !Types.Contains(block.Type)) return false;
        return block.Parameters.LastOrDefault(p => p.Name == "notes")?.Value is { } notes && NotePipeline.IsExpression(notes) && (song.Declarations?.WorksOut(notes) ?? true);
    }

    /// <summary>Whether a line of the song may be notes that the language works out (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may, or when a declaration may come from a file the text does not show.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => Worked().IsMatch(line) || Elsewhere().IsMatch(line));
    }

    /// <summary>The step from ample 3: a clip that says nothing and that the two readings may play differently gets the word of the old one.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song) => MayChange(block, song) ? Keep(block) : block;

    /// <summary>The step when the song is not known: every clip with a pipeline gets the word (it reads the same in 4/4).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && block.Parameters.Any(p => p.Name == "notes" && NotePipeline.IsExpression(p.Value)) ? Keep(block) : block;
    }

    private static BlockNode Keep(BlockNode block) =>
        WordOf(block).Length > 0 ? block : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);

    private static string WordOf(BlockNode block) =>
        Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value ?? string.Empty).Trim().Trim('"').Trim();

    // a pipeline, or a notes line that does not begin with a written note (-> notes is a link)
    [GeneratedRegex(@"\|>|(?<!->\s*|[.\w-])notes(?:\s*""?\s*$|\s+""?\s*[^\s\d""-])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Worked();

    [GeneratedRegex(@"^\s*(?:import|use|embedded)\s", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Elsewhere();
}
