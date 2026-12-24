using Ample.Tracker;

namespace Ample.Language;

/// <summary>An entry of the outline of a tracker file.</summary>
/// <param name="Name">What it is called: its name, or its word and number.</param>
/// <param name="Kind">channel, instrument, sample, pattern or sequence.</param>
/// <param name="Number">Its number as the text writes it.</param>
/// <param name="At">Its first line.</param>
/// <param name="LastLine">Its last line, from 1.</param>
public sealed record TrackerSymbol(string Name, string Kind, int Number, Location At, int LastLine);

/// <content>The same help for a <c>.ampletracker</c> file, which is one text without a song around it.</content>
public static partial class TrackerLanguage
{
    /// <summary>The extension of a tracker text.</summary>
    public const string Extension = ".ampletracker";

    /// <summary>The help text at a place of a tracker file, or null.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line, from 1.</param>
    /// <param name="col">The column, from 1.</param>
    /// <returns>The text, in Markdown.</returns>
    public static string? HoverInFile(string text, int line, int col) =>
        TrackerText.Hover(text, OffsetOf(text, line, col)) is { } help ? $"`{help.Title}`\n\n{help.Body}" : null;

    /// <summary>Where the pattern of an order, the instrument of a cell or the sample of an instrument stands in a tracker file.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line, from 1.</param>
    /// <param name="col">The column, from 1.</param>
    /// <returns>The place, or null.</returns>
    public static Location? DefinitionInFile(string text, int line, int col)
    {
        TrackerScore music = TrackerScore.OfText(text, null);
        return InText(music, music.Map!, OffsetOf(text, line, col)) is { } thing && SpanOf(music.Map!, thing) is { } span ? InFile(text, span) : null;
    }

    /// <summary>The outline of a tracker file, in the order of the text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The channels, instruments, samples, patterns and sequences.</returns>
    public static IReadOnlyList<TrackerSymbol> Outline(string text)
    {
        TrackerScore music = TrackerScore.OfText(text, null);
        TrackerModule module = music.Module;
        List<TrackerSymbol> found = [];
        Add(Kind.Channel, "channel", 1, module.Channels.Length);
        Add(Kind.Instrument, "instrument", 1, module.Instruments.Length);
        Add(Kind.Sample, "sample", 1, module.Samples.Length);
        Add(Kind.Pattern, "pattern", 0, module.Patterns.Length);
        Add(Kind.Sequence, "sequence", 1, module.Sequences.Length);
        return [.. found.OrderBy(s => s.At.Line)];

        void Add(Kind kind, string word, int first, int count)
        {
            for (int n = first; n < first + count; n++)
            {
                if (SpanOf(music.Map!, new Thing(kind, n)) is not { } span) continue;
                string name = TrackerScore.NameIn(text, span) is { Length: > 2 } quoted ? Plain(text, quoted) : $"{word} {n}";
                Location at = InFile(text, span);
                int last = InFile(text, new TextSpan(Math.Max(span.Start, span.Start + span.Length - 1), 1)).Line;
                found.Add(new TrackerSymbol(name, word, n, at, last));
            }
        }
    }

    /// <summary>The problems of a tracker file. Its helpers are not there: a fill line that calls a helper of a song says so (AMP7126).</summary>
    /// <param name="text">The text.</param>
    /// <param name="samples">Gives the sample files; null when they cannot be read here, and then a missing file is not told.</param>
    /// <returns>The problems at their lines and columns, in the order of the text. Columns count code points, as every diagnostic.</returns>
    public static IReadOnlyList<Diagnostic> Check(string text, TrackerSampleSource? samples)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        TrackerFillResult? fill = TrackerFill.Has(text) ? TrackerFill.Expand(text, null) : null;
        TrackerParse parse = TrackerText.Parse(fill?.Text ?? text, samples ?? (_ => null), TrackerLimits.Default, CancellationToken.None);
        List<Diagnostic> found = [];
        foreach (TrackerFillIssue issue in fill?.Issues ?? []) found.Add(At(lines, issue.Code, issue.Severity, issue.Line, issue.Column, issue.EndColumn, issue.Message, string.Empty));
        foreach (TrackerIssue issue in parse.Issues.Where(i => samples is not null || i.Code != "AMP7021"))
        {
            int line = Math.Max(0, issue.Place.Line - 1), column = Math.Max(0, issue.Place.Column - 1), end = Math.Max(column + 1, issue.Place.EndColumn - 1);
            if (fill is not null && line < fill.Lines.Count)
            {
                TrackerFillLine from = fill.Lines[line];
                (line, column, end) = (from.Line, from.Column(column), Math.Max(from.Column(column) + 1, from.Column(end)));
            }

            Severity severity = issue.Severity switch { TrackerSeverity.Error => Severity.Error, TrackerSeverity.Warning => Severity.Warning, _ => Severity.Info };
            found.Add(At(lines, issue.Code, severity, line, column, end, issue.Message, issue.Fix ?? string.Empty));
        }

        return [.. found.OrderBy(d => d.Line).ThenBy(d => d.Col)];
    }

    /// <summary>The bodies of <c>source { }</c> in a text, found by their lines alone, for an editor that colours before the song is parsed.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>For each body its first line, the line behind it (both from 0) and the spaces its lines have before the text.</returns>
    public static IReadOnlyList<(int First, int End, int Indent)> Bodies(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<(int, int, int)> found = [];
        int block = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            string raw = lines[i], line = raw.Trim();
            int indent = raw.Length - raw.TrimStart().Length;
            if (block < 0)
            {
                if (line.StartsWith("tracker ", StringComparison.Ordinal) && line.EndsWith('{')) block = indent;
                continue;
            }

            if (line == "}" && indent <= block)
            {
                block = -1;
                continue;
            }

            if (RawBodies.NameOf("tracker", line) is null) continue;
            int end = i + 1;
            while (end < lines.Count)
            {
                string next = lines[end];
                if (RawBodies.IsOutside(next, indent) || RawBodies.Closes(next, raw)) break;
                end++;
            }

            found.Add((i + 1, end, indent + 2));
            i = end - 1;
        }

        return found;
    }

    private static Diagnostic At(string[] lines, string code, Severity severity, int line, int column, int end, string message, string hint)
    {
        string raw = line < lines.Length ? lines[line] : string.Empty;
        int from = CodePoints(raw, column), to = Math.Max(from + 1, CodePoints(raw, end));
        return new Diagnostic(code, severity, line + 1, from + 1, to + 1, message, hint, null, null);
    }

    private static int CodePoints(string line, int units)
    {
        int count = 0;
        for (int i = 0; i < Math.Min(units, line.Length); i++) if (!char.IsLowSurrogate(line[i])) count++;
        return count;
    }
}
