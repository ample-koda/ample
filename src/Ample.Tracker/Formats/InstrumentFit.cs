namespace Ample.Tracker.Formats;

/// <summary>Makes the instruments of a module into ones that a format holds, and for XM the list of samples too: there a sample belongs to
/// one instrument, and the file has them in that order.</summary>
internal sealed class InstrumentFit
{
    private readonly FlavourRules rules;
    private readonly ModuleDraft d;
    private readonly LossList losses;
    private readonly string name;
    private TrackerPlace place = TrackerPlace.None;

    internal InstrumentFit(FlavourRules rules, ModuleDraft d, LossList losses)
    {
        this.rules = rules;
        this.d = d;
        this.losses = losses;
        name = FormatRules.Of(rules.Format).Name;
    }

    private bool IsXm => rules.Format == TrackerFormat.Xm;

    private void Lose(string what, bool sound) => losses.Add(what, place, sound);

    internal void Run()
    {
        for (int i = 0; i < d.Instruments.Count; i++)
        {
            place = new TrackerPlace(Field: $"instrument {i + 1}");
            d.Instruments[i] = IsXm ? ForXm(d.Instruments[i]) : ForIt(d.Instruments[i]);
        }

        if (IsXm) Owners();
    }

    // ---- Every format ----

    private TrackerInstrument Named(TrackerInstrument i)
    {
        CodePage page = FitText.PageOf(rules, d.Profile);
        TrackerInstrument made = i with { Name = FitText.Field(i.Name, IsXm ? 22 : 26, page, losses, place) };
        if (!IsXm) return made with { FileName = FitText.Field(i.FileName, 12, page, losses, place) };
        if (i.FileName.Length > 0) Lose($"The file names of samples and instruments: {name} does not have them.", false);
        return made with { FileName = "" };
    }

    // The map with its own note for every key that does not name one. The old programs have a byte for the sample.
    private NoteMapEntry[] FullMap(TrackerInstrument i)
    {
        NoteMapEntry[] map = new NoteMapEntry[TrackerInstrument.Keys];
        for (int k = 0; k < map.Length; k++)
        {
            NoteMapEntry e = k < i.Map.Length ? i.Map[k] : new NoteMapEntry(0, 0);
            int sample = e.Sample > 255 && !rules.Extended && !IsXm ? 0 : e.Sample;
            map[k] = new NoteMapEntry(e.Note == 0 ? (byte)(k + 1) : e.Note, (ushort)sample);
        }

        return map;
    }

    /// <summary>What only OpenMPT's own file, or only its extra parts, have about an instrument.</summary>
    private TrackerInstrument Common(TrackerInstrument i)
    {
        TrackerInstrument made = Named(i);
        if (rules.Format != TrackerFormat.Mptm && i.Tuning is not null)
        {
            Lose($"The tuning of instruments: {name} does not have it, so they play in twelve equal steps.", true);
            made = made with { Tuning = null };
        }

        if (!rules.Extended && i.Plugin != 0)
        {
            Lose($"Instruments that play a plugin: {name} ({rules.Flavour}) does not have them.", true);
            made = made with { Plugin = 0 };
        }

        if (!rules.Extended && (i.VolumeRamp != 0 || i.Resampling != ResamplingChoice.Default))
        {
            Lose($"The ramp and the resampling of instruments: {name} ({rules.Flavour}) does not have them.", true);
            made = made with { VolumeRamp = 0, Resampling = ResamplingChoice.Default };
        }

        if (!rules.Extended && (i.VelocityStyle != PluginVelocity.ChannelVolume || i.VolumeStyle != PluginVolume.MidiVolume))
        {
            if (i.Plugin != 0) Lose($"How the volume goes to the plugin of an instrument: {name} ({rules.Flavour}) does not say it.", true);
            made = made with { VelocityStyle = PluginVelocity.ChannelVolume, VolumeStyle = PluginVolume.MidiVolume };
        }

        bool most = !rules.Extended || IsXm;
        if (most && (i.RandomCutoff != 0 || i.RandomResonance != 0 || i.Filter != FilterMode.Unchanged || i.LockTempo != 0))
        {
            Lose($"The chance of the filter, the filter mode and the tempo lock of instruments: {name} ({rules.Flavour}) does not have them.", true);
            made = made with { RandomCutoff = 0, RandomResonance = 0, Filter = FilterMode.Unchanged, LockTempo = 0 };
        }

        return made;
    }

    // ---- IT and MPTM ----

    private TrackerInstrument ForIt(TrackerInstrument i)
    {
        TrackerInstrument made = Common(i) with { XmTypeByte = 0, Map = [.. FullMap(i)] };
        made = made with
        {
            VolumeEnvelope = ItEnvelope(i.VolumeEnvelope, false),
            PanEnvelope = ItEnvelope(i.PanEnvelope, false),
            PitchEnvelope = ItEnvelope(i.PitchEnvelope, true),
        };
        if (rules.Extended) return made;
        int fade = Math.Min((i.Fadeout + 16) / 32 * 32, 65535 / 32 * 32);
        if (fade != i.Fadeout) Lose($"The fadeout of instruments is rounded to steps of 32: {name} has no finer ones.", true);
        made = made with { Fadeout = fade };
        if (i.Pan is not null)
        {
            int pan = (i.Pan.Value + 2) / 4 * 4;
            if (pan != i.Pan.Value) Lose($"The pan of instruments is rounded to the 65 places of {name}.", true);
            made = made with { Pan = pan };
        }

        if (i.MidiChannel != 0 && i.PitchWheelDepth != d.Profile.PitchWheelDepth) Lose($"The pitch wheel depth of instruments: {name} has one for the whole song.", true);
        return made with { PitchWheelDepth = d.Profile.PitchWheelDepth };
    }

    private TrackerEnvelope ItEnvelope(TrackerEnvelope e, bool pitch)
    {
        TrackerEnvelope made = Fewer(e);
        if (e.ReleaseNode is not null && !rules.Extended)
        {
            Lose($"The release point of envelopes: {name} ({rules.Flavour}) does not have it.", true);
            made = made with { ReleaseNode = null };
        }

        return !pitch && e.IsFilter ? made with { IsFilter = false } : made;
    }

    // ---- XM ----

    private TrackerInstrument ForXm(TrackerInstrument i)
    {
        TrackerInstrument made = Common(i);
        if (i.Nna != NewNoteAction.Cut || i.Dct != DuplicateCheck.None)
        {
            Lose($"Notes that sound on behind the next one (NNA): {name} has one voice for each channel.", true);
        }

        if (i.Cutoff is not null || i.Resonance is not null) Lose($"The filters of instruments: {name} has none.", true);
        if (i.PitchEnvelope.On) Lose($"The pitch and filter envelopes of instruments: {name} does not have them.", true);
        if (i.GlobalVolume != 128) Lose($"The global volume of instruments: {name} does not have it.", true);
        if (i.Pan is not null) Lose($"The pan of instruments: {name} has it for samples only.", true);
        if (i.PitchPanSeparation != 0) Lose($"The pan by pitch of instruments: {name} does not have it.", true);
        if (i.RandomVolume != 0 || i.RandomPan != 0) Lose($"The chance in the volume and pan of instruments: {name} does not have it.", true);
        NoteMapEntry[] map = FullMap(i);
        bool other = false;
        for (int k = 0; k < map.Length; k++)
        {
            bool inside = k >= 12 && k < 108;
            other |= inside && map[k].Sample != 0 && map[k].Note != k + 1;
            map[k] = new NoteMapEntry((byte)(k + 1), inside && map[k].Sample <= d.Samples.Count ? map[k].Sample : (ushort)0);
        }

        if (other) Lose($"Keys that play another note than their own: {name} has only the transpose of a sample.", true);
        if (i.Fadeout > 65535) Lose("The fadeout of instruments: XM holds at most 65535.", true);
        int fade = Math.Clamp(i.Fadeout, 0, 65535), wheel = i.MidiChannel == 0 ? 2 : i.PitchWheelDepth;
        TrackerInstrument midi = Midi(made);
        return new TrackerInstrument
        {
            Name = made.Name,
            Map = [.. map],
            VolumeEnvelope = XmEnvelope(i.VolumeEnvelope),
            PanEnvelope = XmEnvelope(i.PanEnvelope),
            Fadeout = fade,
            MidiChannel = midi.MidiChannel,
            MidiProgram = midi.MidiProgram,
            MidiBank = midi.MidiBank,
            PitchWheelDepth = wheel,
            Plugin = made.Plugin,
            VolumeRamp = made.VolumeRamp,
            Resampling = made.Resampling,
            VelocityStyle = made.VelocityStyle,
            VolumeStyle = made.VolumeStyle,
            XmTypeByte = i.XmTypeByte,
        };
    }

    // FastTracker has a channel of 1 to 16 with a program of 0 to 127, and that only when MIDI is on.
    private TrackerInstrument Midi(TrackerInstrument i)
    {
        // the bytes have no way to say that there is a channel and no program
        if (rules.Extended) return i.MidiChannel != 0 && i.MidiProgram == 0 ? i with { MidiProgram = 1 } : i;
        int channel = Math.Min((int)i.MidiChannel, 16), program = channel == 0 ? 0 : Math.Clamp((int)i.MidiProgram, 1, 128);
        bool same = channel == i.MidiChannel && i.MidiBank == 0 && (program == i.MidiProgram || i.MidiProgram == 0);
        if (!same) Lose($"The MIDI bank and channel of instruments: {name} ({rules.Flavour}) has channels 1 to 16 and programs only.", true);
        return i with { MidiChannel = (byte)channel, MidiProgram = (byte)program, MidiBank = 0 };
    }

    private TrackerEnvelope XmEnvelope(TrackerEnvelope e)
    {
        TrackerEnvelope made = Fewer(e);
        if (e.On && (e.Carry || e.ReleaseNode is not null)) Lose($"Envelopes that go on in the next note or have a release point: {name} does not have them.", true);
        EnvelopeRange? sustain = made.Sustain;
        if (sustain is not null && sustain.Value.Start != sustain.Value.End)
        {
            if (e.On) Lose($"The sustain loop of envelopes: {name} holds one point, and the last of the loop is taken.", true);
            sustain = new EnvelopeRange(sustain.Value.End, sustain.Value.End);
        }

        return new TrackerEnvelope { Points = made.Points, On = made.On && made.Points.Length > 0, Loop = made.Loop, Sustain = sustain };
    }

    // ---- Envelopes ----

    // Points over the limit go one by one: always the one that changes the line least, and never one that a loop needs.
    private TrackerEnvelope Fewer(TrackerEnvelope e)
    {
        if (e.Points.Length == 0) return e.Loop is null && e.Sustain is null && e.ReleaseNode is null ? e : e with { Loop = null, Sustain = null, ReleaseNode = null };
        if (e.Points.Length <= rules.Points) return e;
        if (e.On) Lose($"Envelopes of more than {rules.Points} points: the points that change the line least are left out.", true);
        List<EnvelopePoint> points = [.. e.Points];
        List<int> old = [];
        for (int i = 0; i < points.Count; i++) old.Add(i);
        while (points.Count > rules.Points)
        {
            int best = -1;
            long least = long.MaxValue;
            for (int i = 1; i < points.Count - 1; i++)
            {
                if (IsNeeded(e, old[i])) continue;
                EnvelopePoint a = points[i - 1], b = points[i], c = points[i + 1];
                long change = Math.Abs((long)(b.Value - a.Value) * (c.Tick - a.Tick) - (long)(c.Value - a.Value) * (b.Tick - a.Tick));
                if (change >= least) continue;
                least = change;
                best = i;
            }

            points.RemoveAt(best);
            old.RemoveAt(best);
        }

        return e with { Points = [.. points], Loop = Moved(e.Loop, old), Sustain = Moved(e.Sustain, old), ReleaseNode = e.ReleaseNode is null ? null : old.IndexOf(e.ReleaseNode.Value) };
    }

    private static bool IsNeeded(TrackerEnvelope e, int point) =>
        (e.Loop is not null && (e.Loop.Value.Start == point || e.Loop.Value.End == point))
        || (e.Sustain is not null && (e.Sustain.Value.Start == point || e.Sustain.Value.End == point))
        || (e.ReleaseNode is not null && e.ReleaseNode.Value == point);

    private static EnvelopeRange? Moved(EnvelopeRange? r, List<int> old) => r is null ? null : new EnvelopeRange(old.IndexOf(r.Value.Start), old.IndexOf(r.Value.End));

    // ---- The samples of XM ----

    // Which instrument a sample that no key plays goes with: the one that has the sample before it.
    private int[] Keepers()
    {
        int[] keeper = new int[d.Samples.Count];
        Array.Fill(keeper, -1);
        for (int i = 0; i < d.Instruments.Count; i++)
        {
            foreach (NoteMapEntry e in d.Instruments[i].Map)
            {
                if (e.Sample > 0 && keeper[e.Sample - 1] < 0) keeper[e.Sample - 1] = i;
            }
        }

        int last = 0;
        for (int s = 0; s < keeper.Length; s++)
        {
            if (keeper[s] < 0) keeper[s] = last;
            last = keeper[s];
        }

        return keeper;
    }

    private void Owners()
    {
        if (d.Instruments.Count == 0 && d.Samples.Count > 0) d.Instruments.Add(new TrackerInstrument { Map = [.. FullMap(TrackerInstrument.Empty)] });
        int[] keeper = Keepers();
        List<TrackerSample> all = [];
        for (int i = 0; i < d.Instruments.Count; i++)
        {
            place = new TrackerPlace(Field: $"instrument {i + 1}");
            List<int> own = [];
            bool[] has = new bool[d.Samples.Count];
            foreach (NoteMapEntry e in d.Instruments[i].Map)
            {
                if (e.Sample > 0) has[e.Sample - 1] = true;
            }

            for (int s = 0; s < has.Length; s++)
            {
                if (has[s] || keeper[s] == i) own.Add(s);
            }

            if (own.Count > rules.SamplesEach) losses.Refuse($"Instrument {i + 1} plays {own.Count} samples; {name} ({rules.Flavour}) holds at most {rules.SamplesEach} in one instrument.", place);
            if (own.Count > 0 && d.Samples[own[0]].Frames > 0 && HasSilentKey(d.Instruments[i]))
                Lose($"Keys without a sample: {name} plays the first sample of the instrument on them.", true);
            d.Instruments[i] = own.Count == 0 ? Bare(d.Instruments[i]) : Renumbered(d.Instruments[i], own, all.Count);
            d.Owned.Add(own.Count);
            int first = all.Count;
            foreach (int s in own) all.Add(d.Samples[s]);
            OneVibrato(all, first);
        }

        d.Samples.Clear();
        d.Samples.AddRange(all);
        if (rules.Extended) return;
        // FastTracker 2 writes the same byte in all of them: with another one a reader takes the file for one of another program
        for (int i = 1; i < d.Instruments.Count; i++) d.Instruments[i] = d.Instruments[i] with { XmTypeByte = d.Instruments[0].XmTypeByte };
    }

    private static bool HasSilentKey(TrackerInstrument i)
    {
        for (int k = 12; k < 108; k++)
        {
            if (i.Map[k].Sample == 0) return true;
        }

        return false;
    }

    // An instrument without samples is a short one in the file: a name, and what OpenMPT adds.
    private TrackerInstrument Bare(TrackerInstrument i)
    {
        TrackerInstrument made = new TrackerInstrument { Name = i.Name, Map = i.Map, XmTypeByte = i.XmTypeByte };
        if (!rules.Extended)
        {
            if (i.MidiChannel != 0) Lose($"Instruments with MIDI and no sample: {name} ({rules.Flavour}) keeps only the name of them.", true);
            return made;
        }

        if (i.MidiChannel != 0 && i.PitchWheelDepth != 2) Lose($"The pitch wheel depth of instruments without a sample: {name} has no place for it.", true);
        if (i.Plugin != 0 && (i.VolumeEnvelope.On || i.PanEnvelope.On)) Lose($"The envelopes of instruments without a sample: {name} has no place for them.", true);
        return made with
        {
            Plugin = i.Plugin,
            VolumeRamp = i.VolumeRamp,
            Resampling = i.Resampling,
            VelocityStyle = i.VelocityStyle,
            VolumeStyle = i.VolumeStyle,
            MidiChannel = i.MidiChannel,
            MidiProgram = i.MidiProgram,
            MidiBank = i.MidiBank,
        };
    }

    // a key without a sample plays the first one of the instrument: the file has no way to say that it is silent
    private static TrackerInstrument Renumbered(TrackerInstrument i, List<int> own, int first)
    {
        NoteMapEntry[] map = [.. i.Map];
        for (int k = 0; k < map.Length; k++)
        {
            if (map[k].Sample > 0) map[k] = map[k] with { Sample = (ushort)(first + own.IndexOf(map[k].Sample - 1) + 1) };
            else if (k >= 12 && k < 108) map[k] = map[k] with { Sample = (ushort)(first + 1) };
        }

        return i with { Map = [.. map] };
    }

    // The vibrato stands with the instrument and holds for all its samples.
    private void OneVibrato(List<TrackerSample> all, int first)
    {
        AutoVibrato? given = null;
        for (int s = first; s < all.Count; s++)
        {
            if (given is null || (given.Depth == 0 && all[s].Vibrato.Depth != 0)) given = all[s].Vibrato;
        }

        for (int s = first; s < all.Count; s++)
        {
            if (all[s].Vibrato == given) continue;
            if (all[s].Vibrato.Depth != 0 || all[s].Frames > 0) Lose($"Samples of one instrument with another vibrato: {name} has one for all of them.", true);
            all[s] = all[s] with { Vibrato = given! };
        }
    }
}
