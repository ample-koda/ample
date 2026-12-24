using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The tempo of the song as the transport bar writes it: the number after <c>tempo</c> in the composition line and nothing else of that line. In a song with later tempos it is the
/// tempo at bar 1; the later ones keep their numbers (<see cref="TimelineEdits"/> changes those).
/// </summary>
public static class SongTempoEdits
{
    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("song.tempo", (text, op, ctx) => Set(text, ctx, op.Number("tempo"))),
    ];

    /// <summary>Writes the tempo at bar 1.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="tempo">Beats per minute, kept to four decimals.</param>
    /// <returns>The result; the same text when the song has that tempo already.</returns>
    public static SongEditResult Set(string text, SongEditContext context, double tempo)
    {
        EditSteps steps = new(text, context);
        steps.Do(doc => Number(doc, steps.Spec, tempo));
        return steps.Result();
    }

    private static EditResult Number(AmpleDocument doc, SpecData spec, double tempo)
    {
        CultureInfo plain = CultureInfo.InvariantCulture;
        if (!double.IsFinite(tempo) || tempo < spec.MinTempo || tempo > spec.MaxTempo)
        {
            return EditResult.Refuse(string.Create(plain, $"The tempo must be between {spec.MinTempo:0.##} and {spec.MaxTempo:0.##}."));
        }

        if (doc.Project is not { } project || project.Line < 0 || project.Line >= doc.Lines.Count) return EditResult.Refuse("The song has no composition line.");
        string raw = doc.Lines[project.Line], bare = Comments.WithoutTrailing(raw).Trim();
        if (CompositionLine.Read(bare) is not { TempoIndex: >= 0 } parts) return EditResult.Refuse("The composition line cannot be read; mend it in the source first.");
        string next = tempo.ToString("0.####", plain);
        if (double.TryParse(parts.Tempo, NumberStyles.Float, plain, out double now) && now.ToString("0.####", plain) == next) return new EditResult([], null);
        if (project.Timeline is { Entries.Count: > 0 } timeline)
        {
            List<TimelineProblem> problems = [];
            SongTimeline.Check(timeline.Entries, project with { Tempo = tempo }, problems);
            if (problems.Count > 0) return EditResult.Refuse(problems[0].Message);
        }

        int column = raw.Length - raw.TrimStart().Length + parts.TempoIndex;
        return EditResult.Of(new TextEdit(project.Line + 1, column + 1, project.Line + 1, column + parts.Tempo.Length + 1, next));
    }
}
