using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>
/// The tempo and the meter of a module as those of a song: the first ones, and an entry for every later change. Every pattern begins on a bar line, so a block at bar 1
/// that plays the module has its rows on the beats of the song.
/// </summary>
/// <param name="Tempo">The tempo at bar 1.</param>
/// <param name="Meter">The meter at bar 1.</param>
/// <param name="Entries">The later tempos and meters.</param>
/// <param name="Bars">How many bars the module has.</param>
/// <param name="WorstMilliseconds">How far the furthest pattern or change of tempo lies from its place in the song.</param>
/// <param name="Thinned">Whether tempo changes were left out because there were more than <see cref="MostEntries"/>.</param>
/// <param name="Clamped">Whether the module goes slower or faster than a song can.</param>
public sealed record TrackerSongTimeline(
    double Tempo, (int Top, int Bottom) Meter, IReadOnlyList<TimelineEntry> Entries, int Bars, double WorstMilliseconds, bool Thinned, bool Clamped)
{
    /// <summary>The most entries a module gives a song.</summary>
    public const int MostEntries = 512;

    /// <summary>Gets the frames of the module where a meter begins, the first one too.</summary>
    public IReadOnlyList<(long Frame, int Top, int Bottom)> Meters { get; private init; } = [];

    // the most beats of a bar
    private const int LongestTop = 16;

    // the start of a pattern then lies on the frame of its bar, or on the one next to it
    private const double Tolerance = 0.99;

    /// <summary>The song of an order list.</summary>
    /// <param name="module">The module.</param>
    /// <param name="subsong">The order list, from 1.</param>
    /// <param name="minTempo">The slowest tempo of a song.</param>
    /// <param name="maxTempo">The fastest one.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The timeline, or null for an order list without rows.</returns>
    public static TrackerSongTimeline? Of(TrackerModule module, int subsong, double minTempo, double maxTempo, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(module);
        return Of(TrackerPlayer.Prepare(module, new TrackerPlayOptions { Sequence = subsong - 1 }, TrackerLimits.Default, token), minTempo, maxTempo, token);
    }

    /// <summary>The song of a module as it is played.</summary>
    /// <param name="plan">How it plays.</param>
    /// <param name="minTempo">The slowest tempo of a song.</param>
    /// <param name="maxTempo">The fastest one.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The timeline, or null when there are no rows.</returns>
    public static TrackerSongTimeline? Of(TrackerPlan plan, double minTempo, double maxTempo, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        TrackerModule module = plan.Module;
        IReadOnlyList<TrackerRowTime> rows = TrackerTimeline.Rows(plan, token);
        if (rows.Count == 0) return null;
        List<Bar> bars = BarsOf(module, rows);
        IReadOnlyList<(long Frame, int TempoTenThousandths, int RowsPerBeat)> said = TrackerNotes.Project(plan, new TrackerNoteOptions(), token).Tempo;
        long end = Math.Max(rows[^1].Frame + 1, plan.SongFrames > rows[^1].Frame ? plan.SongFrames : plan.LengthFrames);
        List<Anchor> anchors = Anchors(rows, bars, [.. said.Select(t => t.Frame)], end);
        (int Least, int Most) range = ((int)Math.Ceiling(minTempo * 10000), (int)Math.Floor(maxTempo * 10000));
        int rate = plan.Options.SampleRate;
        List<TimelineEntry> meters = MetersOf(bars);
        Walked walked = Walk(anchors, said, rate, range, token);
        bool thinned = false;
        for (int every = 1; walked.Entries.Count + meters.Count > MostEntries && every < bars.Count; every *= 2)
        {
            int step = every;
            thinned = true;
            walked = Walk([.. anchors.Where((a, i) => i == anchors.Count - 1 || (a.Beat == Rational.One && (a.Bar - 1) % step == 0))], said, rate, range, token);
        }

        TrackerSongTimeline made = new(walked.First / 10000.0, (bars[0].Top, bars[0].Bottom), [.. meters, .. walked.Entries], bars.Count, 0, thinned, walked.Clamped);
        // how far off a place is, is asked of the clock that the song will have
        SongClock clock = SongClock.Of(made.Line(null), rate);
        long worst = anchors.Max(a => Math.Abs(clock.FrameOf(a.Bar, (long)Math.Round((a.Beat.Value - 1) * 1_000_000)) - a.Frame));
        return made with
        {
            WorstMilliseconds = worst * 1000.0 / rate,
            Meters = [.. bars.Where((b, i) => i == 0 || (b.Top, b.Bottom) != (bars[i - 1].Top, bars[i - 1].Bottom)).Select(b => (rows[b.First].Frame, b.Top, b.Bottom))],
        };
    }

    /// <summary>The line of a song that has this timeline: for a module that plays by itself.</summary>
    /// <param name="line">The line it had, or null.</param>
    /// <returns>The line.</returns>
    public ProjectInfo Line(ProjectInfo? line) => (line ?? new ProjectInfo(string.Empty, Tempo, 0, -1)) with
    {
        Tempo = Tempo,
        MeterNumerator = Meter.Top,
        MeterDenominator = Meter.Bottom,
        Timeline = Entries.Count == 0 ? null : new SongTimeline(Entries),
    };

    // a bar: its first row in the list of rows, its rows, the rows its meter has room for (more only in a last bar that is cut off) and its meter
    private readonly record struct Bar(int First, int Rows, int Full, int Top, int Bottom)
    {
        /// <summary>The quarter notes of the bar.</summary>
        public double Quarters => 4.0 * Top / Bottom;
    }

    // a place where the tempo of the song may change: the start of a bar or a row where the module changes
    private readonly record struct Anchor(int Bar, Rational Beat, double Quarter, long Frame);

    private sealed record Walked(int First, List<TimelineEntry> Entries, bool Clamped);

    // the rows in bars: every pattern begins one; patterns that make a whole bar together share it
    private static List<Bar> BarsOf(TrackerModule module, IReadOnlyList<TrackerRowTime> rows)
    {
        List<(int First, int Rows, int Beat, int Measure)> visits = [];
        for (int at = 0; at < rows.Count;)
        {
            int next = at + 1;
            while (next < rows.Count && rows[next].Order == rows[at].Order && rows[next].Pattern == rows[at].Pattern && rows[next].Row > rows[next - 1].Row) next++;
            TrackerPattern? pattern = rows[at].Pattern < module.Patterns.Length ? module.Patterns[rows[at].Pattern] : null;
            int beat = Math.Max(1, pattern is { RowsPerBeat: > 0 } ? pattern.RowsPerBeat : module.Profile.RowsPerBeat);
            int measure = pattern is { RowsPerMeasure: > 0 } ? pattern.RowsPerMeasure : module.Profile.RowsPerMeasure;
            if (measure <= 0 || MeterOf(measure, beat) is null) measure = 4 * beat;
            visits.Add((at, next - at, beat, measure));
            at = next;
        }

        List<Bar> bars = [];
        for (int v = 0; v < visits.Count; v++)
        {
            (int first, int count, int beat, int measure) = visits[v];
            if (count < measure)
            {
                int together = count, last = v;
                while (together < measure && last + 1 < visits.Count && visits[last + 1].Beat == beat && visits[last + 1].Measure == measure) together += visits[++last].Rows;
                if (together == measure)
                {
                    bars.Add(Whole(first, measure, beat));
                    v = last;
                    continue;
                }
            }

            int row = 0;
            for (; row + measure <= count; row += measure) bars.Add(Whole(first + row, measure, beat));
            if (row == count) continue;
            // what is left is a shorter bar; the last bar of a module has nothing after it, so its rows are the first beats of a whole one
            bars.Add(Whole(first + row, v == visits.Count - 1 ? measure : count - row, beat) with { Rows = count - row });
        }

        return bars;
    }

    private static Bar Whole(int first, int rows, int beat)
    {
        // rows that no meter can write (a third of a beat, a very long bar): whole quarter notes, and the tempo makes them last as long
        (int top, int bottom) = MeterOf(rows, beat) ?? (Math.Clamp((int)Math.Round(rows / (double)beat), 1, LongestTop), 4);
        return new Bar(first, rows, rows, top, bottom);
    }

    // rows / beat quarter notes as a meter
    private static (int Top, int Bottom)? MeterOf(int rows, int beat)
    {
        foreach (int bottom in (int[])[4, 8, 16])
        {
            if ((long)rows * bottom % (4L * beat) != 0) continue;
            long top = (long)rows * bottom / (4L * beat);
            if (top is >= 1 and <= LongestTop) return ((int)top, bottom);
        }

        return null;
    }

    // the beat, from 1 in quarter notes, that a row of a bar begins at
    private static Rational BeatOf(Bar bar, int row) => new((4L * bar.Top * row) + ((long)bar.Bottom * bar.Full), (long)bar.Bottom * bar.Full);

    private static List<Anchor> Anchors(IReadOnlyList<TrackerRowTime> rows, List<Bar> bars, HashSet<long> changes, long length)
    {
        List<Anchor> all = [];
        double quarters = 0;
        for (int b = 0; b < bars.Count; b++)
        {
            Bar bar = bars[b];
            for (int row = 0; row < bar.Rows; row++)
            {
                long frame = rows[bar.First + row].Frame;
                if (row > 0 && !changes.Contains(frame)) continue;
                all.Add(new Anchor(b + 1, BeatOf(bar, row), quarters + (bar.Quarters * row / bar.Full), frame));
            }

            if (b == bars.Count - 1)
            {
                bool whole = bar.Rows == bar.Full;
                all.Add(new Anchor(whole ? b + 2 : b + 1, whole ? Rational.One : BeatOf(bar, bar.Rows), quarters + (bar.Quarters * bar.Rows / bar.Full), length));
            }

            quarters += bar.Quarters;
        }

        return all;
    }

    private static List<TimelineEntry> MetersOf(List<Bar> bars)
    {
        List<TimelineEntry> meters = [];
        for (int b = 1; b < bars.Count; b++)
        {
            if (bars[b].Top * bars[b - 1].Bottom != bars[b - 1].Top * bars[b].Bottom) meters.Add(TimelineEntry.OfMeter(b + 1, bars[b].Top, bars[b].Bottom));
        }

        return meters;
    }

    // From place to place with as few tempos as can be. A tempo holds as long as it meets the places in time; the next one is that of the module, that of the whole stretch
    // until the module changes, or the one that meets the next place: whichever holds longest.
    private static Walked Walk(
        List<Anchor> anchors, IReadOnlyList<(long Frame, int TempoTenThousandths, int RowsPerBeat)> said, int rate, (int Least, int Most) range, CancellationToken token)
    {
        List<TimelineEntry> entries = [];
        double at = anchors[0].Frame;
        int tempo = 0, first = 0, s = 0, last = anchors.Count - 1;
        bool clamped = false;
        for (int i = 0; i < last;)
        {
            token.ThrowIfCancellationRequested();
            while (s + 1 < said.Count && said[s + 1].Frame <= anchors[i].Frame) s++;
            int change = i + 1;
            while (change < last && (s + 1 >= said.Count || anchors[change].Frame < said[s + 1].Frame)) change++;
            int best = 0, reach = i;
            foreach (int one in (int[])[tempo, said.Count == 0 ? 0 : said[s].TempoTenThousandths, Exact(i, change), Exact(i, i + 1)])
            {
                int value = Math.Clamp(one, range.Least, range.Most), met = one <= 0 ? i : Reach(i, value);
                if (met > reach) (best, reach) = (value, met);
            }

            if (reach == i)
            {
                // too slow or too fast for a song: as near as it can go, and later places catch up
                int wanted = Exact(i, i + 1);
                (best, reach) = (Math.Clamp(wanted, range.Least, range.Most), i + 1);
                clamped |= wanted < range.Least || wanted > range.Most;
            }

            if (tempo == 0) first = best;
            else if (best != tempo) entries.Add(new TimelineEntry(false, anchors[i].Bar, anchors[i].Beat, best, 0, 0, 0));
            tempo = best;
            at += (anchors[reach].Quarter - anchors[i].Quarter) * PerQuarter(tempo);
            i = reach;
        }

        return new Walked(first, entries, clamped);

        double PerQuarter(int value) => 600_000.0 * rate / value;

        // the tempo that goes from one place to another in the time there is
        int Exact(int from, int to)
        {
            double frames = anchors[to].Frame - at;
            return frames <= 0 ? int.MaxValue : (int)Math.Clamp(Math.Round((anchors[to].Quarter - anchors[from].Quarter) * 600_000.0 * rate / frames), 1, int.MaxValue);
        }

        // the last place that is met with this tempo
        int Reach(int from, int value)
        {
            int to = from;
            while (to < last && Math.Abs(at + ((anchors[to + 1].Quarter - anchors[from].Quarter) * PerQuarter(value)) - anchors[to + 1].Frame) < Tolerance) to++;
            return to;
        }
    }
}
