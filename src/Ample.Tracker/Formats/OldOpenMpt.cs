// After OpenMPT soundlib/UpgradeModule.cpp and ModInstrument.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Puts right what older versions of OpenMPT and ModPlug Tracker did in their own way. A song from them was made while it sounded
/// like that, so the rules, the instruments and the cells are changed until it sounds the same with the rules of today. A version is a
/// number of four pairs of digits: 0x01170302 is 1.17.03.02.</summary>
internal static class OldOpenMpt
{
    // What a rule of IT needs at least, for files whose version is written but not their rules.
    private static readonly int[] ItSince =
    [
        Quirk.TempoClamp, 0x01170302, Quirk.PerChannelGlobalVolSlide, 0x01170302, Quirk.PanOverride, 0x01170302, Quirk.ItInstrWithoutNoteCut, 0x01170246,
        Quirk.ItVolColFinePortamento, 0x01170249, Quirk.ItArpeggio, 0x01170249, Quirk.ItOutOfRangeDelay, 0x01170249, Quirk.ItPortaMemoryShare, 0x01170249,
        Quirk.ItLoopTarget, 0x01170249, Quirk.ItFt2PatternLoop, 0x01170249, Quirk.ItPingpongKeep, 0x01170251, Quirk.ItEnvelopeReset, 0x01170251,
        Quirk.ItClearOldNoteAfterCut, 0x01170252, Quirk.ItWaves, 0x01170302, Quirk.ItTremor, 0x01170302, Quirk.ItRetrigger, 0x01170302,
        Quirk.ItMultisample, 0x01170302, Quirk.ItPortaTargetReached, 0x01170302, Quirk.ItPatternLoopBreak, 0x01170302, Quirk.ItOffset, 0x01170302,
        Quirk.ItSwing, 0x01180000, Quirk.ItNnaReset, 0x01180000, Quirk.ItCutStops, 0x01180001, Quirk.ItEnvelopePosition, 0x01180100,
        Quirk.ItPortaInstrument, 0x01190001, Quirk.ItPingpongMode, 0x01190021, Quirk.ItRealNote, 0x01190030, Quirk.ItHighOffsetNoRetrig, 0x01200014,
        Quirk.ItFilter, 0x01200035, Quirk.ItNoSurroundPan, 0x01200053, Quirk.ItRetrigShort, 0x01200054, Quirk.ItPortaNoNote, 0x01200056,
        Quirk.RowDelayWithNoteDelay, 0x01200076, Quirk.KeepOffOnPorta, 0x01200206, Quirk.ItVolColMemory, 0x01210116, Quirk.ItPortamentoSwapResetsPos, 0x01210125,
        Quirk.ItEmptyMap, 0x01210125, Quirk.ItFirstTickHandling, 0x01220709, Quirk.ItSampleAndHoldPanbrello, 0x01220719, Quirk.ItClearPortaTarget, 0x01230403,
        Quirk.ItPanbrelloHold, 0x01240106, Quirk.ItPanningReset, 0x01240106, Quirk.ItPatternLoopWithJumpsOld, 0x01250019,
    ];

    private static readonly int[] XmSince =
    [
        Quirk.TempoClamp, 0x01170302, Quirk.PerChannelGlobalVolSlide, 0x01170302, Quirk.PanOverride, 0x01170302, Quirk.ItFt2PatternLoop, 0x01170302,
        Quirk.Ft2Arpeggio, 0x01170302, Quirk.Ft2Retrigger, 0x01170302, Quirk.Ft2VolColVibrato, 0x01170302, Quirk.Ft2PortaNoNote, 0x01170302,
        Quirk.Ft2KeyOff, 0x01170302, Quirk.Ft2PanSlide, 0x01170302, Quirk.Ft2St3OffsetOutOfRange, 0x01170302, Quirk.Ft2RestrictXCommand, 0x01180000,
        Quirk.Ft2RetrigWithNoteDelay, 0x01180000, Quirk.Ft2SetPanPosition, 0x01180000, Quirk.Ft2PortaIgnoreInstr, 0x01180001, Quirk.Ft2VolColMemory, 0x01180100,
        Quirk.Ft2E60Restart, 0x01180201, Quirk.Ft2ProcessSilent, 0x01180201, Quirk.Ft2ReloadSampleSettings, 0x01200036, Quirk.Ft2PortaDelay, 0x01200040,
        Quirk.Ft2Transpose, 0x01200062, Quirk.Ft2PatternLoopWithJumps, 0x01200069, Quirk.Ft2KeepPortaTarget, 0x01200069, Quirk.Ft2EnvelopeEscape, 0x01200077,
        Quirk.Ft2Tremor, 0x01200111, Quirk.Ft2OutOfRangeDelay, 0x01200202, Quirk.Ft2Periods, 0x01220301, Quirk.Ft2PanWithDelayedNoteOff, 0x01220302,
        Quirk.Ft2VolColDelay, 0x01220719, Quirk.Ft2FinetunePrecision, 0x01220719,
    ];

    // Rules that came later: an older file never has them.
    private static readonly int[] ItLater =
    [
        Quirk.ItInstrWithOff, 0x01260001, Quirk.ItMultisampleNumber, 0x01270027, Quirk.ItOffInstrOldFx, 0x01280206, Quirk.ItDoNotOverrideChannelPan, 0x01290022,
        Quirk.ItPatternLoopWithJumps, 0x01290032, Quirk.ItDct, 0x01290057, Quirk.ItPitchPan, 0x01300053, Quirk.ItFilterResetPorta, 0x01300802,
        Quirk.ItInitialNoteMemory, 0x01310025, Quirk.ItNoSustainOnPorta, 0x01320013, Quirk.ItEmptyMapIgnoresCell, 0x01320013, Quirk.ItOffsetWithInstrNumber, 0x01320015,
        Quirk.ItDoublePortamentoSlides, 0x01320027, Quirk.ItCarryAfterOff, 0x01320040, Quirk.ItNoteCutWithPorta, 0x01320102, Quirk.ItVolColNoSlidePropagation, 0x01320203,
        Quirk.ItStoppedFilterEnvAtStart, 0x01320304, Quirk.ItCarryCompatGxx, 0x01321002,
    ];

    private static readonly int[] XmLater =
    [
        Quirk.Ft2NoteOffFlags, 0x01270027, Quirk.RowDelayWithNoteDelay, 0x01270037, Quirk.Ft2ModTremoloRampWaveform, 0x01270037, Quirk.Ft2PortaMemory, 0x01270037,
        Quirk.Ft2PanSustainRelease, 0x01280009, Quirk.Ft2NoteDelayWithoutInstr, 0x01280044, Quirk.KeepOffOnPorta, 0x01290034, Quirk.Ft2PortaDirection, 0x01300040,
        Quirk.Ft2AutovibratoAbort, 0x01320029, Quirk.Ft2OffsetMemoryRequiresNote, 0x01320043,
    ];

    private static readonly int[] S3mLater =
    [
        Quirk.St3NoMutedChannels, 0x01180000, Quirk.St3EffectMemory, 0x01200000, Quirk.RowDelayWithNoteDelay, 0x01200000, Quirk.St3PortaSample, 0x01220000,
        Quirk.St3VibratoMemory, 0x01260000, Quirk.ItPanbrelloHold, 0x01260000, Quirk.St3PortaAfterArpeggio, 0x01270000, Quirk.St3OffsetNoInstr, 0x01280000,
        Quirk.St3RetrigAfterNoteCut, 0x01290000, Quirk.Ft2St3OffsetOutOfRange, 0x01290000, Quirk.ApplyUpperPeriodLimit, 0x01300045, Quirk.St3TonePortaWithAdlibNote, 0x01310013,
    ];

    /// <summary>The number of a version in words, such as 1.30.06.01; what is no number counts as 0.</summary>
    internal static int Parse(string text)
    {
        int version = 0, part = 0, place = 24;
        for (int i = 0; i < text.Length && place >= 0; i++)
        {
            char c = text[i];
            if (c == '.')
            {
                version |= (part & 255) << place;
                place -= 8;
                part = 0;
                continue;
            }

            int digit = c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
            if (digit < 0) break;
            part = ((part << 4) | digit) & 0xFFFF;
        }

        return place >= 0 ? version | ((part & 255) << place) : version;
    }

    /// <summary>The version that the head of an IT file tells; 0 when the file is of another program, or an MPTM file, whose version stands
    /// at its end. For 0x0217 the answer is the newest of those that write that number.</summary>
    internal static int OfIt(Bytes b)
    {
        int made = b.U16(0x28), needs = b.U16(0x2A), special = b.U16(0x2E);
        if (b.Is(0, "tpm.") || (made >= 0x0889 && made <= 0x0FFF)) return 0;
        if (made >> 12 == 5)
        {
            int version = (made & 0xFFF) << 16;
            return !b.Is(0x3C, "OMPT") && version >= 0x01290000 ? version | b.U16(0x3C) : version;
        }

        if (made == 0x0888 || needs == 0x0888) return 0x01170000;
        if (!b.All(0x3C, 4, 0)) return 0;
        if (made == 0x0214 && needs == 0x0202) return 0x01090000;
        if (made == 0x0300 && needs == 0x0300 && b.U16(0x20) == 256 && b.U8(0x34) == 128 && b.U8(0x35) == 0) return 0x01170220;
        if (needs != 0x0200) return 0;
        if (made == 0x0217) return 0x01170000;
        if (b.U16(0x1E) != 0) return 0;
        long tables = 0xC0 + b.U16(0x20), samples = tables + b.U16(0x22) * 4L, patterns = samples + b.U16(0x24) * 4L;
        if (made == 0x0202)
        {
            // the patterns stand before the samples
            bool both = b.U16(0x24) > 0 && b.U16(0x26) > 0;
            return both && b.U32(patterns) != 0 && b.U32(patterns) < b.U32(samples) ? 0x010000A0 : 0;
        }

        if (made != 0x0214 || IsSpc(b)) return 0;
        if ((special & 6) == 0) return 0x010000A5;
        return b.U16(0x22) >= 2 && b.U32(tables + 4) - b.U32(tables) == 557 ? 0x010000B2 : 0x010000B1;
    }

    // The files that OpenSPC makes of the music of a console have the same numbers.
    private static bool IsSpc(Bytes b) => b.U16(0x2C) == 9 && b.U16(0x2E) == 0 && b.U16(0x22) == 0 && b.U16(0x26) + 1 == b.U16(0x20) && b.U8(0x30) == 128
        && b.U8(0x31) == 100 && b.U8(0x32) == 1 && b.U8(0x34) == 128 && b.U8(0x35) == 0 && b.U16(0x36) == 0 && b.U32(0x38) == 0;

    /// <summary>Whether an IT file was meant for ModPlug and OpenMPT itself, with none of the rules of Impulse Tracker.</summary>
    internal static bool IsOwnIt(Bytes b, int version) => version >= 0x01090000 && (b.U16(0x28) >> 12 != 5 || b.Is(0x3C, "OMPT"));

    /// <summary>The version that the head of an S3M file tells; 0 when the file is of another program.</summary>
    internal static int OfS3m(Bytes b)
    {
        int made = b.U16(0x28), orders = b.U16(0x20);
        if (made >> 12 == 5)
        {
            // NESMusa, Graoumf Tracker and Liquid Tracker have numbers of this kind too
            if (made >> 8 == 0x57 || made == 0x5447 || IsLiquid(b)) return 0;
            int version = (made & 0xFFF) << 16;
            return version >= 0x01290000 ? version | b.U16(0x36) : version;
        }

        if (!LikeModPlug(b) || (orders & 15) != 0) return 0;
        return b.U8(0x33) >= 128 ? 0x01160000 : 0x010000A0;
    }

    /// <summary>Whether an S3M file is of Liquid Tracker.</summary>
    internal static bool IsLiquid(Bytes b) => b.U16(0x28) >> 12 == 5 && b.U16(0x36) == 0 && b.U8(0x34) == 16 && b.U8(0x41) != 1;

    /// <summary>Whether an S3M file says ScreamTracker 3.20 and is by ModPlug or by an early Schism Tracker.</summary>
    internal static bool LikeModPlug(Bytes b)
    {
        int orders = b.U16(0x20), samples = b.U16(0x22);
        if (b.U16(0x28) != 0x1320 || b.U16(0x3E) != 0 || (orders & 1) != 0 || b.U8(0x34) != 0 || (b.U16(0x26) & ~0x50) != 0 || b.U8(0x35) != 0xFC) return false;
        return samples > 0 && b.U16(0x24) > 0 && b.U16(0x60 + orders + samples * 2L) > b.U16(0x60 + orders);
    }

    /// <summary>The program of a version in words.</summary>
    internal static string NameOf(int version) => version >= 0x01170000 ? OpenMptExtensions.VersionOf(version)
        : version >= 0x01010000 ? "ModPlug Tracker 1.09 to 1.16" : "a first version of ModPlug Tracker";

    /// <summary>Puts a song right for the version that saved it; 0 is a song of another program and stays as it is.</summary>
    /// <param name="r">What is read, for the notes about it.</param>
    /// <param name="d">The song, complete.</param>
    internal static void Upgrade(ReadContext r, ModuleDraft d)
    {
        int v = d.Version;
        if (v == 0 || r.Dialect == "AMPLE") return;
        if (v < 0x01170246 && v != 0x01170000) On(d, Quirk.Reserved, false);
        bool xm = d.Profile.Format == TrackerFormat.Xm, s3m = d.Profile.Format == TrackerFormat.S3m, it = !xm && !s3m;
        bool compatible = d.Profile.Quirks.Has(Quirk.Reserved);
        int changed = Instruments(d, v, it, xm, compatible);
        if (it && v < 0x01200000 && (v < 0x01170302 || !compatible)) changed += Sweeps(d);
        if (v < 0x01200000) d.Macros = Macros(d.Macros);
        if (xm && v >= 0x01220719 && v < 0x01230104 && d.Profile.Mix == MixLaw.Compatible) d.Profile = d.Profile with { Mix = MixLaw.CompatibleFt2 };
        if (v < 0x01300054 && HasPingPong(d)) On(d, Quirk.ImprecisePingPongLoops, true);
        changed += Cells(d, v, it, xm, compatible);
        Rules(d, v, it, xm, compatible);
        Fm(d, v, s3m);
        Plugins(d, v);
        if (changed == 0) return;
        string what = changed == 1 ? "one instrument, sample or cell was" : $"{Foundations.Num.Text(changed)} instruments, samples and cells were";
        r.Issues.Note("AMP7049", $"{Begin(NameOf(v))} saved this song and played some things in its own way: {what} changed to sound as they did there.", TrackerPlace.None);
    }

    private static string Begin(string name) => string.Concat(name.Substring(0, 1).ToUpperInvariant(), name.AsSpan(1));

    private static void On(ModuleDraft d, int quirk, bool on) => d.Profile = Profiles.With(d.Profile, quirk, on);

    // ---- Instruments and samples ----

    private static int Instruments(ModuleDraft d, int v, bool it, bool xm, bool compatible)
    {
        int count = d.Instruments.Count, changed = 0;
        List<TrackerInstrument> before = [.. d.Instruments];
        bool own = compatible && it, noPanSwing = v < 0x01220312 && v != 0x01220000 && it;
        if (v < 0x01200000) Before120(d, v, own);
        noPanSwing = noPanSwing && (d.Profile.Quirks.Has(Quirk.Reserved) || d.Profile.Quirks.Has(Quirk.MptOldSwingBehaviour));
        bool midi = false, release = false, handling = false, channel = false;
        for (int i = 0; i < count; i++)
        {
            TrackerInstrument ins = d.Instruments[i];
            if (v < 0x01200210 && v != 0x01200000 && (it || xm) && ins.MidiChannel != 0)
            {
                ins = ins with { PitchWheelDepth = 13 };
                midi = true;
            }

            if (noPanSwing && ins.PanEnvelope.On) ins = ins with { RandomPan = 0 };
            if (v < 0x01250007 && v != 0x01250000 && ins.RandomVolume != 0 && ins.MidiChannel != 0 && !HasSample(ins)) ins = ins with { RandomVolume = 0 };
            if (v < 0x01260000)
            {
                ins = ins with { PitchPanSeparation = Half(ins.PitchPanSeparation) };
                if (!own || v < 0x01180000) ins = ins with { RandomPan = (ins.RandomPan + 3) / 4 };
                if (ins.Plugin == 0 && ins.MidiChannel != 0 && v >= 0x01170000) channel = true;
            }

            release |= ins.VolumeEnvelope.ReleaseNode is not null;
            handling |= ins.VolumeStyle is PluginVolume.MidiVolume or PluginVolume.DryWet;
            d.Instruments[i] = ins;
            if (ins != before[i]) changed++;
        }

        if (midi) On(d, Quirk.OldMidiPitchBends, true);
        if (channel) On(d, Quirk.MidiNotesFromChannelPlugin, true);
        if (release && v < 0x01280012) On(d, Quirk.LegacyReleaseNode, true);
        if (handling && v < 0x01280304) On(d, Quirk.MidiVolumeOnNoteOffBug, true);
        return changed;
    }

    // Up to the first instrument with random values: from there on OpenMPT leaves the others of such a file alone.
    private static void Before120(ModuleDraft d, int v, bool own)
    {
        for (int i = 0; i < d.Instruments.Count; i++)
        {
            TrackerInstrument ins = d.Instruments[i];
            ins = ins with { RandomVolume = Math.Min(ins.RandomVolume * 100 / 64, 100) };
            if (!own || v < 0x01180000) ins = ins with { PitchPanSeparation = Half(ins.PitchPanSeparation) };
            if (!own || v < 0x01170302) ins = ins with { PitchEnvelope = Shorter(ins.PitchEnvelope, d.Profile.Format == TrackerFormat.Mptm) };
            d.Instruments[i] = ins;
            if (v >= 0x01170000 && v < 0x01170250 && ins.Plugin != 0 && ins.MidiChannel != 0) On(d, Quirk.MidiCcBugEmulation, true);
            if (v < 0x01170250 && (ins.RandomVolume | ins.RandomPan | ins.RandomCutoff | ins.RandomResonance) != 0)
            {
                On(d, Quirk.MptOldSwingBehaviour, true);
                return;
            }
        }
    }

    private static int Half(int value) => (value + (value >= 0 ? 1 : -1)) / 2;

    private static bool HasSample(TrackerInstrument ins)
    {
        foreach (NoteMapEntry e in ins.Map)
        {
            if (e.Sample != 0) return true;
        }

        return false;
    }

    // The loop of a pitch envelope was a tick shorter, as in XM: a point right before its end does the same.
    private static TrackerEnvelope Shorter(TrackerEnvelope e, bool keepsNode)
    {
        TrackerEnvelope made = keepsNode ? e : e with { ReleaseNode = null };
        if (made.Points.Length == 0) return made;
        if (made.Sustain is not null && made.Loop is not null && made.Sustain.Value.Start > made.Loop.Value.End) made = made with { Sustain = null };
        if (made.Loop is null)
        {
            int last = made.Points.Length - 1;
            return made.Sustain is null ? made with { Sustain = new EnvelopeRange(last, last) } : made;
        }

        int start = made.Loop.Value.Start, end = made.Loop.Value.End;
        if (end <= start || end >= made.Points.Length) return made;
        EnvelopePoint to = made.Points[end], from = made.Points[end - 1];
        int tick = to.Tick - 1;
        if (tick <= from.Tick) return made with { Loop = new EnvelopeRange(start, end - 1) };
        List<EnvelopePoint> points = [.. made.Points];
        points.Insert(end, new EnvelopePoint(tick, Between(from, to, tick)));
        return made with { Points = [.. points] };
    }

    // The value between two points of a pitch envelope, worked out in the whole numbers of OpenMPT: 0 to 64 in steps of 1/65,536.
    private static int Between(EnvelopePoint from, EnvelopePoint to, int tick)
    {
        int first = (from.Value + 32) * 65536 / 64, last = (to.Value + 32) * 65536 / 64;
        int value = first + (int)((long)(tick - from.Tick) * (last - first) / (to.Tick - from.Tick));
        return (Math.Clamp(value, 0, 65536) * 64 + 32768) / 65536 - 32;
    }

    // A sweep of 0 was the full vibrato at once, and is none at all today.
    private static int Sweeps(ModuleDraft d)
    {
        int changed = 0;
        for (int i = 0; i < d.Samples.Count; i++)
        {
            AutoVibrato a = d.Samples[i].Vibrato;
            if (a.Sweep != 0 || (a.Depth == 0 && a.Speed == 0)) continue;
            d.Samples[i] = d.Samples[i] with { Vibrato = a with { Sweep = 255 } };
            changed++;
        }

        return changed;
    }

    private static bool HasPingPong(ModuleDraft d)
    {
        foreach (TrackerSample s in d.Samples)
        {
            if (s.Frames == 0) continue;
            if (s.Loop is not null && s.Loop.Value.Kind == LoopKind.PingPong) return true;
            if (s.Sustain is not null && s.Sustain.Value.Kind == LoopKind.PingPong) return true;
        }

        return false;
    }

    // ---- Macros ----

    private static TrackerMidiMacros Macros(TrackerMidiMacros m)
    {
        List<string> chosen = [], own = [];
        foreach (string text in m.Parametered) chosen.Add(Macro(text));
        foreach (string text in m.Fixed) own.Add(Macro(text));
        return new TrackerMidiMacros(m.Global, [.. chosen], [.. own]);
    }

    // The letters a to f were digits, K was the channel, and X and Y stood for the parameter.
    private static string Macro(string text)
    {
        string made = "";
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            int digit = "abcdef".IndexOf(c, StringComparison.Ordinal);
            made += digit >= 0 ? "ABCDEF"[digit] : c is 'K' or 'k' ? 'c' : c is 'X' or 'x' or 'Y' or 'y' ? 'z' : c;
        }

        return made;
    }

    // ---- Cells ----

    private static int Cells(ModuleDraft d, int v, bool it, bool xm, bool compatible)
    {
        int changed = 0, instruments = d.Profile.InstrumentMode || !it ? d.Instruments.Count : 0;
        bool tremor = d.Profile.Quirks.Has(Quirk.ItTremor) && !d.Profile.OldEffects;
        for (int n = 0; n < d.Patterns.Count; n++)
        {
            TrackerPattern p = d.Patterns[n];
            TrackerCell[] cells = [.. p.Cells];
            for (int i = 0; i < cells.Length; i++)
            {
                if (TrackerNote.IsParameter(cells[i].Note)) continue;
                TrackerCell c = cells[i];
                if (it) c = CellOfIt(c, v, compatible, instruments, tremor);
                else if (xm) c = CellOfXm(c, v, compatible);
                else if (v < 0x01190000 && c.Effect == TrackerEffect.GlobalVolume && c.Param > 64) c = c with { Param = 64 };
                if (v < 0x01200000) Delays(cells, i - i % p.Channels, i, c, compatible && xm && v >= 0x01180000);
                cells[i] = Combined(c, v, d.Profile.Format);
            }

            int found = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != p.Cells[i]) found++;
            }

            if (found > 0) d.Patterns[n] = p with { Cells = [.. cells] };
            changed += found;
        }

        return changed;
    }

    private static TrackerCell CellOfIt(TrackerCell c, int v, bool compatible, int instruments, bool tremor)
    {
        // the vibrato of the volume column was a speed, and IT has only one for the depth
        if (v <= 0x01170254 && c.VolumeCommand == VolumeCommand.VibratoDepth && c.Volume > 0)
        {
            bool vibrato = c.Effect is TrackerEffect.Vibrato or TrackerEffect.FineVibrato && c.Param < 16;
            if (c.Effect == TrackerEffect.None) c = c with { Effect = TrackerEffect.Vibrato, Param = (ushort)(c.Volume * 16) };
            else if (vibrato) c = c with { Param = (ushort)(c.Param | (c.Volume * 16)) };
            c = c with { VolumeCommand = VolumeCommand.None, Volume = 0 };
        }

        bool plain = !compatible && v < 0x01200000;
        if (v < 0x01170302 || plain)
        {
            if (c.Effect == TrackerEffect.GlobalVolume && c.Param > 128) c = c with { Param = 128 };
            else if (c.Effect == TrackerEffect.S3mExtended && c.Param == 0xC0) c = c with { Note = TrackerNote.Cut, Effect = TrackerEffect.None, Param = 0 };
            else if (c.Effect == TrackerEffect.S3mExtended && c.Param == 0xD0) c = c with { Effect = TrackerEffect.None, Param = 0 };
        }

        // a slide with two halves did something, where IT ignores it
        bool slide = c.Effect is TrackerEffect.VolumeSlide or TrackerEffect.VibratoVolumeSlide or TrackerEffect.TonePortamentoVolumeSlide or TrackerEffect.PanningSlide;
        bool wide = v < 0x01200000 && c.Effect is TrackerEffect.GlobalVolumeSlide or TrackerEffect.ChannelVolumeSlide;
        int low = c.Param & 15, high = c.Param & 0xF0;
        if (((slide && (v < 0x01180000 || plain)) || (v < 0x01200000 && wide)) && low != 0 && low != 15 && high != 0 && high != 0xF0)
        {
            c = c with { Param = (ushort)(c.Effect == TrackerEffect.GlobalVolumeSlide ? high : low) };
        }

        // an instrument that is not there stopped the sample
        if (v < 0x01220104 && v != 0x01220000 && instruments > 0 && c.Instrument > instruments && !compatible) c = c with { VolumeCommand = VolumeCommand.Volume, Volume = 0 };
        if (c.Effect == TrackerEffect.Tremor && c.Param == 0x11 && v < 0x01291202 && tremor) c = c with { Param = 0 };
        return c;
    }

    private static TrackerCell CellOfXm(TrackerCell c, int v, bool compatible)
    {
        if (((v >= 0x01170302 && compatible) || v >= 0x01200000) && v < 0x01240202 && c.Effect == TrackerEffect.GlobalVolume && c.Param > 64)
        {
            c = c with { Effect = TrackerEffect.None, Param = 0 };
        }

        bool glide = c.VolumeCommand == VolumeCommand.TonePortamento;
        if ((v < 0x01190000 || (!compatible && v < 0x01200000)) && c.Effect == TrackerEffect.Offset && glide) c = c with { Effect = TrackerEffect.None, Param = 0 };
        if (v < 0x01200110 && glide && c.Effect == TrackerEffect.TonePortamento && (c.Volume != 0 || compatible) && c.Param != 0)
        {
            c = c with { VolumeCommand = VolumeCommand.None, Volume = 0, Param = (ushort)Math.Min(c.Param + c.Volume * 16, 255) };
        }

        return v < 0x01220709 && c.Effect == TrackerEffect.Speed && c.Param == 0 ? c with { Effect = TrackerEffect.None } : c;
    }

    // Of more delays of a pattern in one row only the last one counted: the ones to the left of it go out.
    private static void Delays(TrackerCell[] cells, int from, int to, TrackerCell c, bool ignoresX)
    {
        int kind = c.Param & 0xF0;
        if ((c.Effect == TrackerEffect.S3mExtended || (c.Effect == TrackerEffect.ExtraFinePortamento && !ignoresX)) && kind == 0x60)
        {
            for (int i = from; i < to; i++)
            {
                if (cells[i].Effect is TrackerEffect.S3mExtended or TrackerEffect.ExtraFinePortamento && (cells[i].Param & 0xF0) == 0x60) cells[i] = Without(cells[i]);
            }
        }

        if (c.Effect != TrackerEffect.S3mExtended || kind != 0xE0) return;
        for (int i = from; i < to; i++)
        {
            if (cells[i].Effect == TrackerEffect.S3mExtended && (cells[i].Param & 0xF0) == 0xE0) cells[i] = Without(cells[i]);
        }
    }

    private static TrackerCell Without(TrackerCell c) => c with { Effect = TrackerEffect.None, Param = 0 };

    // Commands in both columns that work together today.
    private static TrackerCell Combined(TrackerCell c, int v, TrackerFormat format)
    {
        if (c.VolumeCommand == VolumeCommand.VibratoDepth && v < 0x01270037 && v != 0x01270000)
        {
            bool vibrato = c.Effect is TrackerEffect.Vibrato or TrackerEffect.FineVibrato;
            if (c.Effect == TrackerEffect.VibratoVolumeSlide && c.Volume > 0)
            {
                c = c with { Effect = TrackerEffect.VolumeSlide };
            }
            else if (vibrato && (c.Param & 15) == 0)
            {
                c = c with { Effect = TrackerEffect.Vibrato, Param = (ushort)(c.Param | (c.Volume & 15)), VolumeCommand = VolumeCommand.None, Volume = 0 };
            }
            else if (vibrato || c.Effect == TrackerEffect.VibratoVolumeSlide)
            {
                c = c with { VolumeCommand = VolumeCommand.None, Volume = 0 };
            }
        }

        // OpenMPT once wrote its cue points into the volume column of IT files
        if (format == TrackerFormat.It && c.VolumeCommand == VolumeCommand.Raw && c.Volume >= 223 && c.Volume <= 232 && c.Effect == TrackerEffect.None)
        {
            return c with { Effect = TrackerEffect.Offset, Param = (ushort)((c.Volume - 223) * 8), VolumeCommand = VolumeCommand.None, Volume = 0 };
        }

        if (c.VolumeCommand != VolumeCommand.Cue || c.Effect != TrackerEffect.Offset || v >= 0x01300014) return c;
        return c.Param != 0 || c.Volume == 0 ? c with { VolumeCommand = VolumeCommand.None, Volume = 0 } : Without(c);
    }

    // ---- Rules ----

    private static void Rules(ModuleDraft d, int v, bool it, bool xm, bool compatible)
    {
        if (compatible && it && v < 0x01260000)
        {
            for (int i = 0; i < ItSince.Length; i += 2) On(d, ItSince[i], v >= ItSince[i + 1] || v == (ItSince[i + 1] & 0x7FFF0000));
        }
        else if (compatible && xm && v < 0x01260000)
        {
            for (int i = 0; i < XmSince.Length; i += 2) On(d, XmSince[i], v >= XmSince[i + 1]);
        }

        int[] later = it ? ItLater : xm ? XmLater : S3mLater;
        for (int i = 0; i < later.Length; i += 2)
        {
            // an IT file for other programs says 1.32 and no more: that counts as all of 1.32
            if (v < later[i + 1] && (!it || v != (later[i + 1] & 0x7FFF0000))) On(d, later[i], false);
        }

        if (xm && v < 0x01190000) On(d, Quirk.Ft2NoteDelayWithoutInstr, true);
        if (v >= 0x01270027 && v < 0x01270049)
        {
            // for a while five rules had the numbers of five others
            for (int i = 0; i < 5; i++)
            {
                On(d, Quirk.Ft2NoteOffFlags + i, d.Profile.Quirks.Has(Quirk.St3NoMutedChannels + i));
                On(d, Quirk.St3NoMutedChannels + i, false);
            }
        }

        if (v < 0x01170000) On(d, Quirk.TempoClamp, true);
        else if (v <= 0x01200103 && v != 0x01200000) On(d, Quirk.SlidesAtSpeed1, true);
        if (d.Profile.Pitch is PitchLaw.ItLinear or PitchLaw.Ft2Linear)
        {
            if (v < 0x01240000) On(d, Quirk.PeriodsAreHertz, false);
            else if (v < 0x01260000 && it) On(d, Quirk.PeriodsAreHertz, true);
        }
        else if (v < 0x01300036 && v != 0x01300000)
        {
            On(d, Quirk.PeriodsAreHertz, false);
        }

        if (!d.Profile.Quirks.Has(Quirk.ItEnvelopePosition) || v < 0x01230102 || v >= 0x01280043) return;
        foreach (TrackerInstrument ins in d.Instruments)
        {
            TrackerEnvelope e = ins.VolumeEnvelope;
            if (e.ReleaseNode is null || e.Sustain is null || e.ReleaseNode.Value <= e.Sustain.Value.End) continue;
            On(d, Quirk.ReleaseNodePastSustainBug, true);
            return;
        }
    }

    private static void Fm(ModuleDraft d, int v, bool s3m)
    {
        bool any = false;
        foreach (TrackerSample s in d.Samples) any |= s.Opl is not null;
        if (!any || (!s3m && d.Profile.Format != TrackerFormat.Mptm)) return;
        if (!s3m && d.Instruments.Count > 0 && v >= 0x01280020 && v <= 0x01290055) On(d, Quirk.OplNoResetAtEnvelopeEnd, true);
        if (v <= 0x01300034 && v != 0x01300000) On(d, Quirk.OplOffOnNote, false);
        if (!s3m) On(d, Quirk.OplRealRetrig, false);
        else if (v < 0x01290000) On(d, Quirk.OplRealRetrig, true);
    }

    private static void Plugins(ModuleDraft d, int v)
    {
        if (d.Plugins.Count > 0 && v < 0x01310009) On(d, Quirk.PluginIgnoreTonePortamento, true);
        if (d.Plugins.Count > 0 && v < 0x01300054)
        {
            foreach (TrackerInstrument ins in d.Instruments)
            {
                if (ins.MidiProgram == 1 || ins.MidiBank == 1) On(d, Quirk.PluginDefaultProgramAndBank1, true);
            }
        }

        for (int i = 0; i < d.Plugins.Count; i++)
        {
            TrackerPlugin p = d.Plugins[i];
            if (p.Magic == TrackerPlugin.Vst2 && v >= 0x01170000 && v < 0x01320030) On(d, Quirk.LegacyPpqPos, true);
            if (p.Magic == TrackerPlugin.Vst2 && v < 0x01320011) On(d, Quirk.PluginInstrumentMix, true);
            if (p.Magic == TrackerPlugin.Vst2 && v < 0x01320038) On(d, Quirk.LegacyPluginNnaBehaviour, true);

            if (v < 0x01270000 || v >= 0x01300600 || p.Magic != TrackerPlugin.Dmo) continue;

            // the flanger was a chorus with other delays; the name of its library says so to the effect
            if (p.Id == 0xEFCA3D92 && p.Data.Length == 32 && v >= 0x01270042 && v < 0x01300046) d.Plugins[i] = p with { Library = TrackerPlugin.OldFlanger };

            // the delays of the echo were a millisecond longer
            if (p.Id != 0xEF3E932C || p.Data.Length != 24) continue;
            ByteWriter w = new ByteWriter();
            Bytes b = new Bytes(p.Data.ToArray(), p.Data.Length);
            w.Put(b.Take(0, 12));
            for (int at = 12; at < 20; at += 4) w.F32(LessDelay(b.F32(at)));
            w.Put(b.Take(20, 4));
            d.Plugins[i] = p with { Data = w.ToArray() };
        }
    }

    private static double LessDelay(double delay) => double.IsNaN(delay) ? 0 : Math.Clamp((float)((float)((float)((float)delay * 2000.0) - 1.0) / 1999.0), 0.0, 1.0);
}
