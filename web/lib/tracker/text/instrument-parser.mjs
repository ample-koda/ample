// The twin of src/Ample.Tracker/Text/InstrumentParser.cs: the same names, the same order of work, the same bits.
import { numInt } from '../foundations/num.mjs';
import { TrackerNote } from '../model/cell.mjs';
import { TrackerSeverity } from '../model/enums.mjs';
import { FilterMode, TrackerInstrumentK, envelopePoint, envelopeRange, noteMapEntry, trackerEnvelope, trackerInstrument } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { cellTextNoteOf } from './cell-text.mjs';
import { WordKind } from './lexer.mjs';
import { sectionParserHeading } from './section-parser.mjs';
import { SongValue } from './section-result.mjs';
import { TextWords } from './text-words.mjs';

// Reads an instrument.

// Reads everything behind the first word.
export function instrumentParserRead(c, r) {
  let i = trackerInstrument({ name: sectionParserHeading(c, r, 'instrument', 1, ModelLimits.Instruments) });
  let map = null;
  if (!c.open('An instrument')) {
    r.instrument = i;
    return;
  }

  while (c.inside()) {
    if (c.takeIf('map')) {
      if (map === null) {
        map = new Array(TrackerInstrumentK.Keys).fill(null);
        for (let k = 0; k < map.length; k++) map[k] = noteMapEntry(((k + 1) & 255), 0);
      }

      instrumentParserMap(c, r, map);
    } else if (c.takeIf('volume-envelope')) i = ({ ...i, volumeEnvelope: instrumentParserEnvelope(c, 0, 64, false) });
    else if (c.takeIf('pan-envelope')) i = ({ ...i, panEnvelope: instrumentParserEnvelope(c, -32, 32, false) });
    else if (c.takeIf('pitch-envelope')) i = ({ ...i, pitchEnvelope: instrumentParserEnvelope(c, -32, 32, false) });
    else if (c.takeIf('filter-envelope')) i = ({ ...i, pitchEnvelope: instrumentParserEnvelope(c, -32, 32, true) });
    else if (c.takeIf('nna')) i = ({ ...i, nna: Math.max(0, c.choice('The new note action', TextWords.NewNotes)) });
    else if (c.takeIf('dct')) i = ({ ...i, dct: Math.max(0, c.choice('The duplicate check', TextWords.Checks)) });
    else if (c.takeIf('dca')) i = ({ ...i, dca: Math.max(0, c.choice('The duplicate action', TextWords.Actions)) });
    else if (c.takeIf('fadeout')) i = ({ ...i, fadeout: c.int('The fadeout', 0, 65535 * 64, 0) });
    else if (c.takeIf('volume')) i = ({ ...i, globalVolume: c.int('The volume of an instrument', 0, 128, 128) });
    else if (c.takeIf('pan')) i = ({ ...i, pan: c.int('The pan', 0, 256, 128) });
    else if (c.takeIf('filter')) i = instrumentParserFilter(c, i);
    else if (c.takeIf('random')) i = instrumentParserRandoms(c, i);
    else if (c.takeIf('pitch-pan')) {
      i = ({ ...i, pitchPanSeparation: c.int('The pitch-pan', -32, 32, 0) });
      if (c.takeIf('center')) i = ({ ...i, pitchPanCenter: instrumentParserNote(c, TrackerNote.Middle) });
    } else if (c.takeIf('plugin')) i = ({ ...i, plugin: c.int('The plugin', 0, ModelLimits.Plugins, 0) });
    else if (c.takeIf('velocity')) {
      i = ({ ...i, velocityStyle: Math.max(0, c.choice('The velocity', TextWords.Velocities)) });
    } else if (c.takeIf('plugin-volume')) {
      i = ({ ...i, volumeStyle: Math.max(0, c.choice('The plugin volume', TextWords.PluginVolumes)) });
    } else if (c.takeIf('midi')) i = instrumentParserMidi(c, i);
    else if (c.takeIf('ramp')) i = ({ ...i, volumeRamp: (c.int('The ramp', 0, 65535, 0) & 65535) });
    else if (c.takeIf('resampling')) {
      i = ({ ...i, resampling: Math.max(0, c.choice('The resampling', TextWords.Resamplings)) });
    } else if (c.takeIf('tuning')) i = ({ ...i, tuning: c.int('The tuning', 1, ModelLimits.Tunings, 1) });
    else if (c.takeIf('lock-tempo')) {
      i = ({ ...i, lockTempo: (Math.floor(c.number('The tempo', 0, 6553.9999, 0) * 10000 + 0.5) | 0) });
    } else if (c.takeIf('file-name')) i = ({ ...i, fileName: c.text('The file name') });
    else if (c.takeIf('xm-type')) i = ({ ...i, xmTypeByte: (c.int('The XM type', 0, 255, 0) & 255) });
    else c.unknown('instrument');
  }

  r.instrument = map === null ? i : ({ ...i, map: [...map] });
}

// A note by its name; reported when it is none.
export function instrumentParserNote(c, otherwise) {
  let w = c.take();
  let note = cellTextNoteOf(w.value);
  if (note >= 1 && note <= 120) return note;
  c.error('AMP7003', `${w.value} is no note from C-0 to B-9.`, w);
  return otherwise;
}

export function instrumentParserMap(c, r, map) {
  let w = c.take();
  let dots = w.value.indexOf('..');
  let from = cellTextNoteOf(dots > 0 ? w.value.slice(0, dots) : w.value), to = dots > 0 ? cellTextNoteOf(w.value.slice(dots + 2,
    dots + 2 + (w.value.length - dots - 2))) : from;
  if (from < 1 || from > 120 || to < from || to > 120) {
    c.error('AMP7003', `${w.value} is no note or range of notes such as C-3..B-5.`, w);
    c.skipLine();
    return;
  }

  if (!c.takeKind(WordKind.Equals)) c.error('AMP7003', 'Behind the keys comes = and the number of a sample.', c.peek);
  let at = c.peek;
  let sample = c.int('The sample', 0, ModelLimits.Samples, 0), fixedNote = 0, up = 0;
  if (c.takeIf('note')) fixedNote = instrumentParserNote(c, 0);
  else if (c.takeIf('transpose')) up = c.int('The transpose', -119, 119, 0);
  for (let k = from - 1; k < to; k++) {
    map[k] = noteMapEntry(((fixedNote > 0 ? fixedNote : Math.min(120, Math.max(1, k + 1 + up))) & 255), (sample & 65535));
  }
  if (sample > 0) r.uses.push(new SongValue('sample', sample, '', at));
}

export function instrumentParserEnvelope(c, low, high, filter) {
  let e = trackerEnvelope({ isFilter: filter });
  while (!c.done && c.peek.kind !== WordKind.Open) {
    if (c.takeIf('on')) e = ({ ...e, on: true });
    else if (c.takeIf('carry')) e = ({ ...e, carry: true });
    else if (c.takeIf('loop')) e = ({ ...e, loop: instrumentParserPoints(c, 'The loop of an envelope') });
    else if (c.takeIf('sustain')) e = ({ ...e, sustain: instrumentParserPoints(c, 'The sustain loop of an envelope') });
    else if (c.takeIf('release')) e = ({ ...e, releaseNode: c.int('The release point', 0, ModelLimits.Points - 1, 0) });
    else c.unknown('instrument');
  }

  let at = c.peek;
  let points = [];
  if (!c.open('An envelope')) return e;
  while (c.inside()) {
    let w = c.take();
    let colon = w.value.indexOf(':');
    let tick = colon > 0 ? numInt(w.value.slice(0, colon), -1) : -1, value = colon > 0 ? numInt(w.value.slice(colon + 1,
      colon + 1 + (w.value.length - colon - 1)), -999) : -999;
    if (tick < 0 || tick > 65535 || value < low || value > high) {
      c.error('AMP7003', `A point is tick:value, with a value from ${low} to ${high}, such as 10:${high}; not ${w.value}.`, w);
      continue;
    }

    if (points.length > 0 && points[points.length - 1].tick > tick) {
      c.put('AMP7004', TrackerSeverity.Warning, `The point ${w.value} comes before the one in front of it.`, w);
    }
    points.push(envelopePoint(tick, value));
  }

  if (points.length > ModelLimits.Points) {
    c.error('AMP7030', `An envelope has at most ${ModelLimits.Points} points; here are ${points.length}.`, at);
  }
  let lost = (e.loop !== null && e.loop.end >= points.length)
    || (e.sustain !== null && e.sustain.end >= points.length) || (e.releaseNode !== null && e.releaseNode >= points.length);
  if (lost) {
    c.error('AMP7003', `The loop, sustain or release names a point that is not there: the points are 0 to ${points.length - 1}.`, at);
  }
  return ({ ...e, points: [...points] });
}

export function instrumentParserPoints(c, what) {
  let range = c.range(what, ModelLimits.Points - 1);
  return range === null ? null : envelopeRange(range[0], range[1]);
}

export function instrumentParserFilter(c, i) {
  while (true) {
    if (c.takeIf('cutoff')) i = ({ ...i, cutoff: (c.int('The cutoff', 0, 127, 127) & 255) });
    else if (c.takeIf('resonance')) i = ({ ...i, resonance: (c.int('The resonance', 0, 127, 0) & 255) });
    else if (c.takeIf('low-pass')) i = ({ ...i, filter: FilterMode.LowPass });
    else if (c.takeIf('high-pass')) i = ({ ...i, filter: FilterMode.HighPass });
    else return i;
  }
}

export function instrumentParserRandoms(c, i) {
  while (true) {
    if (c.takeIf('volume')) i = ({ ...i, randomVolume: c.int('The random volume', 0, 100, 0) });
    else if (c.takeIf('pan')) i = ({ ...i, randomPan: c.int('The random pan', 0, 64, 0) });
    else if (c.takeIf('cutoff')) i = ({ ...i, randomCutoff: c.int('The random cutoff', 0, 64, 0) });
    else if (c.takeIf('resonance')) i = ({ ...i, randomResonance: c.int('The random resonance', 0, 64, 0) });
    else return i;
  }
}

export function instrumentParserMidi(c, i) {
  while (true) {
    if (c.takeIf('channel')) i = ({ ...i, midiChannel: (c.int('The MIDI channel', 0, 17, 0) & 255) });
    else if (c.takeIf('program')) i = ({ ...i, midiProgram: (c.int('The MIDI program', 0, 128, 0) & 255) });
    else if (c.takeIf('bank')) i = ({ ...i, midiBank: (c.int('The MIDI bank', 0, 65535, 0) & 65535) });
    else if (c.takeIf('bend')) i = ({ ...i, pitchWheelDepth: c.int('The bend', -128, 255, 2) });
    else return i;
  }
}
