// After OpenMPT soundlib/Sndfile.cpp and the loaders (BSD-3-Clause, see LICENSES/OpenMPT.txt).

namespace Ample.Tracker;

/// <summary>The programs that a module can have been made with, and how each of them plays.</summary>
internal static class Profiles
{
    private static readonly string[] AllNames =
    [
        "protracker-2.3", "protracker-vblank", "soundtracker-15", "startrekker", "mod-pc", "scream-tracker-3-sb", "scream-tracker-3-gus", "s3m-openmpt",
        "fasttracker-2.09", "milkytracker", "xm-openmpt", "impulse-tracker-2.14", "schism", "it-openmpt", "openmpt", "openmpt-legacy",
    ];

    private static readonly int[] It =
    [
        Quirk.Reserved, Quirk.PeriodsAreHertz, Quirk.TempoClamp, Quirk.PerChannelGlobalVolSlide, Quirk.PanOverride, Quirk.ItInstrWithoutNoteCut,
        Quirk.ItVolColFinePortamento, Quirk.ItArpeggio, Quirk.ItOutOfRangeDelay, Quirk.ItPortaMemoryShare, Quirk.ItLoopTarget, Quirk.ItFt2PatternLoop,
        Quirk.ItPingpongKeep, Quirk.ItEnvelopeReset, Quirk.ItClearOldNoteAfterCut, Quirk.ItWaves, Quirk.ItTremor, Quirk.ItRetrigger, Quirk.ItMultisample,
        Quirk.ItPortaTargetReached, Quirk.ItPatternLoopBreak, Quirk.ItOffset, Quirk.ItSwing, Quirk.ItNnaReset, Quirk.ItCutStops, Quirk.ItEnvelopePosition,
        Quirk.ItPortaInstrument, Quirk.ItPingpongMode, Quirk.ItRealNote, Quirk.ItHighOffsetNoRetrig, Quirk.ItFilter, Quirk.ItNoSurroundPan, Quirk.ItRetrigShort,
        Quirk.ItPortaNoNote, Quirk.KeepOffOnPorta, Quirk.ItVolColMemory, Quirk.ItPortamentoSwapResetsPos, Quirk.ItEmptyMap, Quirk.ItFirstTickHandling,
        Quirk.ItSampleAndHoldPanbrello, Quirk.ItClearPortaTarget, Quirk.ItPanbrelloHold, Quirk.ItPanningReset, Quirk.ItPatternLoopWithJumps, Quirk.ItInstrWithOff,
        Quirk.ItMultisampleNumber, Quirk.RowDelayWithNoteDelay, Quirk.ItOffInstrOldFx, Quirk.ItDoNotOverrideChannelPan, Quirk.ItDct, Quirk.ItPitchPan,
        Quirk.ItFilterResetPorta, Quirk.ItInitialNoteMemory, Quirk.ItNoSustainOnPorta, Quirk.ItEmptyMapIgnoresCell, Quirk.ItOffsetWithInstrNumber,
        Quirk.ItDoublePortamentoSlides, Quirk.ItCarryAfterOff, Quirk.ItNoteCutWithPorta, Quirk.ItVolColNoSlidePropagation, Quirk.ItStoppedFilterEnvAtStart,
        Quirk.ItCarryCompatGxx,
    ];

    private static readonly int[] Mptm =
    [
        Quirk.PeriodsAreHertz, Quirk.PerChannelGlobalVolSlide, Quirk.PanOverride, Quirk.ItArpeggio, Quirk.ItPortaMemoryShare, Quirk.ItLoopTarget,
        Quirk.ItFt2PatternLoop, Quirk.ItPingpongKeep, Quirk.ItClearOldNoteAfterCut, Quirk.ItWaves, Quirk.ItMultisample, Quirk.ItPortaTargetReached,
        Quirk.ItPatternLoopBreak, Quirk.ItSwing, Quirk.ItCutStops, Quirk.ItEnvelopePosition, Quirk.ItPingpongMode, Quirk.ItRealNote, Quirk.ItPortaNoNote,
        Quirk.ItVolColMemory, Quirk.ItFirstTickHandling, Quirk.ItClearPortaTarget, Quirk.ItSampleAndHoldPanbrello, Quirk.ItPanbrelloHold, Quirk.ItPanningReset,
        Quirk.ItInstrWithOff, Quirk.OplFlexibleNoteOff, Quirk.ItDoNotOverrideChannelPan, Quirk.ItDct, Quirk.OplNna, Quirk.ItPitchPan,
    ];

    private static readonly int[] Xm =
    [
        Quirk.Reserved, Quirk.TempoClamp, Quirk.PerChannelGlobalVolSlide, Quirk.PanOverride, Quirk.ItFt2PatternLoop, Quirk.KeepOffOnPorta, Quirk.Ft2Arpeggio,
        Quirk.Ft2Retrigger, Quirk.Ft2VolColVibrato, Quirk.Ft2PortaNoNote, Quirk.Ft2KeyOff, Quirk.Ft2PanSlide, Quirk.Ft2St3OffsetOutOfRange,
        Quirk.Ft2RestrictXCommand, Quirk.Ft2RetrigWithNoteDelay, Quirk.Ft2SetPanPosition, Quirk.Ft2PortaIgnoreInstr, Quirk.Ft2VolColMemory, Quirk.Ft2E60Restart,
        Quirk.Ft2ProcessSilent, Quirk.Ft2ReloadSampleSettings, Quirk.Ft2PortaDelay, Quirk.Ft2Transpose, Quirk.Ft2PatternLoopWithJumps, Quirk.Ft2KeepPortaTarget,
        Quirk.Ft2EnvelopeEscape, Quirk.Ft2Tremor, Quirk.Ft2OutOfRangeDelay, Quirk.Ft2Periods, Quirk.Ft2PanWithDelayedNoteOff, Quirk.Ft2VolColDelay,
        Quirk.Ft2FinetunePrecision, Quirk.Ft2NoteOffFlags, Quirk.RowDelayWithNoteDelay, Quirk.Ft2ModTremoloRampWaveform, Quirk.Ft2PortaMemory,
        Quirk.Ft2PanSustainRelease, Quirk.Ft2NoteDelayWithoutInstr, Quirk.Ft2PortaDirection, Quirk.Ft2AutovibratoAbort, Quirk.Ft2OffsetMemoryRequiresNote,
    ];

    private static readonly int[] S3m =
    [
        Quirk.Reserved, Quirk.TempoClamp, Quirk.PanOverride, Quirk.ItPanbrelloHold, Quirk.Ft2St3OffsetOutOfRange, Quirk.St3NoMutedChannels, Quirk.St3PortaSample,
        Quirk.St3EffectMemory, Quirk.St3VibratoMemory, Quirk.St3PortaAfterArpeggio, Quirk.RowDelayWithNoteDelay, Quirk.St3OffsetNoInstr,
        Quirk.St3RetrigAfterNoteCut, Quirk.OplOffOnNote, Quirk.ApplyUpperPeriodLimit, Quirk.St3TonePortaWithAdlibNote,
    ];

    // What every MOD has.
    private static readonly int[] Mod = [Quirk.RowDelayWithNoteDelay, Quirk.ModBreakCancel, Quirk.ModRowDelayBreak];

    private static readonly int[] ProTracker =
    [
        Quirk.ModOneShotLoops, Quirk.ModIgnorePanning, Quirk.ModSampleSwap, Quirk.ModOutOfRangeNoteDelay, Quirk.ModTempoSecondTick, Quirk.RowDelayWithNoteDelay,
        Quirk.Ft2ModTremoloRampWaveform, Quirk.PtOffset, Quirk.PtArpeggioWrap, Quirk.PtNoTick0Vibrato, Quirk.ModBreakCancel, Quirk.ModRowDelayBreak,
    ];

    private static readonly int[] Legacy =
    [
        Quirk.MptOldSwingBehaviour, Quirk.OldMidiPitchBends, Quirk.ImprecisePingPongLoops, Quirk.LegacyReleaseNode, Quirk.MidiVolumeOnNoteOffBug, Quirk.LegacyPpqPos,
        Quirk.LegacyPluginNnaBehaviour,
    ];

    /// <summary>The names of the profiles.</summary>
    internal static IReadOnlyList<string> Names => AllNames;

    /// <summary>The format that a profile is for.</summary>
    internal static TrackerFormat FormatOf(string name) => name switch
    {
        "protracker-2.3" or "protracker-vblank" or "soundtracker-15" or "startrekker" or "mod-pc" => TrackerFormat.Mod,
        "scream-tracker-3-sb" or "scream-tracker-3-gus" or "s3m-openmpt" => TrackerFormat.S3m,
        "fasttracker-2.09" or "milkytracker" or "xm-openmpt" => TrackerFormat.Xm,
        "impulse-tracker-2.14" or "schism" or "it-openmpt" => TrackerFormat.It,
        _ => TrackerFormat.Mptm,
    };

    /// <summary>The profile that a format has when nothing says which program made the file.</summary>
    internal static string DefaultName(TrackerFormat format) => format switch
    {
        TrackerFormat.Mod => "mod-pc",
        TrackerFormat.S3m => "scream-tracker-3-sb",
        TrackerFormat.Xm => "fasttracker-2.09",
        TrackerFormat.It => "impulse-tracker-2.14",
        _ => "openmpt",
    };

    /// <summary>A profile with all its values, or null for a name that is not there.</summary>
    internal static TrackerProfile? Of(string name)
    {
        if (Array.IndexOf(AllNames, name) < 0) return null;
        TrackerFormat format = FormatOf(name);
        TrackerProfile basic = new TrackerProfile { Name = name, Format = format, Quirks = QuirksOf(name), RowsPerBeat = 4, RowsPerMeasure = 16 };
        switch (format)
        {
            case TrackerFormat.Mod:
                bool amiga = name != "mod-pc";
                return basic with
                {
                    Pitch = PitchLaw.AmigaPeriods,
                    Mix = MixLaw.Compatible,
                    AmigaLimits = amiga && name != "startrekker",
                    VBlank = name is "protracker-vblank" or "startrekker",
                    SamplePreAmp = 64,
                    Resampling = amiga ? ResamplingChoice.Amiga : ResamplingChoice.Default,
                    Ramp = amiga ? RampLaw.None : RampLaw.Standard,
                };
            case TrackerFormat.S3m:
                return basic with
                {
                    Pitch = PitchLaw.St3Periods,
                    Mix = MixLaw.Compatible,
                    SynthPreAmp = 36,
                    Resampling = name == "scream-tracker-3-gus" ? ResamplingChoice.Linear
                        : name == "scream-tracker-3-sb" ? ResamplingChoice.Nearest : ResamplingChoice.Default,
                };
            case TrackerFormat.Xm:
                return basic with
                {
                    Pitch = PitchLaw.Ft2Linear,
                    Mix = MixLaw.CompatibleFt2,
                    InstrumentMode = true,
                    Resampling = name == "fasttracker-2.09" ? ResamplingChoice.Linear : ResamplingChoice.Default,
                    Ramp = name == "fasttracker-2.09" ? RampLaw.Ft2 : RampLaw.Standard,
                };
            case TrackerFormat.It:
                return basic with
                {
                    Pitch = PitchLaw.ItLinear,
                    Mix = MixLaw.Compatible,
                    GlobalVolume = 256,
                    PlayZeroVolume = true,
                    Resampling = name == "impulse-tracker-2.14" ? ResamplingChoice.Linear : ResamplingChoice.Default,
                };
            default:
                return basic with
                {
                    Pitch = PitchLaw.ItLinear,
                    Mix = name == "openmpt" ? MixLaw.Compatible : MixLaw.Original,
                    InstrumentMode = true,
                    ExtendedFilterRange = true,
                    PlayZeroVolume = true,
                };
        }
    }

    /// <summary>A profile with one behaviour on or off.</summary>
    internal static TrackerProfile With(TrackerProfile profile, int quirk, bool on) =>
        profile with { Quirks = new TrackerQuirks(profile.Quirks.Bits.SetItem(quirk, on ? (byte)1 : (byte)0)) };

    private static TrackerQuirks QuirksOf(string name) => name switch
    {
        "protracker-2.3" => Set(ProTracker, -1, -1),
        "protracker-vblank" => Set(ProTracker, Quirk.ModVblank, -1),
        "soundtracker-15" => Set([.. Mod, Quirk.ModIgnorePanning, Quirk.ModSampleSwap, Quirk.PtOffset, Quirk.PtArpeggioWrap, Quirk.PtNoTick0Vibrato], -1, -1),
        "startrekker" => Set(Mod, Quirk.ModVblank, -1),
        "mod-pc" => Set(Mod, Quirk.Ft2ModTremoloRampWaveform, -1),
        "scream-tracker-3-sb" => Set([.. S3m, Quirk.S3mIgnoreCombinedFineSlides, Quirk.St3OneLoopState, Quirk.St3Cut0, Quirk.ItRetrigShort],
            Quirk.St3SampleSwap, Quirk.St3PortaSample),
        "scream-tracker-3-gus" => Set([.. S3m, Quirk.S3mIgnoreCombinedFineSlides, Quirk.St3OneLoopState, Quirk.St3Cut0], Quirk.GusLoopWrap, -1),
        "s3m-openmpt" => Set(S3m, Quirk.GusLoopWrap, -1),
        "fasttracker-2.09" => Set(Xm, Quirk.Ft2Ramping, -1),
        "milkytracker" or "xm-openmpt" => Set(Xm, -1, -1),
        "impulse-tracker-2.14" or "schism" or "it-openmpt" => Set(It, -1, -1),
        "openmpt" => Set(Mptm, -1, -1),
        _ => Set(Legacy, -1, -1),
    };

    private static TrackerQuirks Set(int[] on, int also, int less)
    {
        byte[] bits = new byte[Quirk.Count];
        foreach (int q in on) bits[q] = 1;
        if (also >= 0) bits[also] = 1;
        if (less >= 0) bits[less] = 0;
        return new TrackerQuirks([.. bits]);
    }

    /// <summary>The bits as OpenMPT stores them (the MSF. chunk): one bit per behaviour, the lowest first.</summary>
    internal static byte[] StoredBits(TrackerQuirks quirks)
    {
        byte[] bytes = new byte[(Quirk.Stored + 7) / 8];
        for (int q = 0; q < Quirk.Stored; q++)
        {
            if (quirks.Has(q)) bytes[q / 8] = (byte)(bytes[q / 8] | (1 << (q % 8)));
        }

        return bytes;
    }

    /// <summary>The behaviours of a stored chunk; AMPLE's own, that no file stores, are off.</summary>
    internal static TrackerQuirks FromBits(ReadOnlySpan<byte> bytes)
    {
        byte[] bits = new byte[Quirk.Count];
        for (int q = 0; q < Quirk.Stored && q / 8 < bytes.Length; q++) bits[q] = (byte)((bytes[q / 8] >> (q % 8)) & 1);
        return new TrackerQuirks([.. bits]);
    }
}
