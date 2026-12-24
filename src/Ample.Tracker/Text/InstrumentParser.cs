using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Reads an instrument.</summary>
internal static class InstrumentParser
{
    /// <summary>Reads everything behind the first word.</summary>
    internal static void Read(WordCursor c, SectionResult r)
    {
        TrackerInstrument i = new TrackerInstrument { Name = SectionParser.Heading(c, r, "instrument", 1, ModelLimits.Instruments) };
        NoteMapEntry[]? map = null;
        if (!c.Open("An instrument"))
        {
            r.Instrument = i;
            return;
        }

        while (c.Inside())
        {
            if (c.TakeIf("map"))
            {
                if (map is null)
                {
                    map = new NoteMapEntry[TrackerInstrument.Keys];
                    for (int k = 0; k < map.Length; k++) map[k] = new NoteMapEntry((byte)(k + 1), 0);
                }

                Map(c, r, map);
            }
            else if (c.TakeIf("volume-envelope")) i = i with { VolumeEnvelope = Envelope(c, 0, 64, false) };
            else if (c.TakeIf("pan-envelope")) i = i with { PanEnvelope = Envelope(c, -32, 32, false) };
            else if (c.TakeIf("pitch-envelope")) i = i with { PitchEnvelope = Envelope(c, -32, 32, false) };
            else if (c.TakeIf("filter-envelope")) i = i with { PitchEnvelope = Envelope(c, -32, 32, true) };
            else if (c.TakeIf("nna")) i = i with { Nna = (NewNoteAction)Math.Max(0, c.Choice("The new note action", TextWords.NewNotes)) };
            else if (c.TakeIf("dct")) i = i with { Dct = (DuplicateCheck)Math.Max(0, c.Choice("The duplicate check", TextWords.Checks)) };
            else if (c.TakeIf("dca")) i = i with { Dca = (DuplicateAction)Math.Max(0, c.Choice("The duplicate action", TextWords.Actions)) };
            else if (c.TakeIf("fadeout")) i = i with { Fadeout = c.Int("The fadeout", 0, 65535 * 64, 0) };
            else if (c.TakeIf("volume")) i = i with { GlobalVolume = c.Int("The volume of an instrument", 0, 128, 128) };
            else if (c.TakeIf("pan")) i = i with { Pan = c.Int("The pan", 0, 256, 128) };
            else if (c.TakeIf("filter")) i = Filter(c, i);
            else if (c.TakeIf("random")) i = Randoms(c, i);
            else if (c.TakeIf("pitch-pan"))
            {
                i = i with { PitchPanSeparation = c.Int("The pitch-pan", -32, 32, 0) };
                if (c.TakeIf("center")) i = i with { PitchPanCenter = Note(c, TrackerNote.Middle) };
            }
            else if (c.TakeIf("plugin")) i = i with { Plugin = c.Int("The plugin", 0, ModelLimits.Plugins, 0) };
            else if (c.TakeIf("velocity")) i = i with { VelocityStyle = (PluginVelocity)Math.Max(0, c.Choice("The velocity", TextWords.Velocities)) };
            else if (c.TakeIf("plugin-volume")) i = i with { VolumeStyle = (PluginVolume)Math.Max(0, c.Choice("The plugin volume", TextWords.PluginVolumes)) };
            else if (c.TakeIf("midi")) i = Midi(c, i);
            else if (c.TakeIf("ramp")) i = i with { VolumeRamp = (ushort)c.Int("The ramp", 0, 65535, 0) };
            else if (c.TakeIf("resampling")) i = i with { Resampling = (ResamplingChoice)Math.Max(0, c.Choice("The resampling", TextWords.Resamplings)) };
            else if (c.TakeIf("tuning")) i = i with { Tuning = c.Int("The tuning", 1, ModelLimits.Tunings, 1) };
            else if (c.TakeIf("lock-tempo")) i = i with { LockTempo = (int)Math.Floor(c.Number("The tempo", 0, 6553.9999, 0) * 10000 + 0.5) };
            else if (c.TakeIf("file-name")) i = i with { FileName = c.Text("The file name") };
            else if (c.TakeIf("xm-type")) i = i with { XmTypeByte = (byte)c.Int("The XM type", 0, 255, 0) };
            else c.Unknown("instrument");
        }

        r.Instrument = map is null ? i : i with { Map = [.. map] };
    }

    // A note by its name; reported when it is none.
    private static int Note(WordCursor c, int otherwise)
    {
        Word w = c.Take();
        int note = CellText.NoteOf(w.Value);
        if (note >= 1 && note <= 120) return note;
        c.Error("AMP7003", $"{w.Value} is no note from C-0 to B-9.", w);
        return otherwise;
    }

    private static void Map(WordCursor c, SectionResult r, NoteMapEntry[] map)
    {
        Word w = c.Take();
        int dots = w.Value.IndexOf("..", StringComparison.Ordinal);
        int from = CellText.NoteOf(dots > 0 ? w.Value.Substring(0, dots) : w.Value), to = dots > 0 ? CellText.NoteOf(w.Value.Substring(dots + 2)) : from;
        if (from < 1 || from > 120 || to < from || to > 120)
        {
            c.Error("AMP7003", $"{w.Value} is no note or range of notes such as C-3..B-5.", w);
            c.SkipLine();
            return;
        }

        if (!c.TakeKind(WordKind.Equals)) c.Error("AMP7003", "Behind the keys comes = and the number of a sample.", c.Peek);
        Word at = c.Peek;
        int sample = c.Int("The sample", 0, ModelLimits.Samples, 0), fixedNote = 0, up = 0;
        if (c.TakeIf("note")) fixedNote = Note(c, 0);
        else if (c.TakeIf("transpose")) up = c.Int("The transpose", -119, 119, 0);
        for (int k = from - 1; k < to; k++) map[k] = new NoteMapEntry((byte)(fixedNote > 0 ? fixedNote : Math.Clamp(k + 1 + up, 1, 120)), (ushort)sample);
        if (sample > 0) r.Uses.Add(new SongValue("sample", sample, "", at));
    }

    private static TrackerEnvelope Envelope(WordCursor c, int low, int high, bool filter)
    {
        TrackerEnvelope e = new TrackerEnvelope { IsFilter = filter };
        while (!c.Done && c.Peek.Kind != WordKind.Open)
        {
            if (c.TakeIf("on")) e = e with { On = true };
            else if (c.TakeIf("carry")) e = e with { Carry = true };
            else if (c.TakeIf("loop")) e = e with { Loop = Points(c, "The loop of an envelope") };
            else if (c.TakeIf("sustain")) e = e with { Sustain = Points(c, "The sustain loop of an envelope") };
            else if (c.TakeIf("release")) e = e with { ReleaseNode = c.Int("The release point", 0, ModelLimits.Points - 1, 0) };
            else c.Unknown("instrument");
        }

        Word at = c.Peek;
        List<EnvelopePoint> points = [];
        if (!c.Open("An envelope")) return e;
        while (c.Inside())
        {
            Word w = c.Take();
            int colon = w.Value.IndexOf(':', StringComparison.Ordinal);
            int tick = colon > 0 ? Num.Int(w.Value.Substring(0, colon), -1) : -1, value = colon > 0 ? Num.Int(w.Value.Substring(colon + 1), -999) : -999;
            if (tick < 0 || tick > 65535 || value < low || value > high)
            {
                c.Error("AMP7003", $"A point is tick:value, with a value from {low} to {high}, such as 10:{high}; not {w.Value}.", w);
                continue;
            }

            if (points.Count > 0 && points[points.Count - 1].Tick > tick) c.Put("AMP7004", TrackerSeverity.Warning, $"The point {w.Value} comes before the one in front of it.", w);
            points.Add(new EnvelopePoint(tick, value));
        }

        if (points.Count > ModelLimits.Points) c.Error("AMP7030", $"An envelope has at most {ModelLimits.Points} points; here are {points.Count}.", at);
        bool lost = (e.Loop is not null && e.Loop.Value.End >= points.Count) || (e.Sustain is not null && e.Sustain.Value.End >= points.Count)
            || (e.ReleaseNode is not null && e.ReleaseNode.Value >= points.Count);
        if (lost) c.Error("AMP7003", $"The loop, sustain or release names a point that is not there: the points are 0 to {points.Count - 1}.", at);
        return e with { Points = [.. points] };
    }

    private static EnvelopeRange? Points(WordCursor c, string what)
    {
        int[]? range = c.Range(what, ModelLimits.Points - 1);
        return range is null ? null : new EnvelopeRange(range[0], range[1]);
    }

    private static TrackerInstrument Filter(WordCursor c, TrackerInstrument i)
    {
        while (true)
        {
            if (c.TakeIf("cutoff")) i = i with { Cutoff = (byte)c.Int("The cutoff", 0, 127, 127) };
            else if (c.TakeIf("resonance")) i = i with { Resonance = (byte)c.Int("The resonance", 0, 127, 0) };
            else if (c.TakeIf("low-pass")) i = i with { Filter = FilterMode.LowPass };
            else if (c.TakeIf("high-pass")) i = i with { Filter = FilterMode.HighPass };
            else return i;
        }
    }

    private static TrackerInstrument Randoms(WordCursor c, TrackerInstrument i)
    {
        while (true)
        {
            if (c.TakeIf("volume")) i = i with { RandomVolume = c.Int("The random volume", 0, 100, 0) };
            else if (c.TakeIf("pan")) i = i with { RandomPan = c.Int("The random pan", 0, 64, 0) };
            else if (c.TakeIf("cutoff")) i = i with { RandomCutoff = c.Int("The random cutoff", 0, 64, 0) };
            else if (c.TakeIf("resonance")) i = i with { RandomResonance = c.Int("The random resonance", 0, 64, 0) };
            else return i;
        }
    }

    private static TrackerInstrument Midi(WordCursor c, TrackerInstrument i)
    {
        while (true)
        {
            if (c.TakeIf("channel")) i = i with { MidiChannel = (byte)c.Int("The MIDI channel", 0, 17, 0) };
            else if (c.TakeIf("program")) i = i with { MidiProgram = (byte)c.Int("The MIDI program", 0, 128, 0) };
            else if (c.TakeIf("bank")) i = i with { MidiBank = (ushort)c.Int("The MIDI bank", 0, 65535, 0) };
            else if (c.TakeIf("bend")) i = i with { PitchWheelDepth = c.Int("The bend", -128, 255, 2) };
            else return i;
        }
    }
}
