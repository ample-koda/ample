using System.Globalization;
using Ample.Tracker;

namespace Ample.Language;

/// <summary>
/// Writes the later tempos and meters of a song into its text: one entry added, changed or taken away, or all of them at once. An entry goes where the song keeps
/// them: on the composition line, or in its <c>timeline { }</c> block. A song that gets more than <see cref="SongTimeline.MostOnLine"/> of them gets the block.
/// Nothing is written that the song would be refused for: the edit says why.
/// </summary>
public static class TimelineEdits
{
    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("timeline.set", (text, op, ctx) => Set(text, ctx, op.TextOrNull("from"), op.TextOrNull("to"))),
        new("timeline.tempo", (text, op, ctx) => On(text, ctx, (doc, spec) => TempoAt(doc, spec, Bar(op), op.Number("tempo")))),
        new("timeline.meter", (text, op, ctx) => On(text, ctx, (doc, spec) => MeterAt(doc, spec, Bar(op), op.Whole("top"), op.Whole("bottom")))),
    ];

    /// <summary>Adds a later tempo or meter (no <paramref name="from"/>), changes it, or takes it away (no <paramref name="to"/>); both as the song writes them.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="from">The entry that is there, for example <c>tempo 140 at 17</c>.</param>
    /// <param name="to">The entry that comes in its place.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Set(string text, SongEditContext context, string? from, string? to) => On(text, context, (doc, spec) =>
    {
        TimelineEntry? old = null, next = null;
        if (!string.IsNullOrEmpty(from))
        {
            old = doc.Project?.Timeline?.Entries.FirstOrDefault(e => e.ToString() == from);
            if (old is null) return EditResult.Refuse("The song has changed: that tempo or meter is not there any more.");
        }

        if (!string.IsNullOrEmpty(to))
        {
            next = SongTimeline.Entry(to, spec, out string? problem);
            if (next is null) return EditResult.Refuse(problem ?? "That tempo or meter cannot be read.");
        }

        return old is null && next is null ? EditResult.Refuse("Nothing to change.") : Change(doc, spec, old, next);
    });

    /// <summary>Adds an entry.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data (the range of a tempo).</param>
    /// <param name="entry">The entry.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult Add(AmpleDocument doc, SpecData spec, TimelineEntry entry) => Change(doc, spec, null, entry);

    /// <summary>Takes an entry away.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="entry">An entry of the song's own timeline.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult Remove(AmpleDocument doc, SpecData spec, TimelineEntry entry) => Change(doc, spec, entry, null);

    /// <summary>Puts one entry in the place of another.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="old">An entry of the song's own timeline, or null to add one.</param>
    /// <param name="next">The new entry, or null to take the old one away.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult Change(AmpleDocument doc, SpecData spec, TimelineEntry? old, TimelineEntry? next)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        if (doc.Project is not { } project) return EditResult.Refuse("The song has no composition line.");
        IReadOnlyList<TimelineEntry> now = project.Timeline?.Entries ?? [];
        if (old is not null && !now.Contains(old)) return EditResult.Refuse("The song has changed: that tempo or meter is not there any more.");
        if (next is not null && Value(next, spec) is { } bad) return EditResult.Refuse(bad);
        List<TimelineEntry> after = [.. now.Where(e => e != old)];
        if (next is not null) after.Add(next);
        List<TimelineProblem> problems = [];
        SongTimeline? made = SongTimeline.Check(after, project, problems);
        if (problems.Count > 0) return EditResult.Refuse(problems[0].Message);
        if (next is not null && made?.Entries.Contains(next) != true) return EditResult.Refuse("The composition line says that already.");
        if (project.Timeline?.Block is { } block) return InBlock(doc, block, old, next);
        return All(doc, spec, made?.Entries ?? [], null, null);
    }

    /// <summary>Changes the tempo of a place: the later tempo that is in force there, or else the one of the composition line. What the tempo box does.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="bars">The place, from 1.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult TempoAt(AmpleDocument doc, SpecData spec, double bars, double tempo)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        if (!double.IsFinite(tempo) || tempo < spec.MinTempo || tempo > spec.MaxTempo)
        {
            return EditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"The tempo must be between {spec.MinTempo:0.##} and {spec.MaxTempo:0.##}."));
        }

        TimelineEntry? now = SongTimeline.InForce(doc.Project, bars, meter: false);
        if (now is null) return All(doc, spec, doc.Project?.Timeline?.Entries ?? [], tempo, null);
        TimelineEntry next = TimelineEntry.OfTempo(now.Bar, now.Beat, tempo, now.OverBars);
        return next.TempoTenThousandths == now.TempoTenThousandths ? new EditResult([], null) : Change(doc, spec, now, next);
    }

    /// <summary>Changes the meter of a bar: the later meter that is in force there, or else the one of the composition line.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="bars">The place, from 1.</param>
    /// <param name="top">The top number.</param>
    /// <param name="bottom">The bottom number.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult MeterAt(AmpleDocument doc, SpecData spec, double bars, int top, int bottom)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        TimelineEntry? now = SongTimeline.InForce(doc.Project, bars, meter: true);
        if (Value(TimelineEntry.OfMeter(1, top, bottom), spec) is { } bad) return EditResult.Refuse(bad);
        if (now is null) return All(doc, spec, doc.Project?.Timeline?.Entries ?? [], null, (top, bottom));
        return now.Numerator == top && now.Denominator == bottom ? new EditResult([], null) : Change(doc, spec, now, TimelineEntry.OfMeter(now.Bar, top, bottom));
    }

    /// <summary>Writes the tempo, the meter and every later entry of a song in one go.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="entries">The later tempos and meters.</param>
    /// <param name="tempo">The tempo at bar 1, or null to keep it.</param>
    /// <param name="meter">The meter at bar 1, or null to keep it.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult All(AmpleDocument doc, SpecData spec, IReadOnlyList<TimelineEntry> entries, double? tempo, (int Top, int Bottom)? meter)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(entries);
        if (doc.Project is not { } project || project.Line < 0 || project.Line >= doc.Lines.Count) return EditResult.Refuse("The song has no composition line.");
        string raw = doc.Lines[project.Line], bare = Comments.WithoutTrailing(raw);
        string indent = raw[..^raw.TrimStart().Length], comment = raw[bare.Length..];
        if (CompositionLine.Read(bare.Trim()) is not { } parts) return EditResult.Refuse("The composition line cannot be read; mend it in the source first.");
        if (entries.Select(e => Value(e, spec)).FirstOrDefault(p => p is not null) is { } bad) return EditResult.Refuse(bad);
        if (entries.Count > 0 && AmpleVersions.Of(project) < AmpleVersions.TimelineFrom)
        {
            return EditResult.Refuse($"A later tempo or meter needs ample {AmpleVersions.TimelineFrom}. Migrate the song first.");
        }

        ProjectInfo first = project with
        {
            Tempo = tempo ?? project.Tempo,
            MeterNumerator = meter?.Top ?? project.MeterNumerator,
            MeterDenominator = meter?.Bottom ?? project.MeterDenominator,
        };
        List<TimelineProblem> problems = [];
        IReadOnlyList<TimelineEntry> made = SongTimeline.Check(entries, first, problems)?.Entries ?? [];
        if (problems.Count > 0) return EditResult.Refuse(problems[0].Message);
        bool block = made.Count > 0 && (project.Timeline?.Block is not null || made.Count > SongTimeline.MostOnLine);
        CultureInfo plain = CultureInfo.InvariantCulture;
        CompositionLine.Parts next = parts with
        {
            Tempo = tempo is { } t ? t.ToString("0.####", plain) : parts.Tempo,
            MeterTop = meter is { } m ? (m == (4, 4) ? null : m.Top.ToString(plain)) : parts.MeterTop,
            MeterBottom = meter is { } n ? (n == (4, 4) ? null : n.Bottom.ToString(plain)) : parts.MeterBottom,
            Timeline = block ? [] : [.. made.Select(e => new CompositionLine.TimelineText(e.IsMeter ? "meter" : "tempo", e.Value(), -1))],
        };
        string line = indent + CompositionLine.Format(next) + (comment.Trim().Length > 0 ? "  " + comment.Trim() : string.Empty);
        List<string> body = block ? ["timeline {", .. made.Select(e => "  " + e), "}"] : [];
        List<TextEdit> edits = [];
        if (project.Timeline?.Block is { } old)
        {
            edits.Add(Whole(project.Line, raw, line));
            if (made.SequenceEqual(project.Timeline.Entries)) return new EditResult(edits, null);   // the block keeps its comments
            edits.Add(block
                ? new TextEdit(old.Open + 1, 1, old.Close + 1, doc.Lines[old.Close].Length + 1, string.Join('\n', body))
                : TakeAway(doc, old.Open, old.Close));
        }
        else
        {
            edits.Add(Whole(project.Line, raw, string.Join('\n', [line, .. body])));
        }

        return new EditResult(edits, null);
    }

    private static TextEdit Whole(int line, string raw, string text) => new(line + 1, 1, line + 1, raw.Length + 1, text);

    // whole lines with the line break that follows them, or the one before when they are the last of the song
    private static TextEdit TakeAway(AmpleDocument doc, int from, int to) => to + 1 < doc.Lines.Count
        ? new TextEdit(from + 1, 1, to + 2, 1, string.Empty)
        : from > 0
            ? new TextEdit(from, doc.Lines[from - 1].Length + 1, to + 1, doc.Lines[to].Length + 1, string.Empty)
            : new TextEdit(from + 1, 1, to + 1, doc.Lines[to].Length + 1, string.Empty);

    // one line of the block: the others keep their comments and their order
    private static EditResult InBlock(AmpleDocument doc, (int Open, int Close) block, TimelineEntry? old, TimelineEntry? next)
    {
        IReadOnlyList<TimelineEntry> now = doc.Project!.Timeline!.Entries;
        if (old is not null && next is not null && SamePlaceInOrder(now, old, next))
        {
            // the word before the value changes only when a meter becomes a tempo, which no editor does
            return old.IsMeter == next.IsMeter
                ? EditResult.Of(new TextEdit(old.Line + 1, old.Column + 1, old.Line + 1, old.Column + old.Length + 1, next.Value()))
                : EditResult.Refuse("A meter does not become a tempo.");
        }

        List<TextEdit> edits = [];
        string comment = string.Empty;
        if (old is not null)
        {
            if (next is null && now.Count == 1) return EditResult.Of(TakeAway(doc, block.Open, block.Close));   // the last entry takes the block with it
            string raw = doc.Lines[old.Line];
            comment = next is null ? string.Empty : raw[Comments.WithoutTrailing(raw).Length..].Trim();
            edits.Add(TakeAway(doc, old.Line, old.Line));
        }

        if (next is not null)
        {
            TimelineEntry? after = now.FirstOrDefault(e => e != old && Order(e, next) > 0);
            int at = after?.Line ?? block.Close;
            edits.Add(new TextEdit(at + 1, 1, at + 1, 1, "  " + next + (comment.Length > 0 ? "  " + comment : string.Empty) + "\n"));
        }

        return new EditResult(edits, null);
    }

    private static bool SamePlaceInOrder(IReadOnlyList<TimelineEntry> now, TimelineEntry old, TimelineEntry next) =>
        now.All(e => e == old || Math.Sign(Order(e, old)) == Math.Sign(Order(e, next)));

    private static double Order(TimelineEntry a, TimelineEntry b) =>
        a.Bar != b.Bar ? a.Bar - b.Bar : a.Beat.Value != b.Beat.Value ? a.Beat.Value - b.Beat.Value : (a.IsMeter ? 0 : 1) - (b.IsMeter ? 0 : 1);

    // why a value cannot be written, or null
    private static string? Value(TimelineEntry e, SpecData spec)
    {
        CultureInfo plain = CultureInfo.InvariantCulture;
        if (e.Bar is < 1 or > SongTimeline.LastBar) return string.Create(plain, $"Bars go from 1 to {SongTimeline.LastBar}.");
        if (e.IsMeter)
        {
            return e.Numerator is >= 1 and <= 16 && e.Denominator is 2 or 4 or 8 or 16 && e.Beat == Rational.One && e.OverBars == 0
                ? null
                : "The top number of a meter is 1 to 16 and the bottom number is 2, 4, 8 or 16, and it begins at the start of a bar.";
        }

        if (e.Tempo < spec.MinTempo || e.Tempo > spec.MaxTempo) return string.Create(plain, $"The tempo must be between {spec.MinTempo:0.##} and {spec.MaxTempo:0.##}.");
        return e.OverBars is < 0 or > SongTimeline.LastBar ? "A tempo takes 0 bars or more to get there." : e.Beat.Value < 1 ? "Beats count from 1." : null;
    }

    // the bar of an edit at a place of the song: a number from 1; bar 1 when none is given
    private static double Bar(SongEditOp op) => op.NumberOrNull("bar") is { } bar and >= 1 and <= SongTimeline.LastBar ? bar : 1;

    private static SongEditResult On(string text, SongEditContext context, Func<AmpleDocument, SpecData, EditResult> edit)
    {
        EditSteps steps = new(text, context);
        steps.Do(doc => edit(doc, steps.Spec));
        return steps.Result();
    }
}
