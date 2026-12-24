// The twin of src/Ample.Tracker/Formats/OldOpenMpt.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/UpgradeModule.cpp and ModInstrument.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { same } from '../base.mjs';
import { ByteWriter } from './byte-writer.mjs';
import { Bytes } from './bytes.mjs';
import { openMptExtensionsVersionOf } from './open-mpt-extensions.mjs';
import { numText } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK } from '../model/enums.mjs';
import { PluginVolume, envelopePoint, envelopeRange } from '../model/instrument.mjs';
import { TrackerPluginK, trackerMidiMacros } from '../model/plugin.mjs';
import { MixLaw, PitchLaw } from '../model/profile.mjs';
import { profilesWith } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind } from '../model/sample.mjs';

// Puts right what older versions of OpenMPT and ModPlug Tracker did in their own way. A song from them was made while it sounded like
// that, so the rules, the instruments and the cells are changed until it sounds the same with the rules of today. A version is a number of
// four pairs of digits: 0x01170302 is 1.17.03.02.
export const OldOpenMpt = {
  // What a rule of IT needs at least, for files whose version is written but not their rules.
  ItSince: Int32Array.of(Quirk.TempoClamp, 0x01170302, Quirk.PerChannelGlobalVolSlide, 0x01170302, Quirk.PanOverride, 0x01170302,
    Quirk.ItInstrWithoutNoteCut, 0x01170246, Quirk.ItVolColFinePortamento, 0x01170249, Quirk.ItArpeggio, 0x01170249,
    Quirk.ItOutOfRangeDelay, 0x01170249, Quirk.ItPortaMemoryShare, 0x01170249, Quirk.ItLoopTarget, 0x01170249, Quirk.ItFt2PatternLoop,
    0x01170249, Quirk.ItPingpongKeep, 0x01170251, Quirk.ItEnvelopeReset, 0x01170251, Quirk.ItClearOldNoteAfterCut, 0x01170252,
    Quirk.ItWaves, 0x01170302, Quirk.ItTremor, 0x01170302, Quirk.ItRetrigger, 0x01170302, Quirk.ItMultisample, 0x01170302,
    Quirk.ItPortaTargetReached, 0x01170302, Quirk.ItPatternLoopBreak, 0x01170302, Quirk.ItOffset, 0x01170302, Quirk.ItSwing, 0x01180000,
    Quirk.ItNnaReset, 0x01180000, Quirk.ItCutStops, 0x01180001, Quirk.ItEnvelopePosition, 0x01180100, Quirk.ItPortaInstrument,
    0x01190001, Quirk.ItPingpongMode, 0x01190021, Quirk.ItRealNote, 0x01190030, Quirk.ItHighOffsetNoRetrig, 0x01200014, Quirk.ItFilter,
    0x01200035, Quirk.ItNoSurroundPan, 0x01200053, Quirk.ItRetrigShort, 0x01200054, Quirk.ItPortaNoNote, 0x01200056,
    Quirk.RowDelayWithNoteDelay, 0x01200076, Quirk.KeepOffOnPorta, 0x01200206, Quirk.ItVolColMemory, 0x01210116,
    Quirk.ItPortamentoSwapResetsPos, 0x01210125, Quirk.ItEmptyMap, 0x01210125, Quirk.ItFirstTickHandling, 0x01220709,
    Quirk.ItSampleAndHoldPanbrello, 0x01220719, Quirk.ItClearPortaTarget, 0x01230403, Quirk.ItPanbrelloHold, 0x01240106,
    Quirk.ItPanningReset, 0x01240106, Quirk.ItPatternLoopWithJumpsOld, 0x01250019),
  XmSince: Int32Array.of(Quirk.TempoClamp, 0x01170302, Quirk.PerChannelGlobalVolSlide, 0x01170302, Quirk.PanOverride, 0x01170302,
    Quirk.ItFt2PatternLoop, 0x01170302, Quirk.Ft2Arpeggio, 0x01170302, Quirk.Ft2Retrigger, 0x01170302, Quirk.Ft2VolColVibrato,
    0x01170302, Quirk.Ft2PortaNoNote, 0x01170302, Quirk.Ft2KeyOff, 0x01170302, Quirk.Ft2PanSlide, 0x01170302,
    Quirk.Ft2St3OffsetOutOfRange, 0x01170302, Quirk.Ft2RestrictXCommand, 0x01180000, Quirk.Ft2RetrigWithNoteDelay, 0x01180000,
    Quirk.Ft2SetPanPosition, 0x01180000, Quirk.Ft2PortaIgnoreInstr, 0x01180001, Quirk.Ft2VolColMemory, 0x01180100, Quirk.Ft2E60Restart,
    0x01180201, Quirk.Ft2ProcessSilent, 0x01180201, Quirk.Ft2ReloadSampleSettings, 0x01200036, Quirk.Ft2PortaDelay, 0x01200040,
    Quirk.Ft2Transpose, 0x01200062, Quirk.Ft2PatternLoopWithJumps, 0x01200069, Quirk.Ft2KeepPortaTarget, 0x01200069,
    Quirk.Ft2EnvelopeEscape, 0x01200077, Quirk.Ft2Tremor, 0x01200111, Quirk.Ft2OutOfRangeDelay, 0x01200202, Quirk.Ft2Periods,
    0x01220301, Quirk.Ft2PanWithDelayedNoteOff, 0x01220302, Quirk.Ft2VolColDelay, 0x01220719, Quirk.Ft2FinetunePrecision, 0x01220719),
  // Rules that came later: an older file never has them.
  ItLater: Int32Array.of(Quirk.ItInstrWithOff, 0x01260001, Quirk.ItMultisampleNumber, 0x01270027, Quirk.ItOffInstrOldFx, 0x01280206,
    Quirk.ItDoNotOverrideChannelPan, 0x01290022, Quirk.ItPatternLoopWithJumps, 0x01290032, Quirk.ItDct, 0x01290057, Quirk.ItPitchPan,
    0x01300053, Quirk.ItFilterResetPorta, 0x01300802, Quirk.ItInitialNoteMemory, 0x01310025, Quirk.ItNoSustainOnPorta, 0x01320013,
    Quirk.ItEmptyMapIgnoresCell, 0x01320013, Quirk.ItOffsetWithInstrNumber, 0x01320015, Quirk.ItDoublePortamentoSlides, 0x01320027,
    Quirk.ItCarryAfterOff, 0x01320040, Quirk.ItNoteCutWithPorta, 0x01320102, Quirk.ItVolColNoSlidePropagation, 0x01320203,
    Quirk.ItStoppedFilterEnvAtStart, 0x01320304, Quirk.ItCarryCompatGxx, 0x01321002),
  XmLater: Int32Array.of(Quirk.Ft2NoteOffFlags, 0x01270027, Quirk.RowDelayWithNoteDelay, 0x01270037, Quirk.Ft2ModTremoloRampWaveform,
    0x01270037, Quirk.Ft2PortaMemory, 0x01270037, Quirk.Ft2PanSustainRelease, 0x01280009, Quirk.Ft2NoteDelayWithoutInstr, 0x01280044,
    Quirk.KeepOffOnPorta, 0x01290034, Quirk.Ft2PortaDirection, 0x01300040, Quirk.Ft2AutovibratoAbort, 0x01320029,
    Quirk.Ft2OffsetMemoryRequiresNote, 0x01320043),
  S3mLater: Int32Array.of(Quirk.St3NoMutedChannels, 0x01180000, Quirk.St3EffectMemory, 0x01200000, Quirk.RowDelayWithNoteDelay,
    0x01200000, Quirk.St3PortaSample, 0x01220000, Quirk.St3VibratoMemory, 0x01260000, Quirk.ItPanbrelloHold, 0x01260000,
    Quirk.St3PortaAfterArpeggio, 0x01270000, Quirk.St3OffsetNoInstr, 0x01280000, Quirk.St3RetrigAfterNoteCut, 0x01290000,
    Quirk.Ft2St3OffsetOutOfRange, 0x01290000, Quirk.ApplyUpperPeriodLimit, 0x01300045, Quirk.St3TonePortaWithAdlibNote, 0x01310013),
};

// The number of a version in words, such as 1.30.06.01; what is no number counts as 0.
export function oldOpenMptParse(text) {
  let version = 0, part = 0, place = 24;
  for (let i = 0; i < text.length && place >= 0; i++) {
    let c = text[i];
    if (c === '.') {
      version |= (part & 255) << place;
      place -= 8;
      part = 0;
      continue;
    }

    let digit = c >= '0' && c <= '9' ? c.charCodeAt(0) - '0'.charCodeAt(0)
      : c >= 'A' && c <= 'F' ? c.charCodeAt(0) - 'A'.charCodeAt(0)
      + 10 : c >= 'a' && c <= 'f' ? c.charCodeAt(0) - 'a'.charCodeAt(0) + 10 : -1;
    if (digit < 0) break;
    part = ((part << 4) | digit) & 0xFFFF;
  }

  return place >= 0 ? version | ((part & 255) << place) : version;
}

// The version that the head of an IT file tells; 0 when the file is of another program, or an MPTM file, whose version stands at its end.
// For 0x0217 the answer is the newest of those that write that number.
export function oldOpenMptOfIt(b) {
  let made = b.u16(0x28), needs = b.u16(0x2A), special = b.u16(0x2E);
  if (b.is(0, 'tpm.') || (made >= 0x0889 && made <= 0x0FFF)) return 0;
  if (made >> 12 === 5) {
    let version = (made & 0xFFF) << 16;
    return !b.is(0x3C, 'OMPT') && version >= 0x01290000 ? version | b.u16(0x3C) : version;
  }

  if (made === 0x0888 || needs === 0x0888) return 0x01170000;
  if (!b.all(0x3C, 4, 0)) return 0;
  if (made === 0x0214 && needs === 0x0202) return 0x01090000;
  if (made === 0x0300 && needs === 0x0300 && b.u16(0x20) === 256 && b.u8(0x34) === 128 && b.u8(0x35) === 0) return 0x01170220;
  if (needs !== 0x0200) return 0;
  if (made === 0x0217) return 0x01170000;
  if (b.u16(0x1E) !== 0) return 0;
  let tables = 0xC0 + b.u16(0x20), samples = tables + b.u16(0x22) * 4, patterns = samples + b.u16(0x24) * 4;
  if (made === 0x0202) {
    // the patterns stand before the samples
    let both = b.u16(0x24) > 0 && b.u16(0x26) > 0;
    return both && b.u32(patterns) !== 0 && b.u32(patterns) < b.u32(samples) ? 0x010000A0 : 0;
  }

  if (made !== 0x0214 || oldOpenMptIsSpc(b)) return 0;
  if ((special & 6) === 0) return 0x010000A5;
  return b.u16(0x22) >= 2 && b.u32(tables + 4) - b.u32(tables) === 557 ? 0x010000B2 : 0x010000B1;
}

// The files that OpenSPC makes of the music of a console have the same numbers.
export function oldOpenMptIsSpc(b) { return b.u16(0x2C) === 9
  && b.u16(0x2E) === 0 && b.u16(0x22) === 0 && b.u16(0x26) + 1 === b.u16(0x20)
  && b.u8(0x30) === 128 && b.u8(0x31) === 100 && b.u8(0x32) === 1
  && b.u8(0x34) === 128 && b.u8(0x35) === 0 && b.u16(0x36) === 0 && b.u32(0x38) === 0; }

// Whether an IT file was meant for ModPlug and OpenMPT itself, with none of the rules of Impulse Tracker.
export function oldOpenMptIsOwnIt(b, version) { return version >= 0x01090000 && (b.u16(0x28) >> 12 !== 5 || b.is(0x3C, 'OMPT')); }

// The version that the head of an S3M file tells; 0 when the file is of another program.
export function oldOpenMptOfS3m(b) {
  let made = b.u16(0x28), orders = b.u16(0x20);
  if (made >> 12 === 5) {
    // NESMusa, Graoumf Tracker and Liquid Tracker have numbers of this kind too
    if (made >> 8 === 0x57 || made === 0x5447 || oldOpenMptIsLiquid(b)) return 0;
    let version = (made & 0xFFF) << 16;
    return version >= 0x01290000 ? version | b.u16(0x36) : version;
  }

  if (!oldOpenMptLikeModPlug(b) || (orders & 15) !== 0) return 0;
  return b.u8(0x33) >= 128 ? 0x01160000 : 0x010000A0;
}

// Whether an S3M file is of Liquid Tracker.
export function oldOpenMptIsLiquid(b) { return b.u16(0x28) >> 12 === 5 && b.u16(0x36) === 0 && b.u8(0x34) === 16 && b.u8(0x41) !== 1; }

// Whether an S3M file says ScreamTracker 3.20 and is by ModPlug or by an early Schism Tracker.
export function oldOpenMptLikeModPlug(b) {
  let orders = b.u16(0x20), samples = b.u16(0x22);
  if (b.u16(0x28) !== 0x1320 || b.u16(0x3E) !== 0 || (orders & 1) !== 0
    || b.u8(0x34) !== 0 || (b.u16(0x26) & ~0x50) !== 0 || b.u8(0x35) !== 0xFC) return false;
  return samples > 0 && b.u16(0x24) > 0 && b.u16(0x60 + orders + samples * 2) > b.u16(0x60 + orders);
}

// The program of a version in words.
export function oldOpenMptNameOf(version) { return version >= 0x01170000
  ? openMptExtensionsVersionOf(version) : version >= 0x01010000 ? 'ModPlug Tracker 1.09 to 1.16' : 'a first version of ModPlug Tracker'; }

// Puts a song right for the version that saved it; 0 is a song of another program and stays as it is.
export function oldOpenMptUpgrade(r, d) {
  let v = d.version;
  if (v === 0 || r.dialect === 'AMPLE') return;
  if (v < 0x01170246 && v !== 0x01170000) oldOpenMptOn(d, Quirk.Reserved, false);
  let xm = d.profile.format === TrackerFormat.Xm, s3m = d.profile.format === TrackerFormat.S3m, it = !xm && !s3m;
  let compatible = d.profile.quirks.bits[Quirk.Reserved] !== 0;
  let changed = oldOpenMptInstruments(d, v, it, xm, compatible);
  if (it && v < 0x01200000 && (v < 0x01170302 || !compatible)) changed += oldOpenMptSweeps(d);
  if (v < 0x01200000) d.macros = oldOpenMptMacros(d.macros);
  if (xm && v >= 0x01220719 && v < 0x01230104 && d.profile.mix === MixLaw.Compatible) d.profile = ({ ...d.profile,
    mix: MixLaw.CompatibleFt2 });
  if (v < 0x01300054 && oldOpenMptHasPingPong(d)) oldOpenMptOn(d, Quirk.ImprecisePingPongLoops, true);
  changed += oldOpenMptCells(d, v, it, xm, compatible);
  oldOpenMptRules(d, v, it, xm, compatible);
  oldOpenMptFm(d, v, s3m);
  oldOpenMptPlugins(d, v);
  if (changed === 0) return;
  let what = changed === 1 ? 'one instrument, sample or cell was' : `${numText(changed)} instruments, samples and cells were`;
  r.issues.note('AMP7049',
    `${oldOpenMptBegin(oldOpenMptNameOf(v))} saved this song and played some things in its own way: ${what} changed to sound as they did there.`,
    TrackerPlaceK.None);
}

export function oldOpenMptBegin(name) { return name.slice(0, 1).toUpperCase() + name.slice(1); }

export function oldOpenMptOn(d, quirk, on) { d.profile = profilesWith(d.profile, quirk, on); }

  // ---- Instruments and samples ----

export function oldOpenMptInstruments(d, v, it, xm, compatible) {
  let count = d.instruments.length, changed = 0;
  let before = [...d.instruments];
  let own = compatible && it, noPanSwing = v < 0x01220312 && v !== 0x01220000 && it;
  if (v < 0x01200000) oldOpenMptBefore120(d, v, own);
  noPanSwing = noPanSwing && (d.profile.quirks.bits[Quirk.Reserved] !== 0 || d.profile.quirks.bits[Quirk.MptOldSwingBehaviour] !== 0);
  let midi = false, release = false, handling = false, channel = false;
  for (let i = 0; i < count; i++) {
    let ins = d.instruments[i];
    if (v < 0x01200210 && v !== 0x01200000 && (it || xm) && ins.midiChannel !== 0) {
      ins = ({ ...ins, pitchWheelDepth: 13 });
      midi = true;
    }

    if (noPanSwing && ins.panEnvelope.on) ins = ({ ...ins, randomPan: 0 });
    if (v < 0x01250007 && v !== 0x01250000 && ins.randomVolume !== 0
      && ins.midiChannel !== 0 && !oldOpenMptHasSample(ins)) ins = ({ ...ins, randomVolume: 0 });
    if (v < 0x01260000) {
      ins = ({ ...ins, pitchPanSeparation: oldOpenMptHalf(ins.pitchPanSeparation) });
      if (!own || v < 0x01180000) ins = ({ ...ins, randomPan: Math.trunc((ins.randomPan + 3) / 4) });
      if (ins.plugin === 0 && ins.midiChannel !== 0 && v >= 0x01170000) channel = true;
    }

    release |= ins.volumeEnvelope.releaseNode !== null;
    handling |= ins.volumeStyle === PluginVolume.MidiVolume || ins.volumeStyle === PluginVolume.DryWet;
    d.instruments[i] = ins;
    if (!same(ins, before[i])) changed++;
  }

  if (midi) oldOpenMptOn(d, Quirk.OldMidiPitchBends, true);
  if (channel) oldOpenMptOn(d, Quirk.MidiNotesFromChannelPlugin, true);
  if (release && v < 0x01280012) oldOpenMptOn(d, Quirk.LegacyReleaseNode, true);
  if (handling && v < 0x01280304) oldOpenMptOn(d, Quirk.MidiVolumeOnNoteOffBug, true);
  return changed;
}

// Up to the first instrument with random values: from there on OpenMPT leaves the others of such a file alone.
export function oldOpenMptBefore120(d, v, own) {
  for (let i = 0; i < d.instruments.length; i++) {
    let ins = d.instruments[i];
    ins = ({ ...ins, randomVolume: Math.min(Math.trunc(ins.randomVolume * 100 / 64), 100) });
    if (!own || v < 0x01180000) ins = ({ ...ins, pitchPanSeparation: oldOpenMptHalf(ins.pitchPanSeparation) });
    if (!own || v < 0x01170302) {
      ins = ({ ...ins, pitchEnvelope: oldOpenMptShorter(ins.pitchEnvelope, d.profile.format === TrackerFormat.Mptm) });
    }
    d.instruments[i] = ins;
    if (v >= 0x01170000 && v < 0x01170250 && ins.plugin !== 0 && ins.midiChannel !== 0) oldOpenMptOn(d, Quirk.MidiCcBugEmulation, true);
    if (v < 0x01170250 && (ins.randomVolume | ins.randomPan | ins.randomCutoff | ins.randomResonance) !== 0) {
      oldOpenMptOn(d, Quirk.MptOldSwingBehaviour, true);
      return;
    }
  }
}

export function oldOpenMptHalf(value) { return Math.trunc((value + (value >= 0 ? 1 : -1)) / 2); }

export function oldOpenMptHasSample(ins) {
  for (const e of ins.map) {
    if (e.sample !== 0) return true;
  }

  return false;
}

// The loop of a pitch envelope was a tick shorter, as in XM: a point right before its end does the same.
export function oldOpenMptShorter(e, keepsNode) {
  let made = keepsNode ? e : ({ ...e, releaseNode: null });
  if (made.points.length === 0) return made;
  if (made.sustain !== null && made.loop !== null && made.sustain.start > made.loop.end) made = ({ ...made, sustain: null });
  if (made.loop === null) {
    let last = made.points.length - 1;
    return made.sustain === null ? ({ ...made, sustain: envelopeRange(last, last) }) : made;
  }

  let start = made.loop.start, end = made.loop.end;
  if (end <= start || end >= made.points.length) return made;
  let to = made.points[end], from = made.points[end - 1];
  let tick = to.tick - 1;
  if (tick <= from.tick) return ({ ...made, loop: envelopeRange(start, end - 1) });
  let points = [...made.points];
  points.splice(end, 0, envelopePoint(tick, oldOpenMptBetween(from, to, tick)));
  return ({ ...made, points: [...points] });
}

// The value between two points of a pitch envelope, worked out in the whole numbers of OpenMPT: 0 to 64 in steps of 1/65,536.
export function oldOpenMptBetween(from, to, tick) {
  let first = Math.trunc((from.value + 32) * 65536 / 64), last = Math.trunc((to.value + 32) * 65536 / 64);
  let value = first + Math.trunc((tick - from.tick) * (last - first) / (to.tick - from.tick));
  return Math.trunc((Math.min(65536, Math.max(0, value)) * 64 + 32768) / 65536) - 32;
}

// A sweep of 0 was the full vibrato at once, and is none at all today.
export function oldOpenMptSweeps(d) {
  let changed = 0;
  for (let i = 0; i < d.samples.length; i++) {
    let a = d.samples[i].vibrato;
    if (a.sweep !== 0 || (a.depth === 0 && a.speed === 0)) continue;
    d.samples[i] = ({ ...d.samples[i], vibrato: ({ ...a, sweep: 255 }) });
    changed++;
  }

  return changed;
}

export function oldOpenMptHasPingPong(d) {
  for (const s of d.samples) {
    if (s.frames === 0) continue;
    if (s.loop !== null && s.loop.kind === LoopKind.PingPong) return true;
    if (s.sustain !== null && s.sustain.kind === LoopKind.PingPong) return true;
  }

  return false;
}

  // ---- Macros ----

export function oldOpenMptMacros(m) {
  let chosen = [], own = [];
  for (const text of m.parametered) chosen.push(oldOpenMptMacro(text));
  for (const text of m.fixed) own.push(oldOpenMptMacro(text));
  return trackerMidiMacros(m.global, [...chosen], [...own]);
}

// The letters a to f were digits, K was the channel, and X and Y stood for the parameter.
export function oldOpenMptMacro(text) {
  let made = '';
  for (let i = 0; i < text.length; i++) {
    let c = text[i];
    let digit = 'abcdef'.indexOf(c);
    made += digit >= 0 ? 'ABCDEF'[digit] : c === 'K' || c === 'k' ? 'c' : c === 'X' || c === 'x' || c === 'Y' || c === 'y' ? 'z' : c;
  }

  return made;
}

  // ---- Cells ----

export function oldOpenMptCells(d, v, it, xm, compatible) {
  let changed = 0, instruments = d.profile.instrumentMode || !it ? d.instruments.length : 0;
  let tremor = d.profile.quirks.bits[Quirk.ItTremor] !== 0 && !d.profile.oldEffects;
  for (let n = 0; n < d.patterns.length; n++) {
    let p = d.patterns[n];
    let cells = [...p.cells];
    for (let i = 0; i < cells.length; i++) {
      if (trackerNoteIsParameter(cells[i].note)) continue;
      let c = cells[i];
      if (it) c = oldOpenMptCellOfIt(c, v, compatible, instruments, tremor);
      else if (xm) c = oldOpenMptCellOfXm(c, v, compatible);
      else if (v < 0x01190000 && c.effect === TrackerEffect.GlobalVolume && c.param > 64) c = ({ ...c, param: 64 });
      if (v < 0x01200000) oldOpenMptDelays(cells, i - i % p.channels, i, c, compatible && xm && v >= 0x01180000);
      cells[i] = oldOpenMptCombined(c, v, d.profile.format);
    }

    let found = 0;
    for (let i = 0; i < cells.length; i++) {
      if (!same(cells[i], p.cells[i])) found++;
    }

    if (found > 0) d.patterns[n] = ({ ...p, cells: [...cells] });
    changed += found;
  }

  return changed;
}

export function oldOpenMptCellOfIt(c, v, compatible, instruments, tremor) {
  // the vibrato of the volume column was a speed, and IT has only one for the depth
  if (v <= 0x01170254 && c.volumeCommand === VolumeCommand.VibratoDepth && c.volume > 0) {
    let vibrato = (c.effect === TrackerEffect.Vibrato || c.effect === TrackerEffect.FineVibrato) && c.param < 16;
    if (c.effect === TrackerEffect.None) c = ({ ...c, effect: TrackerEffect.Vibrato, param: ((c.volume * 16) & 65535) });
    else if (vibrato) c = ({ ...c, param: ((c.param | (c.volume * 16)) & 65535) });
    c = ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 });
  }

  let plain = !compatible && v < 0x01200000;
  if (v < 0x01170302 || plain) {
    if (c.effect === TrackerEffect.GlobalVolume && c.param > 128) c = ({ ...c, param: 128 });
    else if (c.effect === TrackerEffect.S3mExtended && c.param === 0xC0) c = ({ ...c, note: TrackerNote.Cut, effect: TrackerEffect.None,
      param: 0 });
    else if (c.effect === TrackerEffect.S3mExtended && c.param === 0xD0) c = ({ ...c, effect: TrackerEffect.None, param: 0 });
  }

  // a slide with two halves did something, where IT ignores it
  let slide = c.effect === TrackerEffect.VolumeSlide || c.effect === TrackerEffect.VibratoVolumeSlide
    || c.effect === TrackerEffect.TonePortamentoVolumeSlide || c.effect === TrackerEffect.PanningSlide;
  let wide = v < 0x01200000 && (c.effect === TrackerEffect.GlobalVolumeSlide || c.effect === TrackerEffect.ChannelVolumeSlide);
  let low = c.param & 15, high = c.param & 0xF0;
  if (((slide && (v < 0x01180000 || plain)) || (v < 0x01200000 && wide)) && low !== 0 && low !== 15 && high !== 0 && high !== 0xF0) {
    c = ({ ...c, param: ((c.effect === TrackerEffect.GlobalVolumeSlide ? high : low) & 65535) });
  }

  // an instrument that is not there stopped the sample
  if (v < 0x01220104 && v !== 0x01220000 && instruments > 0 && c.instrument > instruments && !compatible) c = ({ ...c,
    volumeCommand: VolumeCommand.Volume, volume: 0 });
  if (c.effect === TrackerEffect.Tremor && c.param === 0x11 && v < 0x01291202 && tremor) c = ({ ...c, param: 0 });
  return c;
}

export function oldOpenMptCellOfXm(c, v, compatible) {
  if (((v >= 0x01170302 && compatible) || v >= 0x01200000) && v < 0x01240202 && c.effect === TrackerEffect.GlobalVolume && c.param > 64) {
    c = ({ ...c, effect: TrackerEffect.None, param: 0 });
  }

  let glide = c.volumeCommand === VolumeCommand.TonePortamento;
  if ((v < 0x01190000 || (!compatible && v < 0x01200000)) && c.effect === TrackerEffect.Offset && glide) c = ({ ...c,
    effect: TrackerEffect.None, param: 0 });
  if (v < 0x01200110 && glide && c.effect === TrackerEffect.TonePortamento && (c.volume !== 0 || compatible) && c.param !== 0) {
    c = ({ ...c, volumeCommand: VolumeCommand.None, volume: 0, param: (Math.min(c.param + c.volume * 16, 255) & 65535) });
  }

  return v < 0x01220709 && c.effect === TrackerEffect.Speed && c.param === 0 ? ({ ...c, effect: TrackerEffect.None }) : c;
}

// Of more delays of a pattern in one row only the last one counted: the ones to the left of it go out.
export function oldOpenMptDelays(cells, from, to, c, ignoresX) {
  let kind = c.param & 0xF0;
  if ((c.effect === TrackerEffect.S3mExtended || (c.effect === TrackerEffect.ExtraFinePortamento && !ignoresX)) && kind === 0x60) {
    for (let i = from; i < to; i++) {
      if ((cells[i].effect === TrackerEffect.S3mExtended || cells[i].effect === TrackerEffect.ExtraFinePortamento)
        && (cells[i].param & 0xF0) === 0x60) cells[i] = oldOpenMptWithout(cells[i]);
    }
  }

  if (c.effect !== TrackerEffect.S3mExtended || kind !== 0xE0) return;
  for (let i = from; i < to; i++) {
    if (cells[i].effect === TrackerEffect.S3mExtended && (cells[i].param & 0xF0) === 0xE0) cells[i] = oldOpenMptWithout(cells[i]);
  }
}

export function oldOpenMptWithout(c) { return ({ ...c, effect: TrackerEffect.None, param: 0 }); }

// Commands in both columns that work together today.
export function oldOpenMptCombined(c, v, format) {
  if (c.volumeCommand === VolumeCommand.VibratoDepth && v < 0x01270037 && v !== 0x01270000) {
    let vibrato = c.effect === TrackerEffect.Vibrato || c.effect === TrackerEffect.FineVibrato;
    if (c.effect === TrackerEffect.VibratoVolumeSlide && c.volume > 0) {
      c = ({ ...c, effect: TrackerEffect.VolumeSlide });
    } else if (vibrato && (c.param & 15) === 0) {
      c = ({ ...c, effect: TrackerEffect.Vibrato, param: ((c.param | (c.volume & 15)) & 65535), volumeCommand: VolumeCommand.None,
        volume: 0 });
    } else if (vibrato || c.effect === TrackerEffect.VibratoVolumeSlide) {
      c = ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 });
    }
  }

  // OpenMPT once wrote its cue points into the volume column of IT files
  if (format === TrackerFormat.It && c.volumeCommand === VolumeCommand.Raw
    && c.volume >= 223 && c.volume <= 232 && c.effect === TrackerEffect.None) {
    return ({ ...c, effect: TrackerEffect.Offset, param: (((c.volume - 223) * 8) & 65535), volumeCommand: VolumeCommand.None,
      volume: 0 });
  }

  if (c.volumeCommand !== VolumeCommand.Cue || c.effect !== TrackerEffect.Offset || v >= 0x01300014) return c;
  return c.param !== 0 || c.volume === 0 ? ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 }) : oldOpenMptWithout(c);
}

  // ---- Rules ----

export function oldOpenMptRules(d, v, it, xm, compatible) {
  if (compatible && it && v < 0x01260000) {
    for (let i = 0; i < OldOpenMpt.ItSince.length; i += 2) {
      oldOpenMptOn(d, OldOpenMpt.ItSince[i], v >= OldOpenMpt.ItSince[i + 1] || v === (OldOpenMpt.ItSince[i + 1] & 0x7FFF0000));
    }
  } else if (compatible && xm && v < 0x01260000) {
    for (let i = 0; i < OldOpenMpt.XmSince.length; i += 2) oldOpenMptOn(d, OldOpenMpt.XmSince[i], v >= OldOpenMpt.XmSince[i + 1]);
  }

  let later = it ? OldOpenMpt.ItLater : xm ? OldOpenMpt.XmLater : OldOpenMpt.S3mLater;
  for (let i = 0; i < later.length; i += 2) {
    // an IT file for other programs says 1.32 and no more: that counts as all of 1.32
    if (v < later[i + 1] && (!it || v !== (later[i + 1] & 0x7FFF0000))) oldOpenMptOn(d, later[i], false);
  }

  if (xm && v < 0x01190000) oldOpenMptOn(d, Quirk.Ft2NoteDelayWithoutInstr, true);
  if (v >= 0x01270027 && v < 0x01270049) {
    // for a while five rules had the numbers of five others
    for (let i = 0; i < 5; i++) {
      oldOpenMptOn(d, Quirk.Ft2NoteOffFlags + i, d.profile.quirks.bits[Quirk.St3NoMutedChannels + i] !== 0);
      oldOpenMptOn(d, Quirk.St3NoMutedChannels + i, false);
    }
  }

  if (v < 0x01170000) oldOpenMptOn(d, Quirk.TempoClamp, true);
  else if (v <= 0x01200103 && v !== 0x01200000) oldOpenMptOn(d, Quirk.SlidesAtSpeed1, true);
  if (d.profile.pitch === PitchLaw.ItLinear || d.profile.pitch === PitchLaw.Ft2Linear) {
    if (v < 0x01240000) oldOpenMptOn(d, Quirk.PeriodsAreHertz, false);
    else if (v < 0x01260000 && it) oldOpenMptOn(d, Quirk.PeriodsAreHertz, true);
  } else if (v < 0x01300036 && v !== 0x01300000) {
    oldOpenMptOn(d, Quirk.PeriodsAreHertz, false);
  }

  if (!(d.profile.quirks.bits[Quirk.ItEnvelopePosition] !== 0) || v < 0x01230102 || v >= 0x01280043) return;
  for (const ins of d.instruments) {
    let e = ins.volumeEnvelope;
    if (e.releaseNode === null || e.sustain === null || e.releaseNode <= e.sustain.end) continue;
    oldOpenMptOn(d, Quirk.ReleaseNodePastSustainBug, true);
    return;
  }
}

export function oldOpenMptFm(d, v, s3m) {
  let any = false;
  for (const s of d.samples) any |= s.opl !== null;
  if (!any || (!s3m && d.profile.format !== TrackerFormat.Mptm)) return;
  if (!s3m && d.instruments.length > 0 && v >= 0x01280020 && v <= 0x01290055) oldOpenMptOn(d, Quirk.OplNoResetAtEnvelopeEnd, true);
  if (v <= 0x01300034 && v !== 0x01300000) oldOpenMptOn(d, Quirk.OplOffOnNote, false);
  if (!s3m) oldOpenMptOn(d, Quirk.OplRealRetrig, false);
  else if (v < 0x01290000) oldOpenMptOn(d, Quirk.OplRealRetrig, true);
}

export function oldOpenMptPlugins(d, v) {
  if (d.plugins.length > 0 && v < 0x01310009) oldOpenMptOn(d, Quirk.PluginIgnoreTonePortamento, true);
  if (d.plugins.length > 0 && v < 0x01300054) {
    for (const ins of d.instruments) {
      if (ins.midiProgram === 1 || ins.midiBank === 1) oldOpenMptOn(d, Quirk.PluginDefaultProgramAndBank1, true);
    }
  }

  for (let i = 0; i < d.plugins.length; i++) {
    let p = d.plugins[i];
    if (p.magic === TrackerPluginK.Vst2 && v >= 0x01170000 && v < 0x01320030) oldOpenMptOn(d, Quirk.LegacyPpqPos, true);
    if (p.magic === TrackerPluginK.Vst2 && v < 0x01320011) oldOpenMptOn(d, Quirk.PluginInstrumentMix, true);
    if (p.magic === TrackerPluginK.Vst2 && v < 0x01320038) oldOpenMptOn(d, Quirk.LegacyPluginNnaBehaviour, true);

    if (v < 0x01270000 || v >= 0x01300600 || p.magic !== TrackerPluginK.Dmo) continue;

    // the flanger was a chorus with other delays; the name of its library says so to the effect
    if (p.id === 0xEFCA3D92 && p.data.length === 32 && v >= 0x01270042 && v < 0x01300046) d.plugins[i] = ({ ...p,
      library: TrackerPluginK.OldFlanger });

    // the delays of the echo were a millisecond longer
    if (p.id !== 0xEF3E932C || p.data.length !== 24) continue;
    let w = new ByteWriter();
    let b = new Bytes(p.data.slice());
    w.put(b.take(0, 12));
    for (let at = 12; at < 20; at += 4) w.f32(oldOpenMptLessDelay(b.f32(at)));
    w.put(b.take(20, 4));
    d.plugins[i] = ({ ...p, data: w.toArray() });
  }
}

export function oldOpenMptLessDelay(delay) { return Number.isNaN(delay) ? 0 : Math.min(1.0, Math.max(0.0,
  Math.fround((Math.fround((Math.fround((Math.fround(delay) * 2000.0)) - 1.0)) / 1999.0)))); }
