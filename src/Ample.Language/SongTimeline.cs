using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Tracker;
using Ample.Tracker.Foundations;

namespace Ample.Language;

/// <summary>A later tempo or meter of a song, read from its text.</summary>
/// <param name="IsMeter">True for a meter, false for a tempo.</param>
/// <param name="Bar">The bar it begins in, from 1.</param>
/// <param name="Beat">The beat it begins at, from 1, in quarter notes; always 1 for a meter.</param>
/// <param name="TempoTenThousandths">The tempo in ten thousandths of a beat per minute; 0 for a meter.</param>
/// <param name="OverBars">How many bars a tempo takes to get there; 0 for at once.</param>
/// <param name="Numerator">The top number of a meter; 0 for a tempo.</param>
/// <param name="Denominator">The bottom number of a meter; 0 for a tempo.</param>
/// <param name="Line">The line it is written on (0-based).</param>
/// <param name="Column">The column of its value (0-based).</param>
/// <param name="Length">The length of its value.</param>
public sealed record TimelineEntry(
    bool IsMeter, int Bar, Rational Beat, int TempoTenThousandths, int OverBars, int Numerator, int Denominator, int Line = -1, int Column = -1, int Length = 0)
{
    /// <summary>Gets the tempo in beats per minute; 0 for a meter.</summary>
    public double Tempo => TempoTenThousandths / 10000.0;

    /// <summary>A tempo from a place on.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="beat">From 1, in quarter notes.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="over">How many bars it takes to get there; 0 for at once.</param>
    /// <returns>The entry, without a place in a text.</returns>
    public static TimelineEntry OfTempo(int bar, Rational beat, double tempo, int over = 0) => new(false, bar, beat, (int)Math.Floor((tempo * 10000) + 0.5), over, 0, 0);

    /// <summary>A meter from a bar on.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="numerator">The top number.</param>
    /// <param name="denominator">The bottom number.</param>
    /// <returns>The entry, without a place in a text.</returns>
    public static TimelineEntry OfMeter(int bar, int numerator, int denominator) => new(true, bar, Rational.One, 0, 0, numerator, denominator);

    /// <summary>What follows the word in the text: <c>140 at 17:3 over 4</c> or <c>7/8 at 9</c>.</summary>
    /// <returns>The value as the song writes it.</returns>
    public string Value()
    {
        CultureInfo plain = CultureInfo.InvariantCulture;
        if (IsMeter) return string.Create(plain, $"{Numerator}/{Denominator} at {Bar}");
        string beat = Beat.Numerator == Beat.Denominator ? string.Empty : ":" + BeatText(Beat);
        string over = OverBars == 0 ? string.Empty : " over " + OverBars.ToString(plain);
        return (TempoTenThousandths / 10000m).ToString("0.####", plain) + " at " + Bar.ToString(plain) + beat + over;
    }

    /// <summary>The entry as a line of the song.</summary>
    /// <returns>For example <c>tempo 140 at 17</c>.</returns>
    public override string ToString() => (IsMeter ? "meter " : "tempo ") + Value();

    // a whole beat or one that ends within three decimals as a number, any other as a fraction
    private static string BeatText(Rational beat)
    {
        decimal value = (decimal)beat.Numerator / beat.Denominator, rounded = Math.Round(value, 3);
        return value == rounded
            ? value.ToString("0.###", CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{beat.Numerator}/{beat.Denominator}");
    }
}

/// <summary>Something wrong with an entry of the timeline.</summary>
/// <param name="Code">The diagnostic code.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Hint">What to write instead.</param>
/// <param name="Line">The line (0-based).</param>
/// <param name="Column">The column of the value (0-based).</param>
/// <param name="Length">The length of the value.</param>
public sealed record TimelineProblem(string Code, string Message, string Hint, int Line, int Column, int Length);

/// <summary>
/// The later tempos and meters of a song: <c>tempo 140 at 17</c>, <c>tempo 90 at 33 over 4</c>, <c>meter 7/8 at 9</c>, on the composition line or one per line in a
/// <c>timeline { }</c> block. The entries are in the order of the song and are checked: <see cref="SongClock"/> can always be made from them. Twin: web/lib/song-timeline.mjs.
/// </summary>
public sealed partial class SongTimeline : IEquatable<SongTimeline>
{
    /// <summary>The last bar an entry may name.</summary>
    public const int LastBar = 65536;

    /// <summary>Above so many entries a writer uses the block form.</summary>
    public const int MostOnLine = 8;

    private readonly string text;

    /// <summary>Makes a timeline from entries that are known to be right (sorted here).</summary>
    /// <param name="entries">The entries.</param>
    public SongTimeline(IEnumerable<TimelineEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Entries = [.. entries.OrderBy(e => e.Bar).ThenBy(e => e.Beat.Value).ThenBy(e => e.IsMeter ? 0 : 1)];
        text = string.Join(';', Entries.Select(e => e.ToString()));
    }

    /// <summary>Gets the entries, first the ones that begin first.</summary>
    public IReadOnlyList<TimelineEntry> Entries { get; }

    /// <summary>Gets the first and the last line of the <c>timeline { }</c> block (0-based), or null when the entries stand on the composition line.</summary>
    public (int Open, int Close)? Block { get; init; }

    /// <summary>The entries of the map this song makes: the tempo of the composition line at bar 1, then the later ones.</summary>
    /// <param name="first">The tempo of the composition line.</param>
    /// <returns>The tempos.</returns>
    public IReadOnlyList<TempoEntry> Tempos(double first) =>
        [new TempoEntry(1, Rational.One, (int)Math.Floor((first * 10000) + 0.5)),
            .. Entries.Where(e => !e.IsMeter).Select(e => new TempoEntry(e.Bar, e.Beat, e.TempoTenThousandths, e.OverBars))];

    /// <summary>The meters of the map this song makes.</summary>
    /// <param name="numerator">The top number of the composition line.</param>
    /// <param name="denominator">Its bottom number.</param>
    /// <returns>The meters.</returns>
    public IReadOnlyList<MeterEntry> Meters(int numerator, int denominator) =>
        [new MeterEntry(1, numerator, denominator), .. Entries.Where(e => e.IsMeter).Select(e => new MeterEntry(e.Bar, e.Numerator, e.Denominator))];

    /// <summary>
    /// A song that takes over the tempo of another one that plays it (<c>tempo song</c> of an imported song): the tempo where it begins and the later tempos of that song, each at
    /// the same number of quarter notes from there. It keeps its own meters, and its own later tempos are gone.
    /// </summary>
    /// <param name="inner">The composition line of the song that is played.</param>
    /// <param name="outer">The composition line of the song that plays it.</param>
    /// <param name="origin">The bar of that song where it begins, from 1.</param>
    /// <returns>The composition line it plays with.</returns>
    public static ProjectInfo Follow(ProjectInfo inner, ProjectInfo outer, int origin)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(outer);
        List<TimelineEntry> entries = [.. inner.Timeline?.Entries.Where(e => e.IsMeter) ?? []];
        if (outer.Timeline is not { } later || later.Entries.All(e => e.IsMeter))
        {
            return inner with { Tempo = outer.Tempo, Timeline = entries.Count == 0 ? null : new SongTimeline(entries) };
        }

        double first = SongClock.Of(outer, 44_100).From(origin).TempoAt(0);
        ClipBars there = ClipBars.Of(outer, 1), here = ClipBars.Of(inner with { Timeline = entries.Count == 0 ? null : new SongTimeline(entries) }, 1);
        long zero = there.Start(origin);
        foreach (TimelineEntry e in later.Entries.Where(e => !e.IsMeter))
        {
            long beat = (long)Math.Round((e.Beat.Value - 1) * NotePipeline.Beat), from = there.Start(e.Bar) + beat, to = there.Start(e.Bar + e.OverBars) + beat;
            if (to <= zero) continue;   // TempoAt has it
            // one that is on its way where the song begins goes on from there: a millionth of a beat later, since the first place is that of the tempo it begins with
            (int bar, long at) = here.Place(Math.Max(from - zero, 1));
            if (bar > LastBar) break;
            long length = to - Math.Max(from, zero);
            int over = e.OverBars == 0 ? 0 : Math.Max(1, (int)Math.Round(length / (double)here.Length(bar)));
            entries.Add(new TimelineEntry(false, bar, new Rational(NotePipeline.Beat + at, NotePipeline.Beat), e.TempoTenThousandths, over, 0, 0));
        }

        return inner with { Tempo = first, Timeline = entries.Count == 0 ? null : new SongTimeline(entries) };
    }

    /// <inheritdoc/>
    public bool Equals(SongTimeline? other) => other is not null && text == other.text;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as SongTimeline);

    /// <inheritdoc/>
    public override int GetHashCode() => text.GetHashCode(StringComparison.Ordinal);

    /// <summary>The entries as text, a semicolon between them.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => text;

    [GeneratedRegex("^(?<value>[0-9./]+)[ \\t]+at[ \\t]+(?<bar>[0-9]+)(?::(?<beat>[0-9]+(?:\\.[0-9]+)?|[0-9]+/[0-9]+))?(?:[ \\t]+over[ \\t]+(?<over>[0-9]+))?$",
        RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Shape();

    /// <summary>Reads the entries of a song and says what is wrong with them; an entry that is wrong is left out.</summary>
    /// <param name="written">The entries as written, with their line.</param>
    /// <param name="project">The composition line: the tempo and the meter at bar 1.</param>
    /// <param name="minTempo">The lowest tempo.</param>
    /// <param name="maxTempo">The highest tempo.</param>
    /// <param name="problems">Gets what is wrong.</param>
    /// <returns>The timeline, or null when nothing is left.</returns>
    public static SongTimeline? Read(
        IReadOnlyList<(int Line, CompositionLine.TimelineText Text)> written, ProjectInfo project, double minTempo, double maxTempo, List<TimelineProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(problems);
        List<TimelineEntry> read = [];
        foreach ((int line, CompositionLine.TimelineText t) in written)
        {
            if (One(line, t, minTempo, maxTempo, problems) is { } entry) read.Add(entry);
        }

        return Check(read, project, problems);
    }

    /// <summary>Reads one entry as an editor sends it: <c>tempo 140 at 17 over 4</c> or <c>meter 7/8 at 9</c>.</summary>
    /// <param name="text">The entry.</param>
    /// <param name="spec">The language data (the range of a tempo).</param>
    /// <param name="problem">Why it cannot be read, or null.</param>
    /// <returns>The entry without a place in a text, or null.</returns>
    public static TimelineEntry? Entry(string text, SpecData spec, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        string[] words = text.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 2 || words[0] is not ("tempo" or "meter"))
        {
            problem = "An entry is a tempo or a meter with its place, for example tempo 140 at 17 or meter 7/8 at 9.";
            return null;
        }

        List<TimelineProblem> problems = [];
        TimelineEntry? read = One(-1, new CompositionLine.TimelineText(words[0], words[1].Trim(), -1), spec.MinTempo, spec.MaxTempo, problems);
        problem = read is null ? problems[0].Message : null;
        return read is null ? null : read with { Line = -1, Column = -1, Length = 0 };
    }

    /// <summary>The entry that gives the tempo or the meter of a place.</summary>
    /// <param name="project">The song, or null.</param>
    /// <param name="bars">The place, from 1; 2.5 is halfway bar 2.</param>
    /// <param name="meter">True for the meter, false for the tempo.</param>
    /// <returns>The entry, or null when the composition line gives it.</returns>
    public static TimelineEntry? InForce(ProjectInfo? project, double bars, bool meter)
    {
        if (project?.Timeline is not { } timeline) return null;
        double quarters = SongPlaces.QuartersAt(project, bars);
        return timeline.Entries.LastOrDefault(e => e.IsMeter == meter && SongPlaces.QuartersAt(project, e.Bar) + (e.Beat.Value - 1) <= quarters + 1e-6);
    }

    /// <summary>Checks entries against each other: one tempo and one meter at a place, none inside a tempo that is on its way.</summary>
    /// <param name="entries">The entries, in any order.</param>
    /// <param name="project">The composition line: the tempo and the meter at bar 1.</param>
    /// <param name="problems">Gets what is wrong; such an entry is left out.</param>
    /// <returns>The timeline, or null when nothing is left.</returns>
    public static SongTimeline? Check(IReadOnlyList<TimelineEntry> entries, ProjectInfo project, List<TimelineProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(problems);
        List<TimelineEntry> read = [.. entries];
        List<TimelineEntry> meters = Meters(read, project, problems);
        List<TimelineEntry> tempos = Tempos(read, meters, project, problems);
        return meters.Count + tempos.Count == 0 ? null : new SongTimeline([.. meters, .. tempos]);
    }

    /// <summary>The quarter notes from the start of the song to the start of a bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="project">The meter at bar 1.</param>
    /// <param name="meters">The later meters, in the order of the song.</param>
    /// <returns>The quarter notes; a double holds every sum of eighths, sixteenths and quarters exactly.</returns>
    internal static double Quarters(int bar, ProjectInfo project, IReadOnlyList<TimelineEntry> meters)
    {
        double sum = 0, beats = project.BeatsPerBar;
        int from = 1;
        foreach (TimelineEntry m in meters)
        {
            if (m.Bar >= bar) break;
            sum += (m.Bar - from) * beats;
            (from, beats) = (m.Bar, 4.0 * m.Numerator / m.Denominator);
        }

        return sum + ((bar - from) * beats);
    }

    private static double BeatsIn(int bar, ProjectInfo project, IReadOnlyList<TimelineEntry> meters)
    {
        TimelineEntry? last = meters.LastOrDefault(m => m.Bar <= bar);
        return last is null ? project.BeatsPerBar : 4.0 * last.Numerator / last.Denominator;
    }

    // one entry on its own: its shape, its place and its value
    private static TimelineEntry? One(int line, CompositionLine.TimelineText t, double minTempo, double maxTempo, List<TimelineProblem> problems)
    {
        bool meter = t.Key == "meter";
        const string how = "Write for example tempo 140 at 17, tempo 90 at 33 over 4, tempo 100 at 5:3 or meter 7/8 at 9.";
        TimelineEntry? Wrong(string code, string message, string hint)
        {
            problems.Add(new TimelineProblem(code, message, hint, line, t.Index, t.Value.Length));
            return null;
        }

        Match m = Shape().Match(t.Value.Trim());
        if (!m.Success) return Wrong("AMP7130", $"\"{t}\" has no place that can be read.", how);
        if (!int.TryParse(m.Groups["bar"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int bar) || bar < 1 || bar > LastBar)
        {
            return Wrong("AMP7130", $"\"{t}\" begins at a bar that does not exist: bars go from 1 to {LastBar.ToString(CultureInfo.InvariantCulture)}.", how);
        }

        Rational beat = Rational.One;
        if (m.Groups["beat"].Success)
        {
            if (meter) return Wrong("AMP7130", $"\"{t}\" begins inside a bar: a meter begins at the start of a bar.", "Write for example meter 7/8 at 9.");
            if (BeatOf(m.Groups["beat"].Value) is not { } b) return Wrong("AMP7130", $"\"{t}\" has a beat that does not exist: beats count from 1.", how);
            beat = b;
        }

        int over = 0;
        if (m.Groups["over"].Success)
        {
            if (meter) return Wrong("AMP7130", $"\"{t}\": a meter changes at once, over is for a tempo.", "Write for example meter 7/8 at 9.");
            if (!int.TryParse(m.Groups["over"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out over) || over < 1 || over > LastBar)
            {
                return Wrong("AMP7130", $"\"{t}\" takes a number of bars that does not exist: over goes from 1.", how);
            }
        }

        string value = m.Groups["value"].Value;
        if (meter)
        {
            string[] parts = value.Split('/');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int top) || top is < 1 or > 16
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int bottom) || bottom is not (2 or 4 or 8 or 16))
            {
                return Wrong("AMP1120", $"The meter {value} is not allowed: the top number is 1 to 16 and the bottom number is 2, 4, 8 or 16.", "Write for example meter 7/8 at 9.");
            }

            return new TimelineEntry(true, bar, beat, 0, 0, top, bottom, line, t.Index, t.Value.Length);
        }

        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal tempo) || (double)tempo < minTempo || (double)tempo > maxTempo)
        {
            string range = string.Create(CultureInfo.InvariantCulture, $"Tempo must be between {minTempo:0.##} and {maxTempo:0.##} (found {value}).");
            return Wrong("AMP1002", range, "Typical songs sit between 60 and 180.");
        }

        return new TimelineEntry(false, bar, beat, (int)Math.Floor((tempo * 10000) + 0.5m), over, 0, 0, line, t.Index, t.Value.Length);
    }

    // a beat as written: 3, 3.25 or 13/6, from 1; null when it is none
    private static Rational? BeatOf(string text)
    {
        string[] parts = text.Split('/');
        if (parts.Length == 2)
        {
            return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int top)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int bottom) && bottom > 0 && top >= bottom && bottom <= 1_000_000
                ? new Rational(top, bottom)
                : null;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal beat) || beat < 1 || beat > 1000) return null;
        return new Rational((long)Math.Floor((beat * 1_000_000) + 0.5m), 1_000_000);
    }

    private static List<TimelineEntry> Meters(List<TimelineEntry> read, ProjectInfo project, List<TimelineProblem> problems)
    {
        List<TimelineEntry> kept = [];
        foreach (TimelineEntry e in read.Where(e => e.IsMeter).OrderBy(e => e.Bar))
        {
            if (e.Bar == 1 && e.Numerator == project.MeterNumerator && e.Denominator == project.MeterDenominator) continue;   // the composition line says it already
            string? taken = e.Bar == 1
                ? string.Create(CultureInfo.InvariantCulture, $"meter {project.MeterNumerator}/{project.MeterDenominator}")
                : kept.FirstOrDefault(k => k.Bar == e.Bar)?.ToString();
            if (taken is null) kept.Add(e);
            else problems.Add(Twice(e, taken));
        }

        return kept;
    }

    private static List<TimelineEntry> Tempos(List<TimelineEntry> read, List<TimelineEntry> meters, ProjectInfo project, List<TimelineProblem> problems)
    {
        List<TimelineEntry> kept = [];
        int first = (int)Math.Floor((project.Tempo * 10000) + 0.5);
        double until = 0;       // where the ramp before ends, in quarter notes
        double last = -1;       // where the entry before begins
        TimelineEntry? before = null;
        foreach (TimelineEntry e in read.Where(e => !e.IsMeter).OrderBy(e => Quarters(e.Bar, project, meters) + e.Beat.Value))
        {
            double at = Quarters(e.Bar, project, meters) + e.Beat.Value - 1;
            if (e.Beat.Value - 1 >= BeatsIn(e.Bar, project, meters))
            {
                string beats = BeatsIn(e.Bar, project, meters).ToString("0.###", CultureInfo.InvariantCulture);
                problems.Add(Problem(e, $"\"{e}\": bar {e.Bar} has {beats} quarter notes.", "Beats count from 1 and a beat is a quarter note."));
                continue;
            }

            if (at == 0 && e.OverBars == 0)
            {
                // a value at bar 1 stands on the composition line; the same value once more says nothing new
                if (e.TempoTenThousandths != first) problems.Add(Twice(e, "tempo " + (first / 10000m).ToString("0.####", CultureInfo.InvariantCulture)));
                continue;
            }

            if (before is not null && at == last)
            {
                problems.Add(Twice(e, before.ToString()));
                continue;
            }

            if (at < until - 1e-9)
            {
                problems.Add(Problem(e, $"\"{e}\" begins while \"{before}\" is still on its way.", "Let it begin at the bar where the change before it ends, or make that one shorter."));
                continue;
            }

            kept.Add(e);
            (before, last) = (e, at);
            until = e.OverBars == 0 ? at : Quarters(e.Bar + e.OverBars, project, meters) + e.Beat.Value - 1;
        }

        return kept;
    }

    private static TimelineProblem Twice(TimelineEntry e, string taken) =>
        Problem(e, $"\"{e}\" begins where \"{taken}\" begins already: one {(e.IsMeter ? "meter" : "tempo")} at one place.", "Take one of the two away or give it another bar.");

    private static TimelineProblem Problem(TimelineEntry e, string message, string hint) => new("AMP7130", message, hint, e.Line, e.Column, e.Length);
}
