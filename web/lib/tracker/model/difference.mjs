// The twin of src/Ample.Tracker/Model/ModuleDifference.cs: the same names, the same order of work, the same bits.
import { same } from '../base.mjs';
import { TrackerPlaceK } from './enums.mjs';
import { Quirk, quirkNames } from './quirk.mjs';

// One thing that is not the same in two modules.
export function moduleChange(place, what) {
  return { place, what };
}

// Compares two modules field by field, for the check after writing a file and for the person who edits.
export const ModuleDifference = {
  // The most places in a list.
  Most: 200,
};

// What differs, at most 200 places. The bytes of the file and where it came from do not count.
export function moduleDifferenceFind(a, b) {
  let found = [];
  let song = TrackerPlaceK.None;
  moduleDifferenceText(found, song, 'title', a.title, b.title);
  moduleDifferenceText(found, song, 'artist', a.artist, b.artist);
  moduleDifferenceText(found, song, 'message', a.message, b.message);
  moduleDifferenceText(found, song, 'made with', a.madeWith, b.madeWith);
  moduleDifferenceText(found, song, 'saved with', a.savedWith, b.savedWith);
  moduleDifferenceProfile(found, a.profile, b.profile);
  moduleDifferenceCount(found, 'channels', a.channels.length, b.channels.length);
  for (let i = 0; i < Math.min(a.channels.length, b.channels.length); i++) {
    if (!same(a.channels[i], b.channels[i])) moduleDifferenceAdd(found, ({ ...song, channel: i + 1 }), `channel ${i + 1}`);
  }
  moduleDifferenceCount(found, 'sequences', a.sequences.length, b.sequences.length);
  for (let i = 0; i < Math.min(a.sequences.length, b.sequences.length); i++) moduleDifferenceSequence(found, i, a.sequences[i],
    b.sequences[i]);
  moduleDifferenceCount(found, 'patterns', a.patterns.length, b.patterns.length);
  for (let i = 0; i < Math.min(a.patterns.length, b.patterns.length); i++) moduleDifferencePattern(found, i, a.patterns[i],
    b.patterns[i]);
  moduleDifferenceCount(found, 'samples', a.samples.length, b.samples.length);
  for (let i = 0; i < Math.min(a.samples.length, b.samples.length); i++) moduleDifferenceSample(found, i + 1, a.samples[i], b.samples[i]);
  moduleDifferenceCount(found, 'instruments', a.instruments.length, b.instruments.length);
  for (let i = 0; i < Math.min(a.instruments.length, b.instruments.length); i++) moduleDifferenceInstrument(found, i + 1,
    a.instruments[i], b.instruments[i]);
  moduleDifferenceCount(found, 'plugins', a.plugins.length, b.plugins.length);
  for (let i = 0; i < Math.min(a.plugins.length, b.plugins.length); i++) moduleDifferencePlugin(found, a.plugins[i], b.plugins[i]);
  moduleDifferenceCount(found, 'tunings', a.tunings.length, b.tunings.length);
  for (let i = 0; i < Math.min(a.tunings.length, b.tunings.length); i++) {
    if (!moduleDifferenceSameTuning(a.tunings[i], b.tunings[i])) moduleDifferenceAdd(found, song, `tuning ${i}`);
  }
  moduleDifferenceTexts(found, 'global macro', a.macros.global, b.macros.global);
  moduleDifferenceTexts(found, 'macro SF', a.macros.parametered, b.macros.parametered);
  moduleDifferenceTexts(found, 'macro Z', a.macros.fixed, b.macros.fixed);
  moduleDifferenceTexts(found, 'edit history', a.editHistory, b.editHistory);
  if (!same(a.rawPeriods, b.rawPeriods)) moduleDifferenceAdd(found, song, 'raw periods');
  if (!same(a.midiMappings, b.midiMappings)) moduleDifferenceAdd(found, song, 'MIDI mappings');
  moduleDifferenceCount(found, 'kept chunks', a.extras.length, b.extras.length);
  for (let i = 0; i < Math.min(a.extras.length, b.extras.length); i++) {
    let x = a.extras[i], y = b.extras[i];
    if (x.id !== y.id || x.place !== y.place || x.order !== y.order || !same(x.data, y.data)) moduleDifferenceAdd(found, song,
      `kept chunk ${x.id}`);
  }

  return found;
}

export function moduleDifferenceAdd(found, place, what) {
  if (found.length < ModuleDifference.Most) found.push(moduleChange(({ ...place, field: what }), what));
}

export function moduleDifferenceText(found, place, what, a, b) {
  if (a !== b) moduleDifferenceAdd(found, place, what);
}

export function moduleDifferenceFlag(found, place, what, same) {
  if (!same) moduleDifferenceAdd(found, place, what);
}

export function moduleDifferenceCount(found, what, a, b) {
  if (a !== b) moduleDifferenceAdd(found, TrackerPlaceK.None, `number of ${what}: ${a} and ${b}`);
}

export function moduleDifferenceTexts(found, what, a, b) {
  moduleDifferenceCount(found, what, a.length, b.length);
  for (let i = 0; i < Math.min(a.length, b.length); i++) moduleDifferenceText(found, TrackerPlaceK.None, `${what} ${i}`, a[i], b[i]);
}

export function moduleDifferenceProfile(found, a, b) {
  let at = TrackerPlaceK.None;
  moduleDifferenceText(found, at, 'profile', a.name, b.name);
  moduleDifferenceFlag(found, at, 'format', a.format === b.format);
  for (let q = 0; q < Quirk.Count; q++) {
    if ((a.quirks.bits[q] !== 0) !== (b.quirks.bits[q] !== 0)) moduleDifferenceAdd(found, at, `quirk ${quirkNames()[q]}`);
  }
  moduleDifferenceFlag(found, at, 'pitch law', a.pitch === b.pitch);
  moduleDifferenceFlag(found, at, 'tempo mode', a.tempo === b.tempo);
  moduleDifferenceFlag(found, at, 'rows per beat', a.rowsPerBeat === b.rowsPerBeat && a.rowsPerMeasure === b.rowsPerMeasure);
  moduleDifferenceFlag(found, at, 'swing', same(a.swing, b.swing));
  moduleDifferenceFlag(found, at, 'mix law', a.mix === b.mix);
  moduleDifferenceFlag(found, at, 'global volume', a.globalVolume === b.globalVolume);
  moduleDifferenceFlag(found, at, 'pre-amp', a.samplePreAmp === b.samplePreAmp && a.synthPreAmp === b.synthPreAmp);
  moduleDifferenceFlag(found, at, 'pan separation', a.panSeparation === b.panSeparation);
  moduleDifferenceFlag(found, at, 'pitch wheel depth', a.pitchWheelDepth === b.pitchWheelDepth);
  moduleDifferenceFlag(found, at, 'stereo', a.stereo === b.stereo);
  moduleDifferenceFlag(found, at, 'Amiga limits', a.amigaLimits === b.amigaLimits);
  moduleDifferenceFlag(found, at, 'fast volume slides', a.fastVolumeSlides === b.fastVolumeSlides);
  moduleDifferenceFlag(found, at, 'old effects', a.oldEffects === b.oldEffects);
  moduleDifferenceFlag(found, at, 'compatible Gxx', a.compatibleGxx === b.compatibleGxx);
  moduleDifferenceFlag(found, at, 'extended filter range', a.extendedFilterRange === b.extendedFilterRange);
  moduleDifferenceFlag(found, at, 'vertical blank timing', a.vBlank === b.vBlank);
  moduleDifferenceFlag(found, at, 'instruments', a.instrumentMode === b.instrumentMode);
  moduleDifferenceFlag(found, at, 'silent notes', a.playZeroVolume === b.playZeroVolume);
  moduleDifferenceFlag(found, at, 'resampling', a.resampling === b.resampling);
  moduleDifferenceFlag(found, at, 'ramping', a.ramp === b.ramp);
}

export function moduleDifferenceSequence(found, number, a, b) {
  let at = ({ ...TrackerPlaceK.None, sequence: number });
  moduleDifferenceText(found, at, 'sequence name', a.name, b.name);
  moduleDifferenceFlag(found, at, 'restart place', a.restart === b.restart);
  moduleDifferenceFlag(found, at, 'tempo', a.tempo === b.tempo);
  moduleDifferenceFlag(found, at, 'speed', a.speed === b.speed);
  if (a.orders.length !== b.orders.length) {
    moduleDifferenceAdd(found, at, `number of orders: ${a.orders.length} and ${b.orders.length}`);
  }
  for (let i = 0; i < Math.min(a.orders.length, b.orders.length); i++) {
    if (a.orders[i] !== b.orders[i]) moduleDifferenceAdd(found, ({ ...at, order: i }), `order ${i}`);
  }
}

export function moduleDifferencePattern(found, number, a, b) {
  if (same(a, b)) return;
  let at = ({ ...TrackerPlaceK.None, pattern: number });
  moduleDifferenceText(found, at, 'pattern name', a.name, b.name);
  moduleDifferenceFlag(found, at, 'pattern colour', a.color === b.color);
  moduleDifferenceFlag(found, at, 'pattern beat', a.rowsPerBeat === b.rowsPerBeat && a.rowsPerMeasure === b.rowsPerMeasure);
  moduleDifferenceFlag(found, at, 'pattern swing', same(a.swing, b.swing));
  moduleDifferenceFlag(found, at, 'pattern is stored', a.exists === b.exists);
  if (a.rows !== b.rows || a.channels !== b.channels) {
    moduleDifferenceAdd(found, at, `pattern size: ${a.rows} x ${a.channels} and ${b.rows} x ${b.channels}`);
    return;
  }

  for (let i = 0; i < a.cells.length; i++) {
    if (!same(a.cells[i], b.cells[i])) {
      moduleDifferenceAdd(found, ({ ...at, row: Math.trunc(i / a.channels), channel: i % a.channels + 1 }), 'cell');
    }
  }
}

export function moduleDifferenceSameLoop(a, b) { return same(a, b); }

export function moduleDifferenceSample(found, number, a, b) {
  if (a === b) return;
  let at = TrackerPlaceK.None;
  let s = `sample ${number}:`;
  moduleDifferenceText(found, at, `${s} name`, a.name, b.name);
  moduleDifferenceText(found, at, `${s} file name`, a.fileName, b.fileName);
  moduleDifferenceFlag(found, at, `${s} encoding`, a.encoding === b.encoding);
  moduleDifferenceFlag(found, at, `${s} length`, a.frames === b.frames && a.channels === b.channels);
  moduleDifferenceFlag(found, at, `${s} sound`, same(a.data, b.data));
  moduleDifferenceFlag(found, at, `${s} rate`, a.c5Rate === b.c5Rate);
  moduleDifferenceFlag(found, at, `${s} relative note`, a.relativeNote === b.relativeNote);
  moduleDifferenceFlag(found, at, `${s} finetune`, a.finetune === b.finetune);
  moduleDifferenceFlag(found, at, `${s} volume`, a.volume === b.volume && a.globalVolume === b.globalVolume);
  moduleDifferenceFlag(found, at, `${s} pan`, a.pan === b.pan);
  moduleDifferenceFlag(found, at, `${s} loop`, moduleDifferenceSameLoop(a.loop, b.loop));
  moduleDifferenceFlag(found, at, `${s} sustain loop`, moduleDifferenceSameLoop(a.sustain, b.sustain));
  moduleDifferenceFlag(found, at, `${s} vibrato`, same(a.vibrato, b.vibrato));
  moduleDifferenceFlag(found, at, `${s} cue points`, same(a.cues, b.cues));
  moduleDifferenceFlag(found, at, `${s} FM patch`, a.opl === null ? b.opl === null : same(a.opl, b.opl));
  moduleDifferenceFlag(found, at, `${s} external file`, a.externalPath === b.externalPath);
  moduleDifferenceFlag(found, at, `${s} way it is stored`, same(a.source, b.source));
}

export function moduleDifferenceInstrument(found, number, a, b) {
  if (a === b) return;
  let at = TrackerPlaceK.None;
  let s = `instrument ${number}:`;
  moduleDifferenceText(found, at, `${s} name`, a.name, b.name);
  moduleDifferenceText(found, at, `${s} file name`, a.fileName, b.fileName);
  moduleDifferenceFlag(found, at, `${s} note map`, same(a.map, b.map));
  moduleDifferenceFlag(found, at, `${s} fadeout`, a.fadeout === b.fadeout);
  moduleDifferenceFlag(found, at, `${s} global volume`, a.globalVolume === b.globalVolume);
  moduleDifferenceFlag(found, at, `${s} pan`, a.pan === b.pan
    && a.pitchPanSeparation === b.pitchPanSeparation && a.pitchPanCenter === b.pitchPanCenter);
  moduleDifferenceFlag(found, at, `${s} volume envelope`, moduleDifferenceSameEnvelope(a.volumeEnvelope, b.volumeEnvelope));
  moduleDifferenceFlag(found, at, `${s} pan envelope`, moduleDifferenceSameEnvelope(a.panEnvelope, b.panEnvelope));
  moduleDifferenceFlag(found, at, `${s} pitch envelope`, moduleDifferenceSameEnvelope(a.pitchEnvelope, b.pitchEnvelope));
  moduleDifferenceFlag(found, at, `${s} new note action`, a.nna === b.nna && a.dct === b.dct && a.dca === b.dca);
  moduleDifferenceFlag(found, at, `${s} filter`, a.cutoff === b.cutoff && a.resonance === b.resonance && a.filter === b.filter);
  moduleDifferenceFlag(found, at, `${s} random`, a.randomVolume === b.randomVolume
    && a.randomPan === b.randomPan && a.randomCutoff === b.randomCutoff && a.randomResonance === b.randomResonance);
  moduleDifferenceFlag(found, at, `${s} plugin`, a.plugin === b.plugin
    && a.velocityStyle === b.velocityStyle && a.volumeStyle === b.volumeStyle);
  moduleDifferenceFlag(found, at, `${s} MIDI`, a.midiChannel === b.midiChannel
    && a.midiProgram === b.midiProgram && a.midiBank === b.midiBank && a.pitchWheelDepth === b.pitchWheelDepth);
  moduleDifferenceFlag(found, at, `${s} ramp`, a.volumeRamp === b.volumeRamp);
  moduleDifferenceFlag(found, at, `${s} resampling`, a.resampling === b.resampling);
  moduleDifferenceFlag(found, at, `${s} tuning`, a.tuning === b.tuning);
  moduleDifferenceFlag(found, at, `${s} pitch and tempo lock`, a.lockTempo === b.lockTempo);
  moduleDifferenceFlag(found, at, `${s} type byte`, a.xmTypeByte === b.xmTypeByte);
}

// Whether two envelopes are the same in everything.
export function moduleDifferenceSameEnvelope(a, b) { return a.on === b.on
  && a.carry === b.carry && a.isFilter === b.isFilter && same(a.loop, b.loop) && same(a.sustain,
  b.sustain) && a.releaseNode === b.releaseNode && same(a.points, b.points); }

export function moduleDifferencePlugin(found, a, b) {
  let at = TrackerPlaceK.None;
  let s = `plugin ${a.slot}:`;
  moduleDifferenceFlag(found, at, `${s} which plugin`, a.slot === b.slot && a.magic === b.magic && a.id === b.id);
  moduleDifferenceFlag(found, at, `${s} name`, a.name === b.name && a.library === b.library);
  moduleDifferenceFlag(found, at, `${s} routing`, a.routing === b.routing
    && a.mixMode === b.mixMode && a.gain === b.gain && a.output === b.output);
  moduleDifferenceFlag(found, at, `${s} dry and wet`, a.dryWet === b.dryWet);
  moduleDifferenceFlag(found, at, `${s} program`, a.program === b.program);
  moduleDifferenceFlag(found, at, `${s} state`, same(a.data, b.data) && same(a.reserved, b.reserved));
}

export function moduleDifferenceSameTuning(a, b) { return a.name === b.name
  && a.kind === b.kind && a.firstNote === b.firstNote && a.groupSize === b.groupSize
  && a.groupRatio === b.groupRatio && a.fineSteps === b.fineSteps && same(a.ratios, b.ratios) && same(a.noteNames, b.noteNames); }
