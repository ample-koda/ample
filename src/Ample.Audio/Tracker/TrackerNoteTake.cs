using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// Notes between a tracker and the rest of a song: the notes outputs of the block (the data of a midi-clip take, exact to the frame) and the notes input as notes of the core.
/// The browser twin is <c>web/lib/tracker-host/note-take.mjs</c>; both are tested with <c>spec-tests/tracker-block/note-take.json</c>.
/// </summary>
public static class TrackerNoteTake
{
    /// <summary>The most ticks in a quarter note that every reader of notes takes.</summary>
    public const long MostPpq = 1_000_000;

    /// <summary>The ticks in a quarter note where an exact count would be over <see cref="MostPpq"/>.</summary>
    public const long RoundPpq = 960_000;

    /// <summary>The channels of the core for notes from outside.</summary>
    public const int Channels = 64;

    private const int MostNotes = 200_000;
    private const int MostBends = 400_000;
    private const int BendStep = 512;
    private const long Micro = 1_000_000;

    /// <summary>The grid of a bar: the ticks of a quarter note, and how a frame becomes a tick.</summary>
    /// <param name="Ppq">Ticks in a quarter note.</param>
    /// <param name="Quarters">The quarters of a bar times <paramref name="Over"/>.</param>
    /// <param name="Over">What <paramref name="Quarters"/> is counted in.</param>
    /// <param name="SamplesPerBar">The frames of a bar.</param>
    public readonly record struct Grid(long Ppq, long Quarters, long Over, long SamplesPerBar)
    {
        /// <summary>The grid for a bar: every frame is a whole tick, unless that needs more ticks than the readers take.</summary>
        /// <param name="samplesPerBar">The frames of a bar.</param>
        /// <param name="beatsPerBar">The quarter notes in a bar.</param>
        /// <returns>The grid.</returns>
        public static Grid Of(int samplesPerBar, double beatsPerBar)
        {
            (long quarters, long over) = MidiMeter.Fraction(beatsPerBar);
            long exact = samplesPerBar * over;
            return new Grid(exact > MostPpq ? RoundPpq : exact, quarters, over, samplesPerBar);
        }

        /// <summary>The tick of a frame of a bar.</summary>
        /// <param name="frame">The frame, from the bar line.</param>
        /// <returns>The nearest tick.</returns>
        public long Tick(long frame)
        {
            long exact = SamplesPerBar * Over;
            return exact == Ppq ? frame * Quarters : ((frame * Quarters * Ppq) + (exact / 2)) / exact;
        }

        /// <summary>The frame of a tick of a bar, as the note readers work it out.</summary>
        /// <param name="tick">The tick, from the bar line.</param>
        /// <returns>The nearest frame.</returns>
        public long Frame(long tick)
        {
            long bar = Quarters * Ppq;
            return ((tick * Over * SamplesPerBar) + (bar / 2)) / bar;
        }
    }

    /// <summary>One note as it sounds: the pieces the core cut it into (a slide, a vibrato) are one note with a curve on its pitch.</summary>
    /// <param name="Frame">Where it starts, in the block's own time.</param>
    /// <param name="Frames">How long it is.</param>
    /// <param name="First">The first piece.</param>
    /// <param name="Pitches">The pitch at the start of every piece: frames from the start of the note, and cents away from the first pitch.</param>
    internal sealed record Note(long Frame, long Frames, TrackerNoteEvent First, IReadOnlyList<(long At, int Cents)> Pitches);

    /// <summary>The take of a notes output.</summary>
    /// <param name="notes">The notes, from <see cref="Of(TrackerPrepared, IReadOnlyList{TrackerNoteEvent}, CancellationToken)"/>.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <param name="midiChannel">The MIDI channel (1 to 16) of an instrument.</param>
    /// <returns>The bytes: JSON as a midi-clip writes it.</returns>
    internal static byte[] Encode(IEnumerable<Note> notes, BlockClock clock, Func<int, int> midiChannel)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(midiChannel);
        // in a song with later tempos or meters a tick is a millionth of a quarter note on its clock: every frame has its own
        SongClock? song = clock.Song;
        Grid grid = song is null ? Grid.Of(clock.SamplesPerBar, clock.BeatsPerBar) : new Grid(Micro, 1, 1, clock.SamplesPerBar);
        List<(long Bar, long Tick, long Ticks, bool Tie, Note Note)> pieces = [];
        foreach (Note note in notes)
        {
            long end = note.Frame + note.Frames;
            for (long from = note.Frame; from < end;)
            {
                // cut at the bar lines, as the midi block does; the later pieces are tied
                if (song is not null)
                {
                    (int inBar, long at) = song.PlaceOf(from);
                    long next = song.BarStart(inBar + 1), stop = Math.Min(end, next);
                    long after = stop == next ? (long)Math.Round(song.BeatsInBar(inBar) * Micro) : song.PlaceOf(stop).Microbeats;
                    pieces.Add((inBar, at, Math.Max(1, after - at), from != note.Frame, note));
                    from = stop;
                    continue;
                }

                long bar = from / grid.SamplesPerBar, line = (bar + 1) * grid.SamplesPerBar, to = Math.Min(end, line);
                long tick = grid.Tick(from - (bar * grid.SamplesPerBar)), last = grid.Tick(to - (bar * grid.SamplesPerBar));
                pieces.Add((bar + 1, tick, Math.Max(1, last - tick), from != note.Frame, note));
                from = to;
            }
        }

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("ppq", grid.Ppq);
            writer.WriteStartArray("notes");
            foreach ((long bar, long tick, long ticks, bool tie, Note note) in pieces.OrderBy(p => p.Bar).ThenBy(p => p.Tick).ThenBy(p => p.Note.First.Pitch).ThenBy(p => p.Note.First.Channel))
            {
                writer.WriteStartObject();
                writer.WriteNumber("bar", bar);
                writer.WriteNumber("pitch", note.First.Pitch);
                writer.WriteNumber("beat", Beats(tick, grid.Ppq));
                writer.WriteNumber("beats", Beats(ticks, grid.Ppq));
                writer.WriteNumber("velocity", note.First.Velocity);
                writer.WriteNumber("tick", tick);
                writer.WriteNumber("ticks", ticks);
                writer.WriteNumber("ppq", grid.Ppq);
                writer.WriteNumber("channel", midiChannel(note.First.Instrument) - 1);
                if (tie) writer.WriteBoolean("tie", true);
                if (note.First.Pan != 0) writer.WriteNumber("pan", note.First.Pan);
                if (note.First.Cents != 0) writer.WriteNumber("fine", note.First.Cents);
                if (!tie && note.Pitches.Count > 1 && Curve(note, grid, song) is { } curve)
                {
                    writer.WriteStartObject("curves");
                    writer.WriteString("pitch", curve);
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>The notes a block plays, in its own time: those of the core, placed as the block is, cut where a placement ends.</summary>
    /// <param name="events">The events of <see cref="TrackerNotes.Events"/>.</param>
    /// <param name="places">Where the block sounds.</param>
    /// <returns>The notes, by frame and channel.</returns>
    internal static IReadOnlyList<Note> Of(IReadOnlyList<TrackerNoteEvent> events, TrackerPlaces places) => Of(_ => events, places);

    /// <summary>The notes a block plays, in its own time, each placement with those of its own plan.</summary>
    /// <param name="prepared">The block.</param>
    /// <param name="first">The events of its first plan.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The notes, by frame and channel.</returns>
    internal static IReadOnlyList<Note> Of(TrackerPrepared prepared, IReadOnlyList<TrackerNoteEvent> first, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        Dictionary<TrackerPlan, IReadOnlyList<TrackerNoteEvent>> known = new(ReferenceEqualityComparer.Instance) { [prepared.Plan] = first };
        return Of(
            part => known.TryGetValue(prepared.PlanOf(part), out IReadOnlyList<TrackerNoteEvent>? had) ? had : known[prepared.PlanOf(part)] = TrackerNotes.Events(prepared.PlanOf(part), token),
            prepared.Places);
    }

    private static IReadOnlyList<Note> Of(Func<int, IReadOnlyList<TrackerNoteEvent>> eventsOf, TrackerPlaces places)
    {
        ArgumentNullException.ThrowIfNull(places);
        List<Note> placed = [];
        IReadOnlyList<TrackerNoteEvent>? events = null;
        List<Note> whole = [];
        for (int part = 0; part < places.Parts.Count; part++)
        {
            (long start, long end) = places.Parts[part];
            if (eventsOf(part) is { } own && !ReferenceEquals(own, events)) (events, whole) = (own, Joined(own));
            long origin = places.Restart ? start : 0;
            foreach (Note note in whole)
            {
                long from = note.Frame + origin, to = from + note.Frames;
                if (from < start || from >= end) continue;   // a note that began before the placement is not struck in its middle
                placed.Add(note with { Frame = from, Frames = Math.Min(to, end) - from });
            }
        }

        return [.. placed.OrderBy(n => n.Frame).ThenBy(n => n.First.Channel).ThenBy(n => n.First.Pitch)];
    }

    /// <summary>The notes input as notes of the core. A piece behind a bar line goes on with its note; a note takes the lowest channel that is free.</summary>
    /// <param name="take">The take of the input.</param>
    /// <param name="settings">The settings of the block.</param>
    /// <param name="places">Where the block sounds.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <param name="format">The format of the module: S3M counts a pan to 128, the others to 256.</param>
    /// <param name="warnings">Takes what could not be played.</param>
    /// <returns>The notes, by frame and channel; a pitch curve is an empty cell with a new bend for every step of it.</returns>
    internal static ImmutableArray<TrackerOutsideNote> Decode(
        byte[] take, TrackerSettingsResult settings, TrackerPlaces places, BlockClock clock, TrackerFormat format, ICollection<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(take);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(warnings);
        (List<Given> notes, int other) = Read(take, clock);
        List<TrackerOutsideNote> played = [];
        // a bend and the release of its note: one that is cut short bends no further
        List<(TrackerOutsideNote Bend, int Off)> bends = [];
        long[] busyUntil = new long[Channels + 1];
        long[] since = new long[Channels + 1];
        int[] last = new int[Channels + 1];
        int cut = 0, outside = 0, straight = 0;
        double perBeat = clock.SamplesPerBar / clock.BeatsPerBar;
        long reach = places.Restart ? TrackerTempoMap.Reach(clock.Song, places) : 0;
        foreach (Given given in notes)
        {
            (long start, long end, int pitch, int velocity, int channel) = (given.Start, given.End, given.Pitch, given.Velocity, given.Channel);
            // where the module begins again at every placement the notes of the first one are its notes: the player starts over with them
            bool sounds = places.Restart ? start < reach : places.Parts.Any(p => start >= p.Start && start < p.End);
            if (!sounds) continue;
            int note = pitch + 1;
            if (note is < TrackerNote.Min or > TrackerNote.Max)
            {
                outside++;
                continue;
            }

            int free = Enumerable.Range(1, Channels).FirstOrDefault(c => busyUntil[c] <= start);
            if (free == 0)
            {
                // all are taken: the note that sounds longest makes place
                free = Enumerable.Range(1, Channels).MinBy(c => since[c]);
                played[last[free]] = played[last[free]] with { Frame = start };
                cut++;
            }

            int instrument = channel > 0 ? settings.Routing.InstrumentOf(channel, settings.Instrument) : settings.Instrument;
            ushort volume = (ushort)(((velocity * 64 * 2) + 127) / 254);   // rounded: 127 is 64
            (TrackerEffect effect, ushort param) = given.Pan == 0 ? (TrackerEffect.None, (ushort)0) : (TrackerEffect.Panning8, PanOf(given.Pan, format));
            TrackerCell cell = new((byte)note, (byte)Math.Clamp(instrument, 1, 255), VolumeCommand.Volume, volume, effect, param);
            int bent = CentsAt(given.Curves[0], start, perBeat, given.Fine);
            played.Add(new TrackerOutsideNote(start, free, cell, Off: false, bent));
            last[free] = played.Count;
            played.Add(new TrackerOutsideNote(end, free, default, Off: true));
            if (bends.Count < MostBends) Bend(bends, given, new TrackerOutsideNote(start, free, default, Off: false, bent), last[free], perBeat);
            else if (given.Curves.Any(p => p.Points.Count > 1)) straight++;
            busyUntil[free] = end;
            since[free] = start;
        }

        played.AddRange(bends.Where(b => b.Bend.Frame < played[b.Off].Frame).Select(b => b.Bend).ToList());
        if (cut > 0) warnings.Add(string.Create(CultureInfo.InvariantCulture, $"More than {Channels} notes sound at once: {cut} were cut short by newer ones. (AMP7124)"));
        if (outside > 0) warnings.Add(string.Create(CultureInfo.InvariantCulture, $"{outside} notes are higher than a tracker can play (B-9) and are left out. (AMP7124)"));
        if (straight > 0) warnings.Add(string.Create(CultureInfo.InvariantCulture, $"There are too many pitch curves: {straight} notes keep the pitch they start with. (AMP7124)"));
        if (other > 0) warnings.Add(string.Create(CultureInfo.InvariantCulture, $"{other} notes have a curve that is not of the pitch; a tracker plays only that of the pitch. (AMP7124)"));
        // at one frame a release comes before a note, so a channel that is taken over ends its old note first
        return [.. played.OrderBy(n => n.Frame).ThenBy(n => n.Channel).ThenBy(n => n.Off ? 0 : 1)];
    }

    /// <summary>A note as the song gives it: its pieces joined, with the pitch curve of every piece that has one (the first is always there).</summary>
    private sealed record Given(long Start, long End, int Pitch, int Velocity, int Channel, int Fine, int Pan, IReadOnlyList<(long At, IReadOnlyList<(long Micro, int Value)> Points)> Curves);

    // -100 to 100 as the module's own effect counts it
    private static ushort PanOf(int pan, TrackerFormat format) =>
        (ushort)(format == TrackerFormat.S3m ? ((pan + 100) * 128 + 100) / 200 : Math.Min(255, ((pan + 100) * 256 + 100) / 200));

    private static int CentsAt((long At, IReadOnlyList<(long Micro, int Value)> Points) curve, long frame, double perBeat, int fine) =>
        fine + (int)Math.Floor(NoteCurves.At(curve.Points, (long)((frame - curve.At) * 1e6 / perBeat)) + 0.5);

    // the pitch curve in steps: the core takes a bend at its next tick, which is longer
    private static void Bend(List<(TrackerOutsideNote Bend, int Off)> bends, Given note, TrackerOutsideNote first, int off, double perBeat)
    {
        int now = first.Cents;
        for (int i = 0; i < note.Curves.Count; i++)
        {
            (long at, IReadOnlyList<(long Micro, int Value)> points) = note.Curves[i];
            if (points.Count == 0) continue;
            long to = Math.Min(note.End, i + 1 < note.Curves.Count ? note.Curves[i + 1].At : note.End), done = at + (long)(points[^1].Micro * perBeat / 1e6) + BendStep;
            for (long frame = i == 0 ? at + BendStep : at; frame < to; frame += BendStep)
            {
                int cents = CentsAt(note.Curves[i], frame, perBeat, note.Fine);
                if (cents != now) bends.Add((first with { Frame = frame, Cents = cents }, off));
                now = cents;
                if (frame >= done) break;
            }
        }
    }

    /// <summary>What the notes output cannot say, as sentences for the warnings.</summary>
    /// <param name="losses">The losses of the core.</param>
    /// <returns>The sentences.</returns>
    internal static IEnumerable<string> Said(IEnumerable<TrackerLoss> losses) =>
        losses.Select(l => string.Create(CultureInfo.InvariantCulture, $"The notes output leaves out {l.What}: {l.Count} times. (AMP7124)"));

    // the pieces of one note are tied to the one before them on their channel
    private static List<Note> Joined(IReadOnlyList<TrackerNoteEvent> events)
    {
        List<Note> notes = [];
        Dictionary<int, (int At, List<(long At, int Cents)> Pitches)> open = [];
        foreach (TrackerNoteEvent e in events)
        {
            if (e.Tied && open.TryGetValue(e.Channel, out (int At, List<(long At, int Cents)> Pitches) known)
                && notes[known.At] is { } before && TieJoin.Continues(before.Frame + before.Frames, e.Frame))
            {
                known.Pitches.Add((e.Frame - before.Frame, ((e.Pitch - before.First.Pitch) * 100) + e.Cents - before.First.Cents));
                notes[known.At] = before with { Frames = e.Frame + e.Frames - before.Frame };
                continue;
            }

            List<(long At, int Cents)> pitches = [(0, 0)];
            open[e.Channel] = (notes.Count, pitches);
            notes.Add(new Note(e.Frame, Math.Max(1, e.Frames), e, pitches));
        }

        return notes;
    }

    // the pitch of the pieces as a curve inside the note; the points that say least go first when there are more than a curve may have
    private static string? Curve(Note note, Grid grid, SongClock? song)
    {
        List<(long Micro, int Value)> points = [];
        foreach ((long at, int cents) in note.Pitches)
        {
            // frames of the note as a millionth of a quarter note: frames x quarters / (frames of a bar x over)
            long bar = grid.SamplesPerBar * grid.Over;
            long micro = song is null
                ? (long)(((Int128)at * grid.Quarters * Micro) + (bar / 2)) / bar
                : (long)Math.Round((song.QuartersAt(note.Frame + at) - song.QuartersAt(note.Frame)) * Micro);
            long place = Math.Min(micro, NoteCurves.MaxMicro);
            int value = Math.Clamp(cents, -2400, 2400);
            if (points.Count > 0 && points[^1].Micro == place) points[^1] = (place, value);
            else points.Add((place, value));
        }

        if (points.All(p => p.Value == 0)) return null;
        Thin(points);
        return NoteCurves.Format(points);
    }

    private static void Thin(List<(long Micro, int Value)> points)
    {
        while (true)
        {
            int least = -1;
            double error = double.MaxValue;
            for (int i = 1; i < points.Count - 1; i++)
            {
                (long a, int va) = points[i - 1];
                (long b, int vb) = points[i + 1];
                double off = Math.Abs(points[i].Value - (va + ((vb - (double)va) * (points[i].Micro - a) / (b - a))));
                if (off < error) (least, error) = (i, off);
            }

            bool tooMany = points.Count > NoteCurves.MaxPoints || NoteCurves.Format(points).Length > NoteCurves.MaxText;
            if (least < 0 || (!tooMany && error > 0.5)) return;
            points.RemoveAt(least);
        }
    }

    // the pieces of the take as whole notes, in frames of the block
    private static (List<Given> Notes, int Other) Read(byte[] take, BlockClock clock)
    {
        List<Given> notes = [];
        List<(Given Note, bool Tied)> pieces = [];
        int other = 0;
        using JsonDocument json = JsonDocument.Parse(take);
        double perBeat = clock.SamplesPerBar / clock.BeatsPerBar;
        (long quarters, long over) = MidiMeter.Fraction(clock.BeatsPerBar);
        if (!json.RootElement.TryGetProperty("notes", out JsonElement list)) return (notes, 0);
        foreach (JsonElement n in list.EnumerateArray().Take(MostNotes))
        {
            long line = (long)(n.GetProperty("bar").GetInt32() - 1) * clock.SamplesPerBar;
            long start, end;
            if (n.TryGetProperty("tick", out JsonElement tick) && n.TryGetProperty("ticks", out JsonElement ticks) && n.TryGetProperty("ppq", out JsonElement ppq))
            {
                Grid grid = new(Math.Max(1, ppq.GetInt64()), quarters, over, clock.SamplesPerBar);
                start = line + grid.Frame(tick.GetInt64());
                end = line + grid.Frame(tick.GetInt64() + ticks.GetInt64());
            }
            else
            {
                double beat = n.TryGetProperty("beat", out JsonElement b) ? b.GetDouble() : 0, beats = n.TryGetProperty("beats", out JsonElement l) ? l.GetDouble() : clock.BeatsPerBar;
                start = line + (long)Math.Round(beat * perBeat);
                end = line + (long)Math.Round((beat + beats) * perBeat);
            }

            int velocity = n.TryGetProperty("velocity", out JsonElement v) ? Math.Clamp(v.GetInt32(), 1, 127) : 96;
            int channel = n.TryGetProperty("channel", out JsonElement c) ? Math.Clamp(c.GetInt32() + 1, 0, 16) : 0;
            bool tied = n.TryGetProperty("tie", out JsonElement t) && t.ValueKind == JsonValueKind.True;
            int fine = n.TryGetProperty("fine", out JsonElement f) ? Math.Clamp(f.GetInt32(), -2400, 2400) : 0;
            int pan = n.TryGetProperty("pan", out JsonElement p) ? Math.Clamp(p.GetInt32(), -100, 100) : 0;
            List<(long Micro, int Value)> points = [];
            if (n.TryGetProperty("curves", out JsonElement curves) && curves.ValueKind == JsonValueKind.Object)
            {
                if (!tied && curves.EnumerateObject().Any(lane => lane.Name != "pitch")) other++;
                if (curves.TryGetProperty("pitch", out JsonElement text) && NoteCurves.TryParse(text.GetString() ?? string.Empty, -2400, 2400, out List<(long Micro, int Value)> read)) points = read;
            }

            if (start < 0) continue;
            pieces.Add((new Given(start, Math.Max(start + 1, end), Math.Clamp(n.GetProperty("pitch").GetInt32(), 0, 127), velocity, channel, fine, pan, [(start, points)]), tied));
        }

        Dictionary<(int Pitch, int Channel), int> last = [];
        foreach ((Given note, bool tied) in pieces.OrderBy(p => p.Note.Start).ThenBy(p => p.Note.Pitch).ThenBy(p => p.Note.Channel))
        {
            if (tied && last.TryGetValue((note.Pitch, note.Channel), out int at) && TieJoin.Continues(notes[at].End, note.Start))
            {
                // a piece without a curve of its own goes on with the one before it
                notes[at] = notes[at] with { End = note.End, Curves = note.Curves[0].Points.Count > 0 ? [.. notes[at].Curves, note.Curves[0]] : notes[at].Curves };
                continue;
            }

            last[(note.Pitch, note.Channel)] = notes.Count;
            notes.Add(note);
        }

        return (notes, other);
    }

    // a part of a quarter note with at most six decimals, as every note take writes it
    private static decimal Beats(long ticks, long ppq) => (((ticks * Micro) + (ppq / 2)) / ppq) / 1_000_000m;
}
