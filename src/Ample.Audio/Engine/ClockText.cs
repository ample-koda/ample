using System.Globalization;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Writes the places of a curve that are counted in bars as seconds on the clock of the song. A renderer reads <c>auto(1:0, 9:12)</c> with bars of one length; in a
/// song with later tempos or meters the bars differ, so the text it gets says <c>auto(0s:0, 14.4s:12)</c>, and every reader of curves (the build, the live chain) plays
/// it at the right frames without a rule of its own. Between two points a curve stays a straight line in time. A text that is not a curve, or is not written well, is
/// given back as it is: the reader says what is wrong with it.
/// </summary>
public static class ClockText
{
    /// <summary>The text of a curve with its places in seconds.</summary>
    /// <param name="text">A parameter value, a section option or the curve of a clip.</param>
    /// <param name="clock">The clock of the song, from the bar where bar 1 of the block lies.</param>
    /// <returns>The text; the same one when nothing in it is counted in bars.</returns>
    public static string Rewrite(string text, SongClock clock)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.IsConstant || !text.Contains('(', StringComparison.Ordinal)) return text;
        string t = text.Trim();
        bool quoted = t.Length > 1 && t[0] == '"' && t[^1] == '"';
        if (quoted) t = t[1..^1].Trim();
        string? made = t.StartsWith("auto(", StringComparison.Ordinal) ? Auto(t, clock)
            : t.StartsWith("lfo(", StringComparison.Ordinal) ? Lfo(t, clock)
            : t.StartsWith("env(", StringComparison.Ordinal) ? Envelope(t, clock)
            : Fades.Is(t) ? Fade(t, clock)
            : RandomCurves.Is(t) ? Drawn(t, clock)
            : null;
        return made is null || made == t ? text : quoted ? "\"" + made + "\"" : made;
    }

    /// <summary>The block with every curve in its parameters and section options in seconds.</summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template (a fade reads its place from the defaults when the block does not write it).</param>
    /// <param name="clock">The clock of the song, from the bar where the block starts.</param>
    /// <returns>The block itself when nothing changes, else a copy.</returns>
    public static BlockNode Rewrite(BlockNode block, TemplateSpec template, SongClock clock)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.IsConstant) return block;
        List<Parameter> parameters = [.. block.Parameters.Select(p => p with { Value = Rewrite(p.Value, clock) })];
        if (block.Type is "fade" or "crossfade") Place(parameters, block, template, clock);
        bool flat = !parameters.SequenceEqual(block.Parameters), nested = Changes(block.Sections, clock);
        if (!flat && !nested) return block;
        BlockNode copy = nested ? block.CopyHeader(Sections(block.Sections, clock)) : block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(parameters);
        return copy;
    }

    /// <summary>A frame as the seconds of a curve point: enough digits that the reader finds the same frame at every sample rate.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="rate">Frames per second.</param>
    /// <returns>For example <c>14.4s</c>.</returns>
    public static string Seconds(long frame, int rate) => Math.Round((decimal)frame / rate, 10).ToString("0.##########", CultureInfo.InvariantCulture) + "s";

    private static string Point(double bars, SongClock clock) => Seconds((long)Math.Round(clock.FrameAt(bars)), clock.Rate);

    private static string? Auto(string t, SongClock clock)
    {
        if (!AutoPoints.TrySplit(t, true, out List<(string Position, string Value)> parts)) return null;
        List<string> points = [];
        foreach ((string position, string value) in parts)
        {
            string at = position.Trim();
            if (at.EndsWith('s') || at.EndsWith('S'))
            {
                points.Add(at + ":" + value.Trim());
                continue;
            }

            if (!double.TryParse(at, NumberStyles.Float, CultureInfo.InvariantCulture, out double bars) || !(bars >= 1) || bars > SongTimeline.LastBar) return null;
            points.Add(Point(bars, clock) + ":" + value.Trim());
        }

        return points.Count == 0 ? null : Joined(points);
    }

    // the triangle of Automation.Lfo, up to bar 257
    private static string? Lfo(string t, SongClock clock)
    {
        string[] parts = Words(t, 4);
        if (parts.Length != 3 || !Whole(parts[0], 2, out int period) || period % 2 != 0) return null;
        List<string> points = [];
        for (int bar = 1, n = 0; bar <= 257; bar += period / 2, n++) points.Add(Point(bar, clock) + ":" + parts[n % 2 == 0 ? 1 : 2]);
        return Joined(points);
    }

    // the points of Automation.Envelope
    private static string? Envelope(string t, SongClock clock)
    {
        string[] parts = Words(t, 4);
        if (parts.Length != 6 || !Whole(parts[0], 1, out int start) || !Whole(parts[1], 1, out int rise) || !Whole(parts[2], 0, out int hold) || !Whole(parts[3], 1, out int fall)) return null;
        if ((long)start + rise + hold + fall > SongTimeline.LastBar) return null;
        List<string> points = [Point(start, clock) + ":" + parts[4], Point(start + rise, clock) + ":" + parts[5]];
        if (hold > 0) points.Add(Point(start + rise + hold, clock) + ":" + parts[5]);
        points.Add(Point(start + rise + hold + fall, clock) + ":" + parts[4]);
        return Joined(points);
    }

    private static string? Drawn(string t, SongClock clock)
    {
        try
        {
            return Joined(RandomCurves.Points(t, clock).Select(p => Seconds(p.Sample, clock.Rate) + ":" + p.Value.ToString(CultureInfo.InvariantCulture)));
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // the reader refuses the text with its own message
        }
    }

    private static string? Fade(string t, SongClock clock)
    {
        int open = t.IndexOf('(', StringComparison.Ordinal);
        string[] parts = Words(t, open + 1);
        if (parts.Length is < 2 or > 3) return null;
        FadeSpec spec;
        try
        {
            spec = Fades.Parse(t);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }

        if (spec.Start.Seconds && spec.Length.Seconds) return null;
        (string start, string length) = FadeTimes(spec, clock);
        return t[..(open + 1)] + start + ", " + length + (parts.Length == 3 ? ", " + parts[2] : string.Empty) + ")";
    }

    // start and length of a fade on the clock: the millionths of a second are rounded up, because Fades rounds down to a frame
    private static (string Start, string Length) FadeTimes(FadeSpec spec, SongClock clock)
    {
        double from = spec.Start.Seconds ? spec.Start.Micro * clock.Rate / 1_000_000 : Math.Floor(clock.FrameAt(spec.Start.Micro / 1e6));
        double to = spec.Length.Seconds ? from + (spec.Length.Micro * clock.Rate / 1_000_000) : Math.Floor(clock.FrameAt(clock.BarsAt(from) + (spec.Length.Micro / 1e6)));
        return (Micros((long)from, clock.Rate), Micros(Math.Max(1, (long)to - (long)from), clock.Rate));
    }

    private static string Micros(long frames, int rate) =>
        (((frames * 1_000_000) + rate - 1) / rate / 1_000_000m).ToString("0.######", CultureInfo.InvariantCulture) + "s";

    // a fade block says its place in two parameters
    private static void Place(List<Parameter> parameters, BlockNode block, TemplateSpec template, SongClock clock)
    {
        string Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        FadeSpec spec;
        try
        {
            spec = Fades.Parse(Fades.Expression(true, Value("start"), Value("length"), "lin"));
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return;   // the renderer says what is wrong with it
        }

        (string start, string length) = FadeTimes(spec, clock);
        parameters.RemoveAll(p => p.Name is "start" or "length");
        parameters.Add(new Parameter("start", start, block.Line));
        parameters.Add(new Parameter("length", length, block.Line));
    }

    private static bool Changes(IReadOnlyList<SectionNode> sections, SongClock clock) =>
        sections.Any(s => s.Parameters.Any(p => !ReferenceEquals(Rewrite(p.Value, clock), p.Value)) || Changes(s.Sections, clock));

    internal static List<SectionNode> Sections(IReadOnlyList<SectionNode> sections, SongClock clock)
    {
        List<SectionNode> copies = [];
        foreach (SectionNode s in sections)
        {
            SectionNode copy = new() { Kind = s.Kind, Label = s.Label, Path = s.Path, Line = s.Line, Column = s.Column, CloseLine = s.CloseLine, CloseColumn = s.CloseColumn };
            copy.Parameters.AddRange(s.Parameters.Select(p => p with { Value = Rewrite(p.Value, clock) }));
            copy.Sections.AddRange(Sections(s.Sections, clock));
            copies.Add(copy);
        }

        return copies;
    }

    private static string[] Words(string t, int from) => t.EndsWith(')') ? t[from..^1].Split(',', StringSplitOptions.TrimEntries) : [];

    private static bool Whole(string text, int least, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= least && value <= SongTimeline.LastBar;

    private static string Joined(IEnumerable<string> points) => "auto(" + string.Join(", ", points) + ")";
}
