// The twin of src/Ample.Tracker/Model/Profiles.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Sndfile.cpp and the loaders (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { TrackerFormat } from './enums.mjs';
import { MixLaw, PitchLaw, RampLaw, ResamplingChoice, trackerProfile, trackerQuirks } from './profile.mjs';
import { Quirk } from './quirk.mjs';

// The programs that a module can have been made with, and how each of them plays.
export const Profiles = {
  AllNames: ['protracker-2.3', 'protracker-vblank', 'soundtracker-15', 'startrekker', 'mod-pc', 'scream-tracker-3-sb',
    'scream-tracker-3-gus', 's3m-openmpt', 'fasttracker-2.09', 'milkytracker', 'xm-openmpt', 'impulse-tracker-2.14', 'schism',
    'it-openmpt', 'openmpt', 'openmpt-legacy'],
  It: Int32Array.of(Quirk.Reserved, Quirk.PeriodsAreHertz, Quirk.TempoClamp, Quirk.PerChannelGlobalVolSlide, Quirk.PanOverride,
    Quirk.ItInstrWithoutNoteCut, Quirk.ItVolColFinePortamento, Quirk.ItArpeggio, Quirk.ItOutOfRangeDelay, Quirk.ItPortaMemoryShare,
    Quirk.ItLoopTarget, Quirk.ItFt2PatternLoop, Quirk.ItPingpongKeep, Quirk.ItEnvelopeReset, Quirk.ItClearOldNoteAfterCut,
    Quirk.ItWaves, Quirk.ItTremor, Quirk.ItRetrigger, Quirk.ItMultisample, Quirk.ItPortaTargetReached, Quirk.ItPatternLoopBreak,
    Quirk.ItOffset, Quirk.ItSwing, Quirk.ItNnaReset, Quirk.ItCutStops, Quirk.ItEnvelopePosition, Quirk.ItPortaInstrument,
    Quirk.ItPingpongMode, Quirk.ItRealNote, Quirk.ItHighOffsetNoRetrig, Quirk.ItFilter, Quirk.ItNoSurroundPan, Quirk.ItRetrigShort,
    Quirk.ItPortaNoNote, Quirk.KeepOffOnPorta, Quirk.ItVolColMemory, Quirk.ItPortamentoSwapResetsPos, Quirk.ItEmptyMap,
    Quirk.ItFirstTickHandling, Quirk.ItSampleAndHoldPanbrello, Quirk.ItClearPortaTarget, Quirk.ItPanbrelloHold, Quirk.ItPanningReset,
    Quirk.ItPatternLoopWithJumps, Quirk.ItInstrWithOff, Quirk.ItMultisampleNumber, Quirk.RowDelayWithNoteDelay, Quirk.ItOffInstrOldFx,
    Quirk.ItDoNotOverrideChannelPan, Quirk.ItDct, Quirk.ItPitchPan, Quirk.ItFilterResetPorta, Quirk.ItInitialNoteMemory,
    Quirk.ItNoSustainOnPorta, Quirk.ItEmptyMapIgnoresCell, Quirk.ItOffsetWithInstrNumber, Quirk.ItDoublePortamentoSlides,
    Quirk.ItCarryAfterOff, Quirk.ItNoteCutWithPorta, Quirk.ItVolColNoSlidePropagation, Quirk.ItStoppedFilterEnvAtStart,
    Quirk.ItCarryCompatGxx),
  Mptm: Int32Array.of(Quirk.PeriodsAreHertz, Quirk.PerChannelGlobalVolSlide, Quirk.PanOverride, Quirk.ItArpeggio,
    Quirk.ItPortaMemoryShare, Quirk.ItLoopTarget, Quirk.ItFt2PatternLoop, Quirk.ItPingpongKeep, Quirk.ItClearOldNoteAfterCut,
    Quirk.ItWaves, Quirk.ItMultisample, Quirk.ItPortaTargetReached, Quirk.ItPatternLoopBreak, Quirk.ItSwing, Quirk.ItCutStops,
    Quirk.ItEnvelopePosition, Quirk.ItPingpongMode, Quirk.ItRealNote, Quirk.ItPortaNoNote, Quirk.ItVolColMemory,
    Quirk.ItFirstTickHandling, Quirk.ItClearPortaTarget, Quirk.ItSampleAndHoldPanbrello, Quirk.ItPanbrelloHold, Quirk.ItPanningReset,
    Quirk.ItInstrWithOff, Quirk.OplFlexibleNoteOff, Quirk.ItDoNotOverrideChannelPan, Quirk.ItDct, Quirk.OplNna, Quirk.ItPitchPan),
  Xm: Int32Array.of(Quirk.Reserved, Quirk.TempoClamp, Quirk.PerChannelGlobalVolSlide, Quirk.PanOverride, Quirk.ItFt2PatternLoop,
    Quirk.KeepOffOnPorta, Quirk.Ft2Arpeggio, Quirk.Ft2Retrigger, Quirk.Ft2VolColVibrato, Quirk.Ft2PortaNoNote, Quirk.Ft2KeyOff,
    Quirk.Ft2PanSlide, Quirk.Ft2St3OffsetOutOfRange, Quirk.Ft2RestrictXCommand, Quirk.Ft2RetrigWithNoteDelay, Quirk.Ft2SetPanPosition,
    Quirk.Ft2PortaIgnoreInstr, Quirk.Ft2VolColMemory, Quirk.Ft2E60Restart, Quirk.Ft2ProcessSilent, Quirk.Ft2ReloadSampleSettings,
    Quirk.Ft2PortaDelay, Quirk.Ft2Transpose, Quirk.Ft2PatternLoopWithJumps, Quirk.Ft2KeepPortaTarget, Quirk.Ft2EnvelopeEscape,
    Quirk.Ft2Tremor, Quirk.Ft2OutOfRangeDelay, Quirk.Ft2Periods, Quirk.Ft2PanWithDelayedNoteOff, Quirk.Ft2VolColDelay,
    Quirk.Ft2FinetunePrecision, Quirk.Ft2NoteOffFlags, Quirk.RowDelayWithNoteDelay, Quirk.Ft2ModTremoloRampWaveform,
    Quirk.Ft2PortaMemory, Quirk.Ft2PanSustainRelease, Quirk.Ft2NoteDelayWithoutInstr, Quirk.Ft2PortaDirection,
    Quirk.Ft2AutovibratoAbort, Quirk.Ft2OffsetMemoryRequiresNote),
  S3m: Int32Array.of(Quirk.Reserved, Quirk.TempoClamp, Quirk.PanOverride, Quirk.ItPanbrelloHold, Quirk.Ft2St3OffsetOutOfRange,
    Quirk.St3NoMutedChannels, Quirk.St3PortaSample, Quirk.St3EffectMemory, Quirk.St3VibratoMemory, Quirk.St3PortaAfterArpeggio,
    Quirk.RowDelayWithNoteDelay, Quirk.St3OffsetNoInstr, Quirk.St3RetrigAfterNoteCut, Quirk.OplOffOnNote, Quirk.ApplyUpperPeriodLimit,
    Quirk.St3TonePortaWithAdlibNote),
  // What every MOD has.
  Mod: Int32Array.of(Quirk.RowDelayWithNoteDelay, Quirk.ModBreakCancel, Quirk.ModRowDelayBreak),
  ProTracker: Int32Array.of(Quirk.ModOneShotLoops, Quirk.ModIgnorePanning, Quirk.ModSampleSwap, Quirk.ModOutOfRangeNoteDelay,
    Quirk.ModTempoSecondTick, Quirk.RowDelayWithNoteDelay, Quirk.Ft2ModTremoloRampWaveform, Quirk.PtOffset, Quirk.PtArpeggioWrap,
    Quirk.PtNoTick0Vibrato, Quirk.ModBreakCancel, Quirk.ModRowDelayBreak),
  Legacy: Int32Array.of(Quirk.MptOldSwingBehaviour, Quirk.OldMidiPitchBends, Quirk.ImprecisePingPongLoops, Quirk.LegacyReleaseNode,
    Quirk.MidiVolumeOnNoteOffBug, Quirk.LegacyPpqPos, Quirk.LegacyPluginNnaBehaviour),
};

// The names of the profiles.
export function profilesNames() { return Profiles.AllNames; }

// The format that a profile is for.
export function profilesFormatOf(name) { return (name === 'protracker-2.3'
  || name === 'protracker-vblank' || name === 'soundtracker-15'
  || name === 'startrekker' || name === 'mod-pc' ? TrackerFormat.Mod
  : name === 'scream-tracker-3-sb' || name === 'scream-tracker-3-gus'
  || name === 's3m-openmpt' ? TrackerFormat.S3m : name === 'fasttracker-2.09'
  || name === 'milkytracker' || name === 'xm-openmpt' ? TrackerFormat.Xm
  : name === 'impulse-tracker-2.14' || name === 'schism' || name === 'it-openmpt' ? TrackerFormat.It : TrackerFormat.Mptm); }

// The profile that a format has when nothing says which program made the file.
export function profilesDefaultName(format) { return (format === TrackerFormat.Mod
  ? 'mod-pc' : format === TrackerFormat.S3m ? 'scream-tracker-3-sb'
  : format === TrackerFormat.Xm ? 'fasttracker-2.09' : format === TrackerFormat.It ? 'impulse-tracker-2.14' : 'openmpt'); }

// A profile with all its values, or null for a name that is not there.
export function profilesOf(name) {
  if (Profiles.AllNames.indexOf(name) < 0) return null;
  let format = profilesFormatOf(name);
  let basic = trackerProfile({ name, format, quirks: profilesQuirksOf(name), rowsPerBeat: 4, rowsPerMeasure: 16 });
  switch (format) {
    case TrackerFormat.Mod:
      let amiga = name !== 'mod-pc';
      return ({ ...basic, pitch: PitchLaw.AmigaPeriods, mix: MixLaw.Compatible, amigaLimits: amiga && name !== 'startrekker',
        vBlank: name === 'protracker-vblank' || name === 'startrekker', samplePreAmp: 64,
        resampling: amiga ? ResamplingChoice.Amiga : ResamplingChoice.Default, ramp: amiga ? RampLaw.None : RampLaw.Standard });
    case TrackerFormat.S3m:
      return ({ ...basic, pitch: PitchLaw.St3Periods, mix: MixLaw.Compatible, synthPreAmp: 36,
        resampling: name === 'scream-tracker-3-gus' ? ResamplingChoice.Linear
        : name === 'scream-tracker-3-sb' ? ResamplingChoice.Nearest : ResamplingChoice.Default });
    case TrackerFormat.Xm:
      return ({ ...basic, pitch: PitchLaw.Ft2Linear, mix: MixLaw.CompatibleFt2, instrumentMode: true,
        resampling: name === 'fasttracker-2.09' ? ResamplingChoice.Linear : ResamplingChoice.Default,
        ramp: name === 'fasttracker-2.09' ? RampLaw.Ft2 : RampLaw.Standard });
    case TrackerFormat.It:
      return ({ ...basic, pitch: PitchLaw.ItLinear, mix: MixLaw.Compatible, globalVolume: 256, playZeroVolume: true,
        resampling: name === 'impulse-tracker-2.14' ? ResamplingChoice.Linear : ResamplingChoice.Default });
    default:
      return ({ ...basic, pitch: PitchLaw.ItLinear, mix: name === 'openmpt' ? MixLaw.Compatible : MixLaw.Original, instrumentMode: true,
        extendedFilterRange: true, playZeroVolume: true });
  }
}

// A profile with one behaviour on or off.
export function profilesWith(profile, quirk, on) { return ({ ...profile, quirks: trackerQuirks(profile.quirks.bits.with(quirk,
  on ? (1 & 255) : (0 & 255))) }); }

export function profilesQuirksOf(name) { return (name === 'protracker-2.3' ? profilesSet(Profiles.ProTracker, -1,
  -1) : name === 'protracker-vblank' ? profilesSet(Profiles.ProTracker, Quirk.ModVblank,
  -1) : name === 'soundtracker-15' ? profilesSet([...Profiles.Mod, Quirk.ModIgnorePanning, Quirk.ModSampleSwap, Quirk.PtOffset,
  Quirk.PtArpeggioWrap, Quirk.PtNoTick0Vibrato], -1, -1) : name === 'startrekker' ? profilesSet(Profiles.Mod, Quirk.ModVblank,
  -1) : name === 'mod-pc' ? profilesSet(Profiles.Mod, Quirk.Ft2ModTremoloRampWaveform,
  -1) : name === 'scream-tracker-3-sb' ? profilesSet([...Profiles.S3m, Quirk.S3mIgnoreCombinedFineSlides, Quirk.St3OneLoopState,
  Quirk.St3Cut0, Quirk.ItRetrigShort], Quirk.St3SampleSwap, Quirk.St3PortaSample)
  : name === 'scream-tracker-3-gus' ? profilesSet([...Profiles.S3m, Quirk.S3mIgnoreCombinedFineSlides, Quirk.St3OneLoopState,
  Quirk.St3Cut0], Quirk.GusLoopWrap, -1) : name === 's3m-openmpt' ? profilesSet(Profiles.S3m, Quirk.GusLoopWrap,
  -1) : name === 'fasttracker-2.09' ? profilesSet(Profiles.Xm, Quirk.Ft2Ramping,
  -1) : name === 'milkytracker' || name === 'xm-openmpt' ? profilesSet(Profiles.Xm, -1,
  -1) : name === 'impulse-tracker-2.14' || name === 'schism' || name === 'it-openmpt' ? profilesSet(Profiles.It, -1,
  -1) : name === 'openmpt' ? profilesSet(Profiles.Mptm, -1, -1) : profilesSet(Profiles.Legacy, -1, -1)); }

export function profilesSet(on, also, less) {
  let bits = new Uint8Array(Quirk.Count);
  for (const q of on) bits[q] = 1;
  if (also >= 0) bits[also] = 1;
  if (less >= 0) bits[less] = 0;
  return trackerQuirks([...bits]);
}

// The bits as OpenMPT stores them (the MSF. chunk): one bit per behaviour, the lowest first.
export function profilesStoredBits(quirks) {
  let bytes = new Uint8Array(Math.trunc((Quirk.Stored + 7) / 8));
  for (let q = 0; q < Quirk.Stored; q++) {
    if (quirks.bits[q] !== 0) bytes[Math.trunc(q / 8)] = ((bytes[Math.trunc(q / 8)] | (1 << (q % 8))) & 255);
  }

  return bytes;
}

// The behaviours of a stored chunk; AMPLE's own, that no file stores, are off.
export function profilesFromBits(bytes) {
  let bits = new Uint8Array(Quirk.Count);
  for (let q = 0; q < Quirk.Stored
    && Math.trunc(q / 8) < bytes.length; q++) bits[q] = (((bytes[Math.trunc(q / 8)] >> (q % 8)) & 1) & 255);
  return trackerQuirks([...bits]);
}
