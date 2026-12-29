using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The steps of a note pipeline that count bars or play notes again. Up to ample 3 <c>repeat</c>, <c>shift</c> in bars and <c>bars(a..b)</c> took every bar as long as the first one of the
/// clip, so after a change of the meter they were beside the bar line; and every pass of <c>repeat</c> kept the tie numbers of the first, so a tied note that filled the part was not struck
/// again. From ample 4 on the bars are those of the song and every pass has ties of its own (<c>note-steps exact</c>, the default); <c>note-steps ample-legacy-v0.3.2</c> keeps the old
/// reading. The twin is in <c>web/lib/note-pipeline.mjs</c> (the option <c>exactSteps</c>).
/// </summary>
public static partial class NoteSteps
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "note-steps";

    /// <summary>The word for the bars of the song and ties per pass (the default from ample 4 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a clip that says nothing has the new reading.</summary>
    public const int ExactFrom = 4;

    /// <summary>The rule. The notes of a clip are in the name of its take, so the rule is not.</summary>
    public static readonly SoundWord Word = new(Parameter, Exact, Legacy, ExactFrom, new HashSet<string>(StringComparer.Ordinal) { "midi-clip" }, HasSteps)
    {
        NamesTheTake = false,
        DiffersInSong = (clip, song) => (Calls(clip, song, "repeat") && (song.MayHaveTiedPieces || song.ElsewhereMayTie))
            || (!song.OneTempo && (Calls(clip, song, "repeat") || Calls(clip, song, "shift") || Calls(clip, song, "bars") || Calls(clip, song, "mask")
                || Calls(clip, song, "remove") || Calls(clip, song, "cut") || Calls(clip, song, "replace"))),
    };

    // a pipeline: plain notes, a melody and chords have no steps
    private static bool HasSteps(BlockNode clip) => NotePipeline.IsExpression(Notes(clip));

    private static string Notes(BlockNode clip) => clip.Parameters.LastOrDefault(p => p.Name == "notes")?.Value ?? string.Empty;

    // the step itself, or a helper of the song, whose body may have it. What an import or a module does is not seen: the old word is kept, and that alone is not told (AMP1150)
    private static bool Calls(BlockNode clip, SongFacts song, string step)
    {
        string notes = Notes(clip);
        bool said = StepCall().Matches(notes).Any(m => m.Groups[1].Value.Equals(step, StringComparison.OrdinalIgnoreCase));
        return said || (song.ReadsElsewhere && !song.QuietFolders) || song.Helpers.Any(h => notes.Contains(h, StringComparison.OrdinalIgnoreCase));
    }

    // whether a text can call one of the steps, itself or through something it names: a helper, another component
    internal static bool MayCall(string text, IEnumerable<string> names) =>
        StepCall().Matches(text).Any(m => Steps.Contains(m.Groups[1].Value)) || names.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    private static readonly HashSet<string> Steps = new(StringComparer.OrdinalIgnoreCase) { "repeat", "shift", "bars", "mask", "remove", "cut", "replace" };

    // a name and its bracket, with or without a space between them, as the reader of a pipeline takes them
    [GeneratedRegex(@"\b([a-z]+)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StepCall();
}
