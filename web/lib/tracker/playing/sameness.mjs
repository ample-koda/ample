// The twin of src/Ample.Tracker/Playing/Sameness.cs: the same names, the same order of work, the same bits.
import { same } from '../base.mjs';
import { TrackerEffect } from '../model/cell.mjs';
import { ModuleDifference, moduleDifferenceFind } from '../model/difference.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { optionRulesText } from './option-rules.mjs';
import { PluginChase } from './plugin-chase.mjs';
import { rowWalkAll } from './row-walk.mjs';
import { Score } from './score.mjs';

// Until where two versions of a song are the same: an editor goes on from a state of the version before.

// Plans do not change, so two of them are compared once (only here: the C# side keeps nothing).
const known = new WeakMap();
export function samenessKnown(before, after, frame) {
  if (!known.has(after)) known.set(after, new WeakMap());
  known.get(after).set(before, frame);
  return frame;
}

// The first frame whose sound or state may differ; long.MaxValue when none does.
export function samenessUntil(before, after) {
  if (before === after) return Number.MAX_SAFE_INTEGER;
  return known.get(after)?.get(before) ?? samenessKnown(before, after, samenessFind(before, after));
}

function samenessFind(before, after) {
  if (optionRulesText(before.options) !== optionRulesText(after.options)) return 0;
  let a = before.score ?? new Score(before.module, before.options, TrackerLimitsK.Default);
  let b = after.score ?? new Score(after.module, after.options, TrackerLimitsK.Default);
  if (a.voices !== b.voices || a.channels !== b.channels || a.hasOpl !== b.hasOpl
    || a.hasPaula !== b.hasPaula || a.amiga !== b.amiga) return 0;
  let sounds = new Array(Math.max(Math.max(a.samples.length, b.samples.length), Math.max(a.instruments.length,
    b.instruments.length))).fill(false);
  if (!samenessFindChanges(a, b, sounds)) return 0;
  let same = samenessWalkRows(before, after, a, b, sounds);
  for (const note of before.options.notes) {
    if (note.cell.instrument > 0 && note.cell.instrument < sounds.length && sounds[note.cell.instrument]) return Math.min(same,
      note.frame);
  }

  return same;
}

// Marks the numbers in the instrument column whose sound differs. False when something differs that holds for the whole song.
export function samenessFindChanges(a, b, sounds) {
  if (a.samples.length !== b.samples.length || a.instruments.length !== b.instruments.length
    || a.byInstruments !== b.byInstruments) return false;
  if (a.firstSpeed !== b.firstSpeed || a.firstTempo !== b.firstTempo || !samenessSame(a.chase, b.chase)
    || !PluginChase.same(a.plugChase, b.plugChase)) return false;
  let samples = new Array(a.samples.length).fill(false);
  let changes = moduleDifferenceFind(a.module, b.module);
  if (changes.length >= ModuleDifference.Most) return false;
  for (const change of changes) {
    let what = change.what;
    if (change.place.pattern >= 0 || change.place.sequence >= 0 || what.startsWith('number of patterns')) continue;
    if (samenessIsText(what)) continue;
    let number = samenessNumberIn(what);
    if (what.startsWith('sample ') && number < samples.length) samples[number] = true;
    else if (what.startsWith('instrument ') && number < sounds.length) sounds[number] = true;
    else return false;
  }

  for (let i = 1; i < samples.length; i++) {
    if (!samples[i] && !(a.samples[i].source === b.samples[i].source)) samples[i] = !samenessSameSample(a.samples[i].source,
      b.samples[i].source);
    if (samples[i] && !a.byInstruments && i < sounds.length) sounds[i] = true;
  }

  for (let i = 1; i < a.instruments.length && a.byInstruments; i++) {
    let one = a.instruments[i].source, two = b.instruments[i].source;
    if (!(one === two) && !same(one.map, two.map)) sounds[i] = true;
    for (const entry of one.map) {
      if (entry.sample > 0 && entry.sample < samples.length && samples[entry.sample]) sounds[i] = true;
    }
  }

  return true;
}

export function samenessSameSample(a, b) { return a.frames === b.frames
  && a.channels === b.channels && a.encoding === b.encoding && a.volume === b.volume
  && a.globalVolume === b.globalVolume && a.c5Rate === b.c5Rate && same(a.data, b.data); }

// Texts and notes about the file, which nobody hears.
export function samenessIsText(what) {
  if (what === 'title' || what === 'artist' || what === 'message'
    || what === 'made with' || what === 'saved with' || what === 'raw periods' || what === 'MIDI mappings') return true;
  if (what.startsWith('edit history') || what.startsWith('number of edit history')) return true;
  if (what.startsWith('kept chunk') || what.startsWith('number of kept chunks')) return true;
  if (!what.startsWith('sample ') && !what.startsWith('instrument ')) return false;
  return what.endsWith(': name') || what.endsWith(': file name')
    || what.endsWith(': cue points') || what.endsWith(': external file')
    || what.endsWith(': way it is stored') || what.endsWith(': type byte');
}

// The first number in a text.
export function samenessNumberIn(text) {
  let at = 0, number = 0;
  while (at < text.length && (text[at] < '0' || text[at] > '9')) at++;
  while (at < text.length && text[at] >= '0' && text[at] <= '9' && number < 100000) {
    number = number * 10 + (text[at].charCodeAt(0) - '0'.charCodeAt(0));
    at++;
  }

  return number;
}

export function samenessSame(a, b) {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) {
    if (a[i] !== b[i]) return false;
  }

  return true;
}

// Walks both songs row by row.
export function samenessWalkRows(before, after, a, b, sounds) {
  if (!before.options.playPatterns) {
    return before.songFrames === after.songFrames ? Number.MAX_SAFE_INTEGER : Math.min(before.songFrames, after.songFrames);
  }
  let one = rowWalkAll(a, before, null), two = rowWalkAll(b, after, null);
  let rows = Math.min(one.length, two.length);
  for (let i = 0; i < rows; i++) {
    let x = one[i], y = two[i];

    // the row before has already chosen where the song goes, and a delay may have read the row after it
    let back = i > 0 ? one[i - 1].frame : 0;
    if (x.frame !== y.frame || x.order !== y.order || x.row !== y.row
      || x.pass !== y.pass || x.speed !== y.speed || x.tempoTenThousandths !== y.tempoTenThousandths) return back;
    let p = a.module.patterns[x.pattern], q = b.module.patterns[y.pattern];
    if (p.rows !== q.rows || p.rowsPerBeat !== q.rowsPerBeat || !same(p.swing, q.swing)) return back;
    if (!samenessSameRow(p, q, x.row)) return back;
    if (samenessHasNumber(p, x.row, sounds)) return x.frame;
  }

  if (one.length === two.length && before.songFrames === after.songFrames && before.end === after.end) return Number.MAX_SAFE_INTEGER;
  return rows > 0 ? one[rows - 1].frame : 0;
}

// Whether two patterns have the same cells in a row, and in the rows below that only extend its parameters.
export function samenessSameRow(p, q, row) {
  if (p.channels !== q.channels) return false;
  for (let r = row; r < p.rows; r++) {
    let more = false;
    for (let c = 0; c < p.channels; c++) {
      let x = p.cells[r * p.channels + c], y = q.cells[r * q.channels + c];
      let longer = x.effect === TrackerEffect.ParameterExtension || y.effect === TrackerEffect.ParameterExtension;
      if (!same(x, y) && (r === row || longer)) return false;
      more = more || (r > row && longer);
    }

    if (r > row && !more) return true;
  }

  return true;
}

export function samenessHasNumber(pattern, row, sounds) {
  for (let c = 0; c < pattern.channels; c++) {
    let number = pattern.cells[row * pattern.channels + c].instrument;
    if (number < sounds.length && sounds[number]) return true;
  }

  return false;
}
