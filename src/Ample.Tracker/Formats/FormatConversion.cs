using Ample.Tracker.Editing;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Formats;

/// <summary>What a channel does at the place that the conversion has reached.</summary>
internal sealed class ChannelTrace
{
    /// <summary>A channel at the start of the song.</summary>
    internal ChannelTrace(int pan)
    {
        Pan = pan;
    }

    /// <summary>The number that the cells of the source gave last: a sample, or an instrument.</summary>
    internal int Instrument { get; set; }

    /// <summary>The note as the source writes it.</summary>
    internal int Note { get; set; } = TrackerNote.Middle;

    /// <summary>The sample of the target that plays.</summary>
    internal int Sample { get; set; }

    /// <summary>The rate at which it plays.</summary>
    internal double Rate { get; set; } = 8363;

    /// <summary>The pan that effects have set, 0 to 256; -1 when it moves or is surround.</summary>
    internal int Pan { get; set; }
}

/// <summary>Makes a module one of another format: the letters and the units of its effects, the tuning of its samples, its
/// instruments and its profile. What the file of a format can hold is for <see cref="TargetFit"/>.</summary>
internal sealed class FormatConversion
{
    private readonly TrackerModule module;
    private readonly TrackerFormat to;
    private readonly string profileName;
    private readonly LossList losses;
    private readonly CancellationToken token;
    private readonly bool byInstrument;
    private readonly bool bySample;
    private readonly List<TrackerSample> samples = [];
    private readonly List<int> shifts = [];
    private readonly CellConverter converter;
    private readonly EffectMemory memory;
    private readonly List<ChannelTrace> channels = [];
    private readonly string name;

    private FormatConversion(TrackerModule module, string profileName, LossList losses, CancellationToken token)
    {
        this.module = module;
        this.profileName = profileName;
        this.losses = losses;
        this.token = token;
        to = Profiles.FormatOf(profileName);
        name = FormatRules.Of(to).Name;
        byInstrument = InstrumentEdits.InCells(module);
        bySample = to is TrackerFormat.Mod or TrackerFormat.S3m;
        converter = new CellConverter(module.Profile, to, losses);
        memory = new EffectMemory(module.Profile, module.Channels.Length);
        foreach (TrackerChannel c in module.Channels) channels.Add(new ChannelTrace(c.Surround ? -1 : c.Pan));
    }

    /// <summary>The module as one of the format of a profile. A module that has that format already comes back as it is.</summary>
    internal static TrackerModule Convert(TrackerModule module, string profileName, LossList losses, CancellationToken token) =>
        module.Profile.Format == Profiles.FormatOf(profileName) ? module : new FormatConversion(module, profileName, losses, token).Run();

    private TrackerModule Run()
    {
        for (int i = 0; i < module.Samples.Length; i++) samples.Add(Sample(module.Samples[i], i + 1));
        List<TrackerInstrument> instruments = [];
        if (!bySample)
        {
            if (byInstrument || to != TrackerFormat.Xm) instruments.AddRange(module.Instruments);
            else instruments.AddRange(InstrumentsOf(module));
            if (to == TrackerFormat.Xm) KeepKeys(instruments);
        }
        else if (byInstrument)
        {
            SayInstruments();
        }

        TrackerPattern[] patterns = Patterns();
        TellRules();
        TellSettings();
        List<TrackerChannel> strips = [];
        for (int c = 0; c < module.Channels.Length; c++) strips.Add(Strip(module.Channels[c], c));
        return module with
        {
            Profile = Profile(),
            Channels = [.. strips],
            Samples = [.. samples],
            Instruments = [.. instruments],
            Patterns = [.. patterns],
            RawPeriods = [],
            Extras = [],
        };
    }

    /// <summary>An instrument for each sample, for a module that had none.</summary>
    internal static List<TrackerInstrument> InstrumentsOf(TrackerModule m)
    {
        List<TrackerInstrument> made = [];
        for (int i = 0; i < m.Samples.Length; i++)
        {
            TrackerInstrument one = new TrackerInstrument { Name = m.Samples[i].Name };
            made.Add(m.Samples[i].Frames == 0 && m.Samples[i].Opl is null && !Statements.IsAway(m.Samples[i]) ? one : one with { Map = [.. InstrumentEdits.WholeMap(i + 1)] });
        }

        return made;
    }

    private static TrackerPlace Song => TrackerPlace.None;

    /// <summary>The rate at which MOD samples of a profile play their middle C.</summary>
    internal static int ModRate(string profile) => profile == "mod-pc" ? 8363 : 8287;

    // The rate of a sample with the finetune of MOD in it; every other format has that in the rate already.
    private int RateOf(TrackerSample s) => module.Profile.Format == TrackerFormat.Mod && s.Finetune != 0
        ? (int)Math.Floor(s.C5Rate * Logs.Pow(2, s.Finetune / 96.0) + 0.5) : s.C5Rate;

    private TrackerSample Sample(TrackerSample s, int number)
    {
        int rate = RateOf(s), shift = 0;
        TrackerSample made = s with { C5Rate = rate, RelativeNote = 0, Finetune = 0 };
        if (to == TrackerFormat.Xm)
        {
            made = SampleEdits.Tuned(to, made, rate);
        }
        else if (to == TrackerFormat.Mod && s.Opl is null)
        {
            int eighths = (int)Math.Floor(Logs.Log2(rate / (double)ModRate(profileName)) * 96 + 0.5);
            shift = eighths is >= -8 and <= 7 ? 0 : (int)Math.Floor((eighths + 4) / 8.0);
            made = made with { C5Rate = ModRate(profileName), Finetune = (sbyte)(eighths - shift * 8) };
        }

        shifts.Add(shift);
        if (s.Frames == 0 && s.Opl is null && s.ExternalPath is null) return made;
        if (to is TrackerFormat.Mod or TrackerFormat.S3m or TrackerFormat.Xm && s.GlobalVolume != 64)
        {
            losses.Add($"The global volume of samples: {name} does not have it, so it goes into their volume.", Song, true);
            made = made with { GlobalVolume = 64, Volume = (s.Volume * s.GlobalVolume + 32) / 64 };
        }

        made = made with { Vibrato = Vibrato(s, number) };
        if (to == TrackerFormat.Xm && s.Pan is null) made = made with { Pan = 128 };
        return made;
    }

    // IT counts how much the depth grows in each tick, FT2 how many ticks it takes.
    private AutoVibrato Vibrato(TrackerSample s, int number)
    {
        AutoVibrato v = s.Vibrato;
        bool fromXm = module.Profile.Format == TrackerFormat.Xm, letters = module.Profile.Format is TrackerFormat.It or TrackerFormat.Mptm;
        if (v.Depth == 0 || v.Speed == 0 || (letters && v.Sweep == 0)) return new AutoVibrato();
        if (to is TrackerFormat.Mod or TrackerFormat.S3m)
        {
            losses.Add($"The vibrato of samples: {name} does not have it.", new TrackerPlace(Field: $"sample {number}"), true);
            return new AutoVibrato();
        }

        if (fromXm && to != TrackerFormat.Xm)
        {
            VibratoWave wave = v.Wave == VibratoWave.RampUp ? VibratoWave.RampDown : v.Wave;
            if (wave != v.Wave) losses.Add($"The rising saw of a sample's vibrato is written as a falling one: {name} has no other.", new TrackerPlace(Field: $"sample {number}"), true);
            int grow = v.Sweep == 0 ? 255 : Math.Clamp((v.Depth * 256 + v.Sweep / 2) / v.Sweep, 1, 255);
            return new AutoVibrato(v.Speed, v.Depth, (byte)grow, wave);
        }

        if (to != TrackerFormat.Xm || !letters) return v;
        int ticks = Math.Min(255, (v.Depth * 256 + v.Sweep / 2) / v.Sweep);
        return new AutoVibrato(v.Speed, v.Depth, (byte)ticks, v.Wave);
    }

    // XM has no note of its own for each key: a sample that sounds higher than its key gets that in its transpose, and a copy when
    // it needs more than one.
    private void KeepKeys(List<TrackerInstrument> instruments)
    {
        Dictionary<long, int> made = [];
        List<int> first = [];
        for (int i = 0; i < samples.Count; i++) first.Add(int.MinValue);
        int own = samples.Count;
        for (int i = 0; i < instruments.Count; i++)
        {
            TrackerInstrument ins = instruments[i];
            if (ins.Map.Length == 0) continue;
            NoteMapEntry[] map = new NoteMapEntry[TrackerInstrument.Keys];
            for (int k = 0; k < map.Length; k++)
            {
                NoteMapEntry e = ins.Map[k];
                map[k] = new NoteMapEntry((byte)(k + 1), e.Sample);
                if (e.Sample == 0 || e.Sample > own || k < 12 || k >= 108) continue;
                int apart = e.Note - (k + 1), at = e.Sample - 1;
                if (first[at] == int.MinValue)
                {
                    first[at] = apart;
                    if (apart != 0) samples[at] = Higher(samples[at], apart, e.Sample);
                }

                if (first[at] == apart) continue;
                long key = e.Sample * 1000L + apart;
                if (!made.TryGetValue(key, out int copy))
                {
                    samples.Add(Higher(samples[at], apart - first[at], e.Sample));
                    shifts.Add(0);
                    copy = samples.Count;
                    made[key] = copy;
                }

                map[k] = new NoteMapEntry((byte)(k + 1), (ushort)copy);
            }

            instruments[i] = ins with { Map = [.. map] };
        }
    }

    private TrackerSample Higher(TrackerSample s, int notes, int number)
    {
        int relative = s.RelativeNote + notes, kept = Math.Clamp(relative, -128, 127);
        if (kept != relative) losses.Add("A key of an instrument sounds too far from its sample for the transpose of XM.", new TrackerPlace(Field: $"sample {number}"), true);
        return s with { RelativeNote = (sbyte)kept, C5Rate = XmReader.RateOf(kept, s.Finetune) };
    }

    private void SayInstruments()
    {
        for (int i = 0; i < module.Instruments.Length; i++)
        {
            TrackerInstrument ins = module.Instruments[i];
            TrackerPlace place = new TrackerPlace(Field: $"instrument {i + 1}");
            bool shaped = ins.VolumeEnvelope.On || ins.PanEnvelope.On || ins.PitchEnvelope.On;
            if (shaped) losses.Add($"The envelopes of instruments: {name} has samples only.", place, true);
            if (ins.Nna != NewNoteAction.Cut || ins.Dct != DuplicateCheck.None) losses.Add($"Notes that sound on behind the next one: {name} has one voice for each channel.", place, true);
            if (ins.Cutoff is not null || ins.Resonance is not null) losses.Add($"The filters of instruments: {name} has none.", place, true);
            if (ins.GlobalVolume != 128 || ins.RandomVolume != 0 || ins.RandomPan != 0 || ins.RandomCutoff != 0 || ins.RandomResonance != 0)
                losses.Add($"The volume and the chance of instruments: {name} has samples only.", place, true);
            if (ins.Plugin != 0 || ins.MidiChannel != 0) losses.Add($"Instruments that play a plugin or MIDI: {name} has samples only.", place, true);
            if (ins.Tuning is not null || ins.LockTempo != 0) losses.Add($"The tuning and the tempo lock of instruments: {name} does not have them.", place, true);
        }
    }

    // The patterns in the order in which the song first plays them, so that what a channel remembers is what it remembers then.
    private List<int> PatternsInOrder()
    {
        List<int> order = [];
        bool[] seen = new bool[module.Patterns.Length];
        foreach (TrackerSequence s in module.Sequences)
        {
            foreach (ushort o in s.Orders)
            {
                if (o >= seen.Length || seen[o]) continue;
                seen[o] = true;
                order.Add(o);
            }
        }

        for (int p = 0; p < seen.Length; p++)
        {
            if (!seen[p]) order.Add(p);
        }

        return order;
    }

    private TrackerPattern[] Patterns()
    {
        TrackerPattern[] made = [.. module.Patterns];
        foreach (int p in PatternsInOrder())
        {
            token.ThrowIfCancellationRequested();
            TrackerPattern old = module.Patterns[p];
            TrackerCell[] cells = new TrackerCell[old.Cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                if (old.Cells[i].Note == 0 && old.Cells[i].Instrument == 0 && old.Cells[i].VolumeCommand == VolumeCommand.None && old.Cells[i].Effect == TrackerEffect.None) continue;
                int c = i % old.Channels;
                cells[i] = Cell(old.Cells[i], c, new TrackerPlace(Pattern: p, Row: i / old.Channels, Channel: c + 1));
            }

            made[p] = old with { Cells = [.. cells] };
        }

        return made;
    }

    private bool KeepsMemory => module.Profile.Format is TrackerFormat.It or TrackerFormat.Mptm && to is TrackerFormat.It or TrackerFormat.Mptm;

    private TrackerCell Cell(TrackerCell cell, int channel, TrackerPlace place)
    {
        ChannelTrace trace = channels[channel];
        TrackerCell c = cell;
        if (!KeepsMemory && c.Effect != TrackerEffect.None) c = c with { Param = (ushort)memory.Fill(channel, c.Effect, c.Param) };
        c = Played(c, trace, place);
        int[] cues = trace.Sample > 0 && trace.Sample <= samples.Count ? [.. samples[trace.Sample - 1].Cues] : [];
        TrackerCell made = converter.Convert(c, place, trace.Rate, cues);
        Follow(cell, trace);
        return Panned(made, trace, place);
    }

    // The sample and the note that an instrument gives, where the target has no instruments, and the steps that a sample moves.
    private TrackerCell Played(TrackerCell cell, ChannelTrace trace, TrackerPlace place)
    {
        TrackerCell c = cell;
        if (TrackerNote.IsParameter(c.Note)) return c;
        bool isNote = TrackerNote.IsNote(c.Note);
        if (c.Instrument != 0) trace.Instrument = c.Instrument;
        if (isNote) trace.Note = c.Note;
        int sample = trace.Instrument, note = trace.Note;
        if (byInstrument)
        {
            sample = 0;
            if (trace.Instrument > 0 && trace.Instrument <= module.Instruments.Length)
            {
                TrackerInstrument ins = module.Instruments[trace.Instrument - 1];
                if (ins.Map.Length > 0)
                {
                    sample = ins.Map[note - 1].Sample;
                    note = ins.Map[note - 1].Note;
                }
            }
        }

        bool there = sample > 0 && sample <= module.Samples.Length;
        int shift = there ? shifts[sample - 1] : 0, before = trace.Sample;
        if (isNote || c.Instrument != 0) trace.Sample = there ? sample : 0;
        if (isNote) trace.Rate = there ? RateOf(module.Samples[sample - 1]) * Logs.Pow(2, (note - TrackerNote.Middle) / 12.0) : 8363;
        if (!bySample) return c;
        if (byInstrument && (c.Instrument != 0 || (isNote && sample != before)))
        {
            if (sample == 0 && isNote)
            {
                losses.Add("A key of an instrument without a sample plays nothing: it is written as a cut.", place, false);
                return c with { Note = TrackerNote.Cut, Instrument = 0 };
            }

            if (sample > 255)
            {
                losses.Refuse($"Sample {sample} has a number over 255, which a cell of {name} cannot hold.", place);
                sample = 0;
            }

            c = c with { Instrument = (byte)sample };
        }

        if (!isNote) return c;
        int written = note + shift;
        if (written == c.Note) return c;
        if (written >= TrackerNote.Min && written <= TrackerNote.Max) return c with { Note = (byte)written };
        losses.Add("Notes that a transposed sample or key takes outside the ten octaves are left out.", place, true);
        return c with { Note = TrackerNote.None, Instrument = 0 };
    }

    // What the source does with the pan of a channel.
    private void Follow(TrackerCell c, ChannelTrace trace)
    {
        int p = c.Param;
        TrackerFormat from = module.Profile.Format;
        if (c.Effect == TrackerEffect.Panning8) trace.Pan = from == TrackerFormat.S3m ? p <= 0x80 ? p * 2 : -1 : p >= 255 ? 256 : p;
        else if (c.Effect is TrackerEffect.ModExtended or TrackerEffect.S3mExtended && (p >> 4) == 8) trace.Pan = ((p & 15) * 256 + 8) / 15;
        else if (c.Effect == TrackerEffect.PanningSlide || (c.Effect == TrackerEffect.S3mExtended && p == 0x91)) trace.Pan = -1;
        if (c.VolumeCommand == VolumeCommand.Panning) trace.Pan = c.Volume * 4;
        else if (c.VolumeCommand is VolumeCommand.PanLeft or VolumeCommand.PanRight) trace.Pan = -1;
    }

    // A sample of an XM always sets the pan, and one of a MOD or S3M never does: the cells say what the source did.
    private TrackerCell Panned(TrackerCell c, ChannelTrace trace, TrackerPlace place)
    {
        if (c.Instrument == 0 || trace.Sample == 0 || trace.Sample > module.Samples.Length) return c;
        if (to is TrackerFormat.It or TrackerFormat.Mptm) return c;
        int? own = module.Samples[trace.Sample - 1].Pan;
        int? given = byInstrument && trace.Instrument <= module.Instruments.Length ? module.Instruments[trace.Instrument - 1].Pan : null;
        if (to == TrackerFormat.Xm)
        {
            if (own is not null || trace.Pan == 128 || trace.Pan < 0) return c;
            if (c.VolumeCommand == VolumeCommand.None) return c with { VolumeCommand = VolumeCommand.Panning, Volume = (ushort)(trace.Pan / 4) };
            if (c.Effect == TrackerEffect.None) return c with { Effect = TrackerEffect.Panning8, Param = (ushort)Math.Min(255, trace.Pan) };
            if (c.Effect == TrackerEffect.Panning8 || c.VolumeCommand == VolumeCommand.Panning) return c;
            losses.Add("The pan of a channel: in XM the sample sets it, and this cell has no place to say another.", place, true);
            return c;
        }

        int pan = own ?? given ?? -1;
        if (pan < 0 || pan == trace.Pan || c.VolumeCommand == VolumeCommand.Panning || c.Effect == TrackerEffect.Panning8) return c;
        trace.Pan = pan;
        if (c.Effect == TrackerEffect.None) return c with { Effect = TrackerEffect.Panning8, Param = (ushort)(to == TrackerFormat.S3m ? pan / 2 : Math.Min(255, pan)) };
        losses.Add($"The pan of a sample or an instrument: {name} does not have it, and this cell has no place for an effect.", place, true);
        return c;
    }

    private TrackerChannel Strip(TrackerChannel c, int index)
    {
        TrackerChannel made = c with { S3mType = 255 };
        if (to == TrackerFormat.S3m) made = made with { S3mType = (byte)(c.Muted ? index % 16 | 128 : index % 16) };
        return made;
    }

    private PitchLaw Pitch()
    {
        bool periods = module.Profile.Pitch is PitchLaw.AmigaPeriods or PitchLaw.St3Periods or PitchLaw.Ft2Amiga or PitchLaw.ItPeriods;
        return to switch
        {
            TrackerFormat.Mod => PitchLaw.AmigaPeriods,
            TrackerFormat.S3m => PitchLaw.St3Periods,
            TrackerFormat.Xm => periods ? PitchLaw.Ft2Amiga : PitchLaw.Ft2Linear,
            _ => periods ? PitchLaw.ItPeriods : module.Profile.Pitch == PitchLaw.HertzPeriods && to == TrackerFormat.Mptm ? PitchLaw.HertzPeriods : PitchLaw.ItLinear,
        };
    }

    private TrackerProfile Profile()
    {
        TrackerProfile old = module.Profile;
        bool it = to is TrackerFormat.It or TrackerFormat.Mptm;
        bool wasIt = old.Format is TrackerFormat.It or TrackerFormat.Mptm;
        return Profiles.Of(profileName)! with
        {
            Pitch = Pitch(),
            Tempo = old.Tempo,
            RowsPerBeat = old.RowsPerBeat,
            RowsPerMeasure = old.RowsPerMeasure,
            Swing = old.Swing,
            GlobalVolume = old.GlobalVolume,
            SamplePreAmp = old.SamplePreAmp,
            SynthPreAmp = old.SynthPreAmp,
            PanSeparation = old.PanSeparation,
            PitchWheelDepth = old.PitchWheelDepth,
            Stereo = old.Stereo,
            AmigaLimits = bySample && old.AmigaLimits,
            OldEffects = it && wasIt && old.OldEffects,
            CompatibleGxx = it && (!wasIt || old.CompatibleGxx),
            ExtendedFilterRange = old.ExtendedFilterRange,
            InstrumentMode = !bySample && (byInstrument || to == TrackerFormat.Xm),
        };
    }

    // What somebody set in this song and the other format plays in its own way. What comes with the old program itself is told as its rules.
    private void TellSettings()
    {
        TrackerProfile old = module.Profile, usual = Profiles.Of(old.Name)!, next = Profile();
        Setting(old.Mix != usual.Mix && old.Mix != next.Mix, "mix law");
        Setting(old.Resampling != usual.Resampling && old.Resampling != next.Resampling, "resampling");
        Setting(old.Ramp != usual.Ramp && old.Ramp != next.Ramp, "ramp of the volume");
        Setting(old.PlayZeroVolume != usual.PlayZeroVolume && old.PlayZeroVolume != next.PlayZeroVolume, "rule for silent notes");
        Setting(old.FastVolumeSlides && !next.FastVolumeSlides, "fast volume slides");
        Setting(old.OldEffects && !next.OldEffects, "old effects");
    }

    private void Setting(bool gone, string what)
    {
        if (gone) losses.Song($"The {what} of the song: {name} does not have it.", true);
    }

    // The rules of the old program that this module leans on and that the other one does not have.
    private void TellRules()
    {
        TrackerProfile next = Profiles.Of(profileName)!;
        List<string> gone = [];
        foreach (int q in RulesInUse.Of(module))
        {
            if (module.Profile.Quirks.Has(q) != next.Quirks.Has(q)) gone.Add(Quirk.Names[q]);
        }

        if (gone.Count == 0) return;
        string more = gone.Count > 8 ? $" and {gone.Count - 8} more" : "", some = gone[0];
        for (int i = 1; i < Math.Min(8, gone.Count); i++) some += ", " + gone[i];
        losses.Song($"The module is played by the rules of {profileName} and no longer by those of {module.Profile.Name}; it uses {some}{more}.", true);
    }
}
