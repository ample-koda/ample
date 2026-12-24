using System.Globalization;
using Ample.Audio.Midi;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Midi;

/// <summary>The tempos and the meters of a MIDI file as those of a song: the first ones, and an entry for every later change at its own bar and beat.</summary>
/// <param name="Tempo">The tempo at bar 1.</param>
/// <param name="Meter">The meter at bar 1.</param>
/// <param name="Entries">The later tempos and meters.</param>
/// <param name="Lost">What a song cannot say, a sentence each.</param>
public sealed record MidiSongTimeline(double Tempo, (int Top, int Bottom) Meter, IReadOnlyList<TimelineEntry> Entries, IReadOnlyList<string> Lost)
{
    /// <summary>The most entries a file gives a song.</summary>
    public const int MostEntries = 512;

    // the stretches of bars with one meter: the tick and the bar where each begins
    private readonly record struct Stretch(long Tick, int Bar, int Top, int Bottom);

    private List<Stretch> Stretches { get; init; } = [];

    private int TicksPerQuarter { get; init; } = 480;

    /// <summary>Reads the changes of a file.</summary>
    /// <param name="file">The file.</param>
    /// <param name="minTempo">The slowest tempo of a song.</param>
    /// <param name="maxTempo">The fastest one.</param>
    /// <returns>The timeline.</returns>
    public static MidiSongTimeline Of(SmfFile file, double minTempo, double maxTempo)
    {
        ArgumentNullException.ThrowIfNull(file);
        List<string> lost = [];
        int quarter = Math.Max(1, file.TicksPerQuarter);
        List<Stretch> stretches = StretchesOf(file, quarter, lost);
        MidiSongTimeline made = new(120, (stretches[0].Top, stretches[0].Bottom), [], []) { Stretches = stretches, TicksPerQuarter = quarter };
        List<TimelineEntry> meters = [.. stretches.Skip(1).Where((s, i) => (s.Top, s.Bottom) != (stretches[i].Top, stretches[i].Bottom))
            .Select(s => TimelineEntry.OfMeter(s.Bar, s.Top, s.Bottom))];
        // the last tempo of a tick counts
        List<SmfTempo> tempos = [.. file.TempoMap.GroupBy(t => t.Tick).Select(g => g.Last()).OrderBy(t => t.Tick)];
        double first = 0;
        List<TimelineEntry> entries = [];
        // the microseconds from the start to each of them
        double[] times = new double[tempos.Count];
        for (int i = 1; i < times.Length; i++) times[i] = times[i - 1] + ((tempos[i].Tick - tempos[i - 1].Tick) / (double)quarter * tempos[i - 1].MicrosecondsPerQuarter);
        foreach (SmfTempo tempo in tempos) Add(tempo.Tick, Plain(tempo.MicrosecondsPerQuarter));
        if (entries.Count + meters.Count > MostEntries)
        {
            lost.Add($"The file changes its tempo {entries.Count} times. The song gets the mean tempo of its bars instead, so it stays in time at bar lines.");
            int bars = made.Place(tempos[^1].Tick).Bar;
            for (int every = 1; entries.Count + meters.Count > MostEntries && every <= bars; every *= 2)
            {
                entries.Clear();
                first = 0;
                for (int bar = 1; bar <= bars; bar += every)
                {
                    long from = made.TickOf(bar), to = made.TickOf(bar + every);
                    Add(from, (to - from) / (double)quarter * 60_000_000 / (Time(to) - Time(from)));
                }

                Add(made.TickOf(((((bars - 1) / every) + 1) * every) + 1), Plain(tempos[^1].MicrosecondsPerQuarter));
            }
        }

        return made with { Tempo = first, Entries = [.. meters, .. entries], Lost = lost };

        void Add(long tick, double exact)
        {
            double tempo = Math.Clamp(Math.Round(exact, 4), minTempo, maxTempo);
            if (exact < minTempo - 0.001 || exact > maxTempo + 0.001) Say($"A tempo of {Show(exact)} became {Show(tempo)}, as far as a song goes.");
            if (first == 0)
            {
                first = tempo;
                return;
            }

            TimelineEntry entry = made.At(tick, tempo);
            TimelineEntry before = entries.Count > 0 ? entries[^1] : TimelineEntry.OfTempo(1, Rational.One, first);
            if (entry.Bar <= SongTimeline.LastBar && entry.TempoTenThousandths != before.TempoTenThousandths) entries.Add(entry);
        }

        void Say(string sentence)
        {
            if (!lost.Contains(sentence)) lost.Add(sentence);
        }

        // microseconds from the start
        double Time(long tick)
        {
            int at = LastAt(tempos.Count, i => tempos[i].Tick <= tick);
            return times[at] + ((tick - tempos[at].Tick) / (double)quarter * tempos[at].MicrosecondsPerQuarter);
        }
    }

    /// <summary>The song with these tempos and meters.</summary>
    /// <param name="song">The song.</param>
    /// <param name="keep">Whether the later changes come along; else only the first tempo and meter, and the song has no later ones.</param>
    /// <param name="parse">Parses a song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="lost">Gets what the song cannot say.</param>
    /// <returns>The song, or null and why it could not be changed.</returns>
    public (string? Song, string? Problem) Write(string song, bool keep, Func<string, AmpleDocument> parse, SpecData spec, List<string> lost)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(lost);
        AmpleDocument doc = parse(song);
        IReadOnlyList<TimelineEntry> later = keep ? Entries : [];
        if (keep) lost.AddRange(Lost);
        if (later.Count > 0 && AmpleVersions.Of(doc.Project) < AmpleVersions.TimelineFrom)
        {
            lost.Add($"The file changes its tempo or its meter {later.Count} times. A song takes that over from ample {AmpleVersions.TimelineFrom} on; this one keeps the first.");
            later = [];
        }

        EditResult made = TimelineEdits.All(doc, spec, later, Tempo, Meter);
        return made.Ok ? (Edits.Apply(song, made.Edits), null) : (null, made.Error);
    }

    /// <summary>The bars that a number of ticks from the start needs, by the meters of the file.</summary>
    /// <param name="ticks">The ticks.</param>
    /// <returns>At least 1.</returns>
    public int Bars(long ticks) => ticks <= 0 ? 1 : Place(ticks - 1).Bar;

    /// <summary>The tempos and the meters of a song as events of a MIDI file, to start its first track with.</summary>
    /// <param name="song">The composition line of the song, or null.</param>
    /// <param name="ticksPerQuarter">The ticks of a quarter note.</param>
    /// <returns>The events, first the ones that come first. A tempo that glides is written as a step at every beat.</returns>
    public static IReadOnlyList<SmfEvent> Events(ProjectInfo? song, int ticksPerQuarter)
    {
        SongClock clock = SongClock.Of(song, 44_100);
        List<SmfEvent> events = [TempoEvent(0, clock.TempoAt(0)), MeterEvent(0, clock.MeterAt(1).Numerator, clock.MeterAt(1).Denominator)];
        foreach (TimelineEntry entry in song?.Timeline?.Entries ?? [])
        {
            long tick = Ticks(entry.Bar) + (long)Math.Round((entry.Beat.Value - 1) * ticksPerQuarter);
            if (entry.IsMeter)
            {
                events.Add(MeterEvent(tick, entry.Numerator, entry.Denominator));
                continue;
            }

            long end = entry.OverBars == 0 ? tick : Ticks(entry.Bar + entry.OverBars) + (long)Math.Round((entry.Beat.Value - 1) * ticksPerQuarter);
            for (long at = tick; at < end; at += ticksPerQuarter)
            {
                // the mean of the beat keeps the length of the glide
                long next = Math.Min(end, at + ticksPerQuarter), from = FrameOf(at), to = FrameOf(next);
                events.Add(TempoEvent(at, (next - at) / (double)ticksPerQuarter * 60 * clock.Rate / Math.Max(1, to - from)));
            }

            events.Add(TempoEvent(end, entry.Tempo));
        }

        return [.. events.OrderBy(e => e.Tick)];

        long Ticks(int bar)
        {
            // the bars of one meter after another
            double quarters = 0;
            int from = 1;
            double length = 4.0 * clock.MeterAt(1).Numerator / clock.MeterAt(1).Denominator;
            foreach (TimelineEntry meter in (song?.Timeline?.Entries ?? []).Where(e => e.IsMeter && e.Bar <= bar))
            {
                quarters += (meter.Bar - from) * length;
                (from, length) = (meter.Bar, 4.0 * meter.Numerator / meter.Denominator);
            }

            return (long)Math.Round((quarters + ((bar - from) * length)) * ticksPerQuarter);
        }

        long FrameOf(long tick)
        {
            int low = 1, high = 2;
            while (Ticks(high) <= tick) (low, high) = (high, high * 2);
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                if (Ticks(middle) <= tick) low = middle;
                else high = middle;
            }

            return clock.FrameOf(low, (long)Math.Round((tick - Ticks(low)) * 1_000_000.0 / ticksPerQuarter));
        }
    }

    /// <summary>A tempo as an event.</summary>
    /// <param name="tick">Where.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <returns>The event.</returns>
    internal static SmfEvent TempoEvent(long tick, double tempo)
    {
        int micros = (int)Math.Clamp(Math.Round(60_000_000 / tempo), 1, 0xFF_FFFF);
        return new SmfEvent(tick, SmfEventKind.Meta, 0, 0, 0, 0x51, [(byte)(micros >> 16), (byte)(micros >> 8), (byte)micros]);
    }

    /// <summary>A meter as an event.</summary>
    /// <param name="tick">Where.</param>
    /// <param name="top">The top number.</param>
    /// <param name="bottom">The bottom number: 2, 4, 8 or 16.</param>
    /// <returns>The event.</returns>
    internal static SmfEvent MeterEvent(long tick, int top, int bottom) =>
        new(tick, SmfEventKind.Meta, 0, 0, 0, 0x58, [(byte)top, (byte)System.Numerics.BitOperations.Log2((uint)bottom), 24, 8]);

    // the bars of the file, a stretch for every meter; what a song cannot write stays as it was
    private static List<Stretch> StretchesOf(SmfFile file, int quarter, List<string> lost)
    {
        List<Stretch> all = [new(0, 1, 4, 4)];
        foreach (SmfTimeSignature sign in file.TimeSignatures)
        {
            int top = sign.Numerator, bottom = sign.DenominatorPower <= 4 ? 1 << sign.DenominatorPower : 0;
            // 2/1 is 4/2
            if (bottom == 1) (top, bottom) = (top * 2, 2);
            if (top is < 1 or > 16 || bottom is < 2 or > 16 || (long)top * 4 * quarter % bottom != 0)
            {
                lost.Add($"The meter {sign.Numerator}/{1L << Math.Min(30, sign.DenominatorPower)} is not one a song can have; the bars before it go on.");
                continue;
            }

            Stretch now = all[^1];
            long bar = Ticks(now, quarter), whole = Math.DivRem(sign.Tick - now.Tick, bar, out long rest);
            if (sign.Tick <= now.Tick)
            {
                // the last meter of a place counts
                all[^1] = now with { Top = top, Bottom = bottom };
                continue;
            }

            if (now.Bar + whole >= SongTimeline.LastBar)
            {
                lost.Add($"The file goes on after bar {SongTimeline.LastBar}, where a song has no more changes.");
                break;
            }

            if (rest == 0 && (now.Top, now.Bottom) == (top, bottom)) continue;

            if (rest > 0)
            {
                // a meter in the middle of a bar: that bar ends there
                if (ShortBar(rest, quarter) is { } cut)
                {
                    long at = now.Tick + (whole * bar);
                    if (whole == 0) all[^1] = now with { Top = cut.Top, Bottom = cut.Bottom };
                    else all.Add(new Stretch(at, now.Bar + (int)whole, cut.Top, cut.Bottom));
                    all.Add(new Stretch(sign.Tick, now.Bar + (int)whole + 1, top, bottom));
                }
                else
                {
                    lost.Add($"The meter {top}/{bottom} begins in the middle of a bar; the song has it from the next bar line on.");
                    all.Add(new Stretch(now.Tick + ((whole + 1) * bar), now.Bar + (int)whole + 1, top, bottom));
                }

                continue;
            }

            all.Add(new Stretch(sign.Tick, now.Bar + (int)whole, top, bottom));
        }

        return all;
    }

    private static (int Top, int Bottom)? ShortBar(long ticks, int quarter)
    {
        foreach (int bottom in (int[])[4, 8, 16])
        {
            if (ticks * bottom % (4L * quarter) == 0 && ticks * bottom / (4L * quarter) is >= 1 and <= 16) return ((int)(ticks * bottom / (4L * quarter)), bottom);
        }

        return null;
    }

    private static long Ticks(Stretch stretch, int quarter) => 4L * quarter * stretch.Top / stretch.Bottom;

    private Stretch Of(Func<Stretch, bool> before)
    {
        return Stretches[LastAt(Stretches.Count, i => before(Stretches[i]))];
    }

    // the last of a list for which something holds that holds for the first ones only; the first when it holds for none
    private static int LastAt(int count, Func<int, bool> holds)
    {
        int low = 0, high = count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (holds(middle)) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    // a file has whole microseconds: 90 bpm is 666,666 or 666,667 there, so the shortest number that gives them is meant
    private static double Plain(int micros)
    {
        double exact = 60_000_000.0 / Math.Max(1, micros);
        for (int digits = 0; digits < 4; digits++)
        {
            double plain = Math.Round(exact, digits);
            if (plain > 0 && Math.Abs((60_000_000 / plain) - micros) < 1) return plain;
        }

        return Math.Round(exact, 4);
    }

    private static string Show(double tempo) => tempo.ToString("0.##", CultureInfo.InvariantCulture);

    private long TickOf(int bar)
    {
        Stretch stretch = Of(s => s.Bar <= bar);
        return stretch.Tick + ((bar - stretch.Bar) * Ticks(stretch, TicksPerQuarter));
    }

    private (int Bar, long In) Place(long tick)
    {
        Stretch stretch = Of(s => s.Tick <= tick);
        long bar = Ticks(stretch, TicksPerQuarter);
        return (stretch.Bar + (int)Math.Min(SongTimeline.LastBar, (tick - stretch.Tick) / bar), (tick - stretch.Tick) % bar);
    }

    private TimelineEntry At(long tick, double tempo)
    {
        (int bar, long into) = Place(tick);
        return TimelineEntry.OfTempo(bar, new Rational(TicksPerQuarter + into, TicksPerQuarter), tempo);
    }
}
