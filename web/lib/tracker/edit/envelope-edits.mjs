// The twin of src/Ample.Tracker/Editing/EnvelopeEdits.cs: the same names, the same order of work, the same bits.
import { editRunParsed } from './run.mjs';
import { TrackerEnvelopeK, envelopePoint, envelopeRange, trackerEnvelope } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';

// Changes the envelopes of an instrument.
export const EnvelopeEdits = {
  Names: ['volume', 'pan', 'pitch', 'filter'],
};

export function envelopeEditsGet(i, which) { return (which === 'volume'
  ? i.volumeEnvelope : which === 'pan' ? i.panEnvelope : i.pitchEnvelope); }

export function envelopeEditsKeep(state, instrument, which, e) {
  let i = state.now.instruments[instrument - 1];
  let made = (which === 'volume' ? ({ ...i, volumeEnvelope: e }) : which === 'pan' ? ({ ...i, panEnvelope: e }) : ({ ...i,
    pitchEnvelope: ({ ...e, isFilter: which === 'filter' && e.points.length > 0 }) }));
  state.setInstrument(instrument, made);
}

// Sets a whole envelope with the text behind its name; an empty text takes it away.
export function envelopeEditsSet(state, instrument, which, value) {
  let i = state.instrument(instrument);
  if (i === null || state.choice('The envelope', which, EnvelopeEdits.Names) < 0) return;
  if (value.trim().length === 0) {
    envelopeEditsKeep(state, instrument, which, TrackerEnvelopeK.None);
    return;
  }

  let r = editRunParsed(state, 'instrument', `instrument 1 {\n${which}-envelope ${value.trim()}\n}`);
  if (r !== null) envelopeEditsKeep(state, instrument, which, envelopeEditsGet(r.instrument, which));
}

// A range of points after a point came in or went; null when the point was all of it.
export function envelopeEditsFollow(range, point, by) {
  if (range === null) return null;
  let start = range.start, end = range.end;
  if (by > 0) return envelopeRange(start >= point ? start + 1 : start, end >= point ? end + 1 : end);
  if (start === point && end === point) return null;
  return envelopeRange(start > point ? start - 1 : start, end >= point ? end - 1 : end);
}

// Adds, moves or deletes one point; the loop, the sustain and the release go along with their points. A new point whose tick does not fit at
// its place goes where the tick belongs.
export function envelopeEditsPoint(state, instrument, which, action, point, tick, value) {
  let i = state.instrument(instrument);
  if (i === null || state.choice('The envelope', which, EnvelopeEdits.Names) < 0 || state.choice('The action', action, ['add', 'move',
    'delete']) < 0) return;
  let e = envelopeEditsGet(i, which);
  let points = [...e.points];
  if (point < 0 || point >= points.length + (action === 'add' ? 1 : 0)) {
    state.notThere(`point ${point} in this envelope`);
    return;
  }

  if (action === 'delete') {
    points.splice(point, 1);
    let release = e.releaseNode === null || e.releaseNode === point ? null : e.releaseNode > point ? e.releaseNode - 1 : e.releaseNode;
    // The first point stays at the start of the note.
    if (point === 0 && points.length > 0) points[0] = ({ ...points[0], tick: 0 });
    envelopeEditsKeep(state, instrument, which, points.length === 0 ? TrackerEnvelopeK.None : ({ ...e, points: [...points],
      loop: envelopeEditsFollow(e.loop, point, -1), sustain: envelopeEditsFollow(e.sustain, point, -1), releaseNode: release }));
    return;
  }

  if (action === 'add' && ((point > 0 && tick < points[point - 1].tick) || (point < points.length && tick > points[point].tick))) {
    // the tick does not fit there: the point goes where its tick belongs
    point = points.findLastIndex((p) => p.tick <= tick) + 1;
  }

  let low = point === 0 ? 0 : points[point - 1].tick, high = point
    + (action === 'add' ? 0 : 1) < points.length ? points[point + (action === 'add' ? 0 : 1)].tick : ModelLimits.EnvelopeTicks;
  if (point === 0 && action === 'move') high = 0;
  if (!state.within('The value of a point', value, which === 'volume' ? 0 : -32, which === 'volume' ? 64 : 32)) return;
  if (!state.within('The tick of this point', tick, low, high)) return;
  if (action === 'move') {
    points[point] = envelopePoint(tick, value);
    envelopeEditsKeep(state, instrument, which, ({ ...e, points: [...points] }));
    return;
  }

  if (points.length >= ModelLimits.Points) {
    state.over(`An envelope has at most ${ModelLimits.Points} points.`);
    return;
  }

  points.splice(point, 0, envelopePoint(tick, value));
  let node = e.releaseNode !== null && e.releaseNode >= point ? e.releaseNode + 1 : e.releaseNode;
  envelopeEditsKeep(state, instrument, which, ({ ...e, points: [...points], loop: envelopeEditsFollow(e.loop, point, 1),
    sustain: envelopeEditsFollow(e.sustain, point, 1), releaseNode: node, on: e.on || e.points.length === 0 }));
}

// Makes an envelope of a rise, a fall to a level that is held, and a release, in ticks.
export function envelopeEditsShape(state, instrument, which, attack, decay, sustain, release) {
  let i = state.instrument(instrument);
  if (i === null || state.choice('The envelope', which, EnvelopeEdits.Names) < 0) return;
  let volume = which === 'volume';
  let low = volume ? 0 : -32, high = volume ? 64 : 32, rest = volume ? 0 : which === 'filter' ? -32 : 0;
  if (!state.within('The attack', attack, 0, 5000) || !state.within('The decay', decay, 0, 5000) || !state.within('The release',
    release, 0, 5000)) return;
  if (!state.within('The level', sustain, low, high)) return;
  let points = [];
  if (attack > 0) points.push(envelopePoint(0, rest));
  points.push(envelopePoint(attack, high));
  if (decay > 0 || sustain !== high) points.push(envelopePoint(attack + Math.max(1, decay), sustain));
  let held = points.length - 1;
  points.push(envelopePoint(points[held].tick + Math.max(1, release), rest));
  envelopeEditsKeep(state, instrument, which, trackerEnvelope({ points: [...points], on: true, sustain: envelopeRange(held, held) }));
}
