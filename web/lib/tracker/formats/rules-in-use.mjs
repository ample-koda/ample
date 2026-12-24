// The twin of src/Ample.Tracker/Formats/RulesInUse.cs: the same names, the same order of work, the same bits.
import { TrackerEffect, TrackerNote, VolumeCommand } from '../model/cell.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind } from '../model/sample.mjs';

// Which behaviours of old programs a module can show at all: those that belong to an effect, a kind of cell or a kind of loop that is in
// it.

export function rulesInUseOfEffect(effect) { return Int32Array.from((effect === TrackerEffect.Arpeggio ? [Quirk.PtArpeggioWrap,
  Quirk.ItArpeggio, Quirk.Ft2Arpeggio, Quirk.St3PortaAfterArpeggio]
  : effect === TrackerEffect.PortamentoUp || effect === TrackerEffect.PortamentoDown ? [Quirk.SlidesAtSpeed1,
  Quirk.ItDoublePortamentoSlides, Quirk.ApplyUpperPeriodLimit, Quirk.Ft2PortaDirection,
  Quirk.S3mLowPeriods] : effect === TrackerEffect.TonePortamento
  || effect === TrackerEffect.TonePortamentoVolumeSlide ? [Quirk.ItPortaTargetReached, Quirk.ItPortaInstrument, Quirk.ItPortaNoNote,
  Quirk.ItPortamentoSwapResetsPos, Quirk.Ft2PortaNoNote, Quirk.Ft2PortaIgnoreInstr, Quirk.Ft2PortaDelay, Quirk.Ft2KeepPortaTarget,
  Quirk.St3PortaSample, Quirk.ItClearPortaTarget, Quirk.Ft2PortaMemory]
  : effect === TrackerEffect.Vibrato || effect === TrackerEffect.VibratoVolumeSlide
  || effect === TrackerEffect.FineVibrato ? [Quirk.PtNoTick0Vibrato, Quirk.ItWaves, Quirk.St3VibratoMemory,
  Quirk.St2Vibrato] : effect === TrackerEffect.Tremolo ? [Quirk.Ft2ModTremoloRampWaveform,
  Quirk.ItWaves] : effect === TrackerEffect.Offset ? [Quirk.PtOffset, Quirk.ItOffset, Quirk.Ft2St3OffsetOutOfRange,
  Quirk.St3OffsetNoInstr, Quirk.ItOffsetWithInstrNumber, Quirk.Ft2OffsetMemoryRequiresNote,
  Quirk.ApplyOffsetWithoutNote] : effect === TrackerEffect.VolumeSlide
  ? [Quirk.S3mIgnoreCombinedFineSlides] : effect === TrackerEffect.PositionJump
  ? [Quirk.ModBreakCancel] : effect === TrackerEffect.PatternBreak ? [Quirk.ModBreakCancel,
  Quirk.ModRowDelayBreak] : effect === TrackerEffect.Retrigger ? [Quirk.ItRetrigger, Quirk.Ft2Retrigger, Quirk.ItRetrigShort,
  Quirk.Ft2RetrigWithNoteDelay, Quirk.St3RetrigAfterNoteCut] : effect === TrackerEffect.Tempo ? [Quirk.ModTempoSecondTick,
  Quirk.ModVblank, Quirk.TempoClamp] : effect === TrackerEffect.Tremor ? [Quirk.ItTremor,
  Quirk.Ft2Tremor] : effect === TrackerEffect.GlobalVolumeSlide
  ? [Quirk.PerChannelGlobalVolSlide] : effect === TrackerEffect.KeyOff
  ? [Quirk.Ft2KeyOff] : effect === TrackerEffect.Panbrello ? [Quirk.ItSampleAndHoldPanbrello,
  Quirk.ItPanbrelloHold] : effect === TrackerEffect.PanningSlide
  ? [Quirk.Ft2PanSlide] : effect === TrackerEffect.EnvelopePosition ? [Quirk.Ft2SetPanPosition, Quirk.Ft2EnvelopeEscape] : [])); }

// E1x to EFx and the S effects that mean the same: 6 loop, 13 delay, 14 row delay, 12 cut, 9 again.
export function rulesInUseOfExtended(kind) { return Int32Array.from((kind === 6 ? [Quirk.ItPatternLoopBreak, Quirk.ItFt2PatternLoop,
  Quirk.ItLoopTarget, Quirk.Ft2E60Restart, Quirk.St3OneLoopState, Quirk.ItPatternLoopWithJumps,
  Quirk.Ft2PatternLoopWithJumps] : kind === 9 ? [Quirk.Ft2RetrigWithNoteDelay] : kind === 12 ? [Quirk.St3Cut0, Quirk.ItCutStops,
  Quirk.St3RetrigAfterNoteCut] : kind === 13 ? [Quirk.ModOutOfRangeNoteDelay, Quirk.ItOutOfRangeDelay, Quirk.Ft2OutOfRangeDelay,
  Quirk.Ft2NoteDelayWithoutInstr, Quirk.RowDelayWithNoteDelay] : kind === 14 ? [Quirk.RowDelayWithNoteDelay,
  Quirk.ModRowDelayBreak] : [])); }

export function rulesInUsePut(seen, quirks) {
  for (const q of quirks) seen[q] = true;
}

// The numbers of the behaviours, the lowest first.
export function rulesInUseOf(m) {
  let seen = new Array(Quirk.Count).fill(false);
  for (const p of m.patterns) {
    for (const c of p.cells) {
      rulesInUsePut(seen, rulesInUseOfEffect(c.effect));
      if (c.effect === TrackerEffect.ModExtended) rulesInUsePut(seen, rulesInUseOfExtended(c.param >> 4));
      if (c.effect === TrackerEffect.S3mExtended) rulesInUsePut(seen, rulesInUseOfExtended((c.param >> 4) === 11 ? 6 : c.param >> 4));
      if (c.instrument !== 0 && c.note === TrackerNote.None) {
        rulesInUsePut(seen, [Quirk.ModSampleSwap, Quirk.St3SampleSwap, Quirk.ItInstrWithoutNoteCut]);
      }
      if (c.volumeCommand === VolumeCommand.VibratoDepth) rulesInUsePut(seen, [Quirk.Ft2VolColVibrato]);
      if (c.volumeCommand === VolumeCommand.PortamentoUp || c.volumeCommand === VolumeCommand.PortamentoDown) rulesInUsePut(seen,
        [Quirk.ItVolColFinePortamento]);
      if (c.note === TrackerNote.Off) rulesInUsePut(seen, [Quirk.Ft2NoteOffFlags, Quirk.ItInstrWithOff]);
    }
  }

  for (const s of m.samples) {
    if (s.loop !== null && s.loop.oneShotFirst) rulesInUsePut(seen, [Quirk.ModOneShotLoops]);
    if (s.loop !== null && s.loop.kind === LoopKind.PingPong) {
      rulesInUsePut(seen, [Quirk.ItPingpongMode, Quirk.ItPingpongKeep, Quirk.ImprecisePingPongLoops]);
    }
  }

  let found = [];
  for (let q = 0; q < seen.length; q++) {
    if (seen[q]) found.push(q);
  }

  return found;
}
