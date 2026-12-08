using Ample.Audio.Midi;
using Ample.Language;

namespace Ample.Engine.Midi;

/// <summary>
/// The per-note expression of an MPE file (ID07): the pitch bend of the member channel of a note becomes its <c>pitchcurve</c>, controller 74 its <c>timbre</c> and
/// <c>timbrecurve</c>, the channel pressure its <c>pressure</c> and <c>pressurecurve</c>. A file is MPE when a track configures a zone (RPN 6 with a count above zero on
/// channel 1 or 16). The member channels carry one note at a time; the bend range is 48 semitones until the channel sets another (RPN 0).
/// </summary>
internal sealed class MpeExpression
{
    private const int DefaultRange = 48;
    private const int MaxEventsPerLane = 4096;
    private const int TargetPoints = 12;

    private readonly Dictionary<int, List<State>> byChannel = [];
    private readonly Dictionary<(int Channel, int Key), List<(long Tick, int Value)>> poly = [];
    private readonly bool mpe;
    // the zones as the file sets them, in tick order: a note belongs to the zone in force where it starts (a later configuration does not reach back)
    private readonly List<(long Tick, int Lower, int Upper)> zones = [];

    private readonly record struct State(long Tick, int Bend, int Range, int Timbre, int Pressure);

    /// <summary>Initializes a new instance of the <see cref="MpeExpression"/> class and indexes the expression events of a track.</summary>
    /// <param name="events">The events of the track, in tick order.</param>
    /// <param name="mpe">True for an MPE track (bend, controller 74 and channel pressure belong to the note); false reads the key pressure only.</param>
    public MpeExpression(IReadOnlyList<SmfEvent> events, bool mpe)
    {
        this.mpe = mpe;
        Dictionary<int, State> now = [];
        Dictionary<int, (int Msb, int Lsb)> rpn = [];
        foreach (SmfEvent e in events)
        {
            if (e.Channel is < 0 or > 15) continue;
            if (e.Kind == SmfEventKind.PolyphonicPressure)
            {
                if (!poly.TryGetValue((e.Channel, e.Data1), out List<(long Tick, int Value)>? keyed)) poly[(e.Channel, e.Data1)] = keyed = [];
                keyed.Add((e.Tick, e.Data2));
                continue;
            }

            if (!mpe) continue;
            State s = now.TryGetValue(e.Channel, out State known) ? known : Initial(e.Channel);
            (int msb, int lsb) = rpn.TryGetValue(e.Channel, out (int, int) r) ? r : (127, 127);
            switch (e.Kind)
            {
                case SmfEventKind.PitchBend: s = s with { Bend = e.Data1 + (e.Data2 << 7) }; break;
                case SmfEventKind.ChannelPressure: s = s with { Pressure = e.Data1 }; break;
                case SmfEventKind.ControlChange when e.Data1 == 74: s = s with { Timbre = e.Data2 }; break;
                case SmfEventKind.ControlChange when e.Data1 == 101: rpn[e.Channel] = (e.Data2, lsb); continue;
                case SmfEventKind.ControlChange when e.Data1 == 100: rpn[e.Channel] = (msb, e.Data2); continue;
                case SmfEventKind.ControlChange when e.Data1 == 6 && msb == 0 && lsb == 0: s = s with { Range = Math.Clamp(e.Data2, 1, 96) }; break;
                case SmfEventKind.ControlChange when e.Data1 == 6 && msb == 0 && lsb == 6 && e.Channel == 0: SetZone(e.Tick, lower: Math.Clamp(e.Data2, 0, 15)); continue;
                case SmfEventKind.ControlChange when e.Data1 == 6 && msb == 0 && lsb == 6 && e.Channel == 15: SetZone(e.Tick, upper: Math.Clamp(e.Data2, 0, 15)); continue;
                default: continue;
            }

            s = s with { Tick = e.Tick };
            now[e.Channel] = s;
            if (!byChannel.TryGetValue(e.Channel, out List<State>? list)) byChannel[e.Channel] = list = [];
            list.Add(s);
        }
    }

    // a member channel starts with 48 semitones of bend, a manager channel with 2
    private static State Initial(int channel) => new(0, 8192, channel is 0 or 15 ? 2 : DefaultRange, 64, 0);

    private static State StateAt(List<State>? list, long tick, State fallback)
    {
        if (list is null) return fallback;
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (list[mid].Tick <= tick) lo = mid + 1;
            else hi = mid;
        }

        return lo > 0 ? list[lo - 1] : fallback;
    }

    private static int PolyAt(List<(long Tick, int Value)>? list, long tick)
    {
        if (list is null) return 0;
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (list[mid].Tick <= tick) lo = mid + 1;
            else hi = mid;
        }

        return lo > 0 ? list[lo - 1].Value : 0;
    }

    private void SetZone(long tick, int? lower = null, int? upper = null)
    {
        (long _, int nowLower, int nowUpper) = zones.Count > 0 ? zones[^1] : (0, 0, 0);
        (long, int, int) next = (tick, lower ?? nowLower, upper ?? nowUpper);
        if (zones.Count > 0 && zones[^1].Tick == tick) zones[^1] = next;
        else zones.Add(next);
    }

    // the manager channel of the zone a member channel belongs to at a tick, or -1
    private int ManagerOf(int channel, long tick)
    {
        int at = FirstAfter(zones, z => z.Tick, tick) - 1;
        (int lower, int upper) = at >= 0 ? (zones[at].Lower, zones[at].Upper) : (0, 0);
        return channel is 0 or 15 ? -1 : channel <= lower ? 0 : channel >= 15 - upper ? 15 : -1;
    }

    /// <summary>
    /// The events that decide the MPE state of a track. The tracks of a format-1 file play together, so a zone set in one track holds for the member notes of
    /// another (events in tick order, the earlier track first); the tracks of a format-0 or format-2 file stand alone.
    /// </summary>
    /// <param name="tracks">The events of every track.</param>
    /// <param name="format">The format of the file.</param>
    /// <param name="index">The track.</param>
    /// <returns>The events to read the MPE state from.</returns>
    internal static IReadOnlyList<SmfEvent> Scope(IReadOnlyList<IReadOnlyList<SmfEvent>> tracks, int format, int index)
    {
        if (format != 1 || tracks.Count < 2) return tracks[index];
        return [.. tracks.SelectMany(t => t).OrderBy(e => e.Tick)];
    }

    /// <summary>Gets a value indicating whether a track configures an MPE zone.</summary>
    /// <param name="events">The events of the track.</param>
    /// <returns>True for an MPE track.</returns>
    public static bool IsMpe(IReadOnlyList<SmfEvent> events)
    {
        Dictionary<int, (int Msb, int Lsb)> rpn = [];
        foreach (SmfEvent e in events)
        {
            if (e.Kind != SmfEventKind.ControlChange || e.Channel is not (0 or 15)) continue;
            (int msb, int lsb) = rpn.TryGetValue(e.Channel, out (int, int) r) ? r : (127, 127);
            if (e.Data1 == 101) rpn[e.Channel] = (e.Data2, lsb);
            else if (e.Data1 == 100) rpn[e.Channel] = (msb, e.Data2);
            else if (e.Data1 == 6 && msb == 0 && lsb == 6 && e.Data2 > 0) return true;
        }

        return false;
    }

    /// <summary>Converts a pitch bend to cents.</summary>
    /// <param name="bend">The 14-bit bend.</param>
    /// <param name="range">The bend range in semitones.</param>
    /// <returns>The cents, within the range of a pitch curve.</returns>
    public static int Cents(int bend, int range) => (int)Math.Clamp(Math.Round((double)(bend - 8192) * range * 100 / 8192, MidpointRounding.AwayFromZero), -2400, 2400);

    /// <summary>Converts a controller or pressure value to percent.</summary>
    /// <param name="value">The value, 0 to 127.</param>
    /// <returns>The percent, 0 to 100.</returns>
    public static int Percent(int value) => ((Math.Clamp(value, 0, 127) * 100) + 63) / 127;

    /// <summary>Reads the expression of one note.</summary>
    /// <param name="note">The note.</param>
    /// <param name="ppq">The ticks of a quarter note.</param>
    /// <returns>The timbre and the pressure at the start (the defaults when a curve moves them) and the curve marks.</returns>
    public (int Timbre, int Pressure, string Curves) At(MidiNoteSpan note, int ppq)
    {
        byChannel.TryGetValue(note.Channel, out List<State>? own);
        int managerChannel = mpe ? ManagerOf(note.Channel, note.StartTick) : -1;
        List<State>? manager = null;
        if (managerChannel >= 0) byChannel.TryGetValue(managerChannel, out manager);
        poly.TryGetValue((note.Channel, note.Pitch), out List<(long Tick, int Value)>? keyed);
        State ownStart = Initial(note.Channel), managerStart = Initial(managerChannel < 0 ? 0 : managerChannel);

        // the places inside the note where something moves, in order
        List<long> ticks = [];
        foreach (List<State>? source in new[] { own, manager })
        {
            if (source is null) continue;
            int from = FirstAfter(source, x => x.Tick, note.StartTick);
            for (int i = from, taken = 0; i < source.Count && source[i].Tick < note.EndTick && taken < MaxEventsPerLane; i++, taken++) ticks.Add(source[i].Tick);
        }

        if (keyed is not null)
        {
            int from = FirstAfter(keyed, x => x.Tick, note.StartTick);
            for (int i = from, taken = 0; i < keyed.Count && keyed[i].Tick < note.EndTick && taken < MaxEventsPerLane; i++, taken++) ticks.Add(keyed[i].Tick);
        }

        ticks = [.. ticks.Distinct().Order().Where(t => (t - note.StartTick) * StructuredMidiNotes.MicrobeatsPerBeat / ppq <= NoteCurves.MaxMicro)];
        List<(long Micro, int Value)> pitch = [], timbre = [], pressure = [], keyPressure = [];
        foreach (long tick in ticks.Prepend(note.StartTick))
        {
            long at = Math.Max(tick, note.StartTick);
            long micro = (at - note.StartTick) * StructuredMidiNotes.MicrobeatsPerBeat / ppq;
            State m = StateAt(own, at, ownStart), g = managerChannel >= 0 ? StateAt(manager, at, managerStart) : managerStart;
            pitch.Add((micro, Math.Clamp(Cents(m.Bend, m.Range) + (managerChannel >= 0 ? Cents(g.Bend, g.Range) : 0), -2400, 2400)));
            timbre.Add((micro, Percent(m.Timbre)));
            pressure.Add((micro, Percent(m.Pressure)));
            keyPressure.Add((micro, Percent(PolyAt(keyed, at))));
        }

        // the key pressure of the note counts only when the channel has no pressure of its own for it
        if (pressure.All(p => p.Value == 0)) pressure = keyPressure;
        if (!mpe) (pitch, timbre) = ([(0, 0)], [(0, 50)]);

        string curves = string.Empty;
        int timbreMark = 50, pressureMark = 0;
        (string Key, List<(long Micro, int Value)> Points, int Tolerance)[] lanes = [("pitchcurve", pitch, 2), ("pressurecurve", pressure, 1), ("timbrecurve", timbre, 1)];
        foreach ((string key, List<(long Micro, int Value)> points, int tolerance) in lanes)
        {
            List<(long Micro, int Value)> reduced = Reduce(points, tolerance);
            bool flat = reduced.Count == 1;
            if (key == "timbrecurve" && flat) timbreMark = reduced[0].Value;
            else if (key == "pressurecurve" && flat) pressureMark = reduced[0].Value;
            else if (!(key == "pitchcurve" && flat && reduced[0].Value == 0)) curves += ";" + key + "=" + NoteCurves.Format(reduced);
        }

        return (timbreMark, pressureMark, curves);
    }

    private static int FirstAfter<T>(List<T> items, Func<T, long> tickOf, long tick)
    {
        int lo = 0, hi = items.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (tickOf(items[mid]) <= tick) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    // the points a curve needs: events that move the value by no more than the tolerance away from the straight line are dropped, then the most important ones are kept
    private static List<(long Micro, int Value)> Reduce(List<(long Micro, int Value)> points, int tolerance)
    {
        List<(long Micro, int Value)> deduped = [];
        foreach ((long micro, int value) in points)
        {
            if (deduped.Count >= 2 && deduped[^1].Value == value && deduped[^2].Value == value) { deduped[^1] = (micro, value); continue; }
            if (deduped.Count > 0 && deduped[^1].Micro == micro) { deduped[^1] = (micro, value); continue; }
            deduped.Add((micro, value));
        }

        for (int eps = tolerance; ; eps = (eps * 2) + 1)
        {
            List<(long Micro, int Value)> kept = Simplify(deduped, eps);
            if (kept.Count == 2 && kept[0].Value == kept[1].Value) kept = [kept[0]];
            if (kept.Count <= TargetPoints && NoteCurves.Format(kept).Length <= NoteCurves.MaxText - 8) return kept;
        }
    }

    private static List<(long Micro, int Value)> Simplify(List<(long Micro, int Value)> points, int tolerance)
    {
        if (points.Count <= 2) return [.. points];
        bool[] keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        Stack<(int From, int To)> work = [];
        work.Push((0, points.Count - 1));
        while (work.Count > 0)
        {
            (int from, int to) = work.Pop();
            double worst = -1;
            int at = -1;
            for (int i = from + 1; i < to; i++)
            {
                double line = points[from].Value + ((points[to].Value - (double)points[from].Value) * (points[i].Micro - points[from].Micro) / Math.Max(1, points[to].Micro - points[from].Micro));
                double off = Math.Abs(points[i].Value - line);
                if (off > worst) { worst = off; at = i; }
            }

            if (at < 0 || worst <= tolerance) continue;
            keep[at] = true;
            work.Push((from, at));
            work.Push((at, to));
        }

        return [.. points.Where((_, i) => keep[i])];
    }
}
