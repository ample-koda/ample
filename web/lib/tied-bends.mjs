// How the bends of notes are read (twin of TiedBends.cs). In a song that is not in 4/4 the bend of a note of a midi-clip lies on its note from ample 4 on; up to 0.3.1 it counted
// four quarters in every bar. And the bend of a note over a bar line. Such a note is written as tied pieces with the same ;bend=. Up to 0.3.1 every piece glided from its own
// pitch; from ample 4 pieces of one tie that follow each other and have the same bend are one glide over the whole note. A piece with another bend starts again.
// `bends ample-legacy-v0.3.1` keeps the old reading in a midi-clip or a sequencer. Both read spec-tests/nectar/tied-bends.json. Pure, no DOM.

import { barBeats } from './meter.mjs';

/** TiedBends.Legacy: the word of the old reading. */
export const BENDS_LEGACY = 'ample-legacy-v0.3.1';
const SLACK = 2;   // millionths of a beat that two rounded times can be apart

const word = (text) => String(text ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().toLowerCase();

/** Whether a block joins the bend of tied pieces, and has every bend on its note. Its params went through the steps of its version (ample-steps.mjs), so an older block already carries the word. */
export const joinsBends = (params) => word(params?.bends) !== BENDS_LEGACY;

const isExpression = (text) => /^([A-Za-z(]|__c_|[^"]*"\.[A-Za-z_])/.test(text);

/** TiedBends.MayHave without the song: false only for notes in the text without a tied bend. */
export function mayHaveTiedBend(type, params) {
  // a note with a bend and a tie: ;tie=, or the ninth field of a note with a channel
  const both = (text) => text.split(/[\s"]+/).some((n) => n.includes('bend=') && (n.includes('tie=') || n.split(';')[0].split(':').length >= 9));
  // a row that begins with = makes its notes, and cuts and ties them at a bar line, also without a step
  if (type === 'sequencer') { const rows = String(params?.sequence ?? ''); return rows.trim() === '' || both(rows) || (rows.includes('bend') && /\s=/.test(rows)); }
  if (type !== 'midi-clip') return false;
  if (params?.file !== undefined || params?.['notes-file'] !== undefined) return true;
  const notes = word(params?.notes);
  return isExpression(notes) || both(notes);
}

/** TiedBends.MayBend: whether a midi-clip can hold a note with a bend, tied or not; true also when it does not tell. */
export function mayBend(type, params) {
  if (type !== 'midi-clip') return false;
  if (params?.file !== undefined || params?.['notes-file'] !== undefined) return true;
  const notes = word(params?.notes);
  return isExpression(notes) || notes.includes('bend=');
}

/** The step from ample 3 (TiedBends.KeepLegacy): the word of the old reading into a block that may hold a tied bend, or outside 4/4 any bend, and says nothing. */
export const keepTiedBendsLegacy = (type, params, beats = barBeats()) => (
  params.bends === undefined && (mayHaveTiedBend(type, params) || (beats !== 4 && mayBend(type, params))) ? { ...params, bends: BENDS_LEGACY } : params);

const part = (ticks, whole) => Math.round((ticks / whole) * 1e9) / 1e9;

/**
 * The part of the bend that every piece plays, 0 to 1 is the whole of it: a Map from the row to { from, to }, with only the pieces of a joined bend in it.
 * rows: all notes of the text as `absolute(model)` gives them.
 */
export function bendParts(rows, ppq) {
  const parts = new Map(), runs = [], open = new Map();
  for (const row of rows.filter((r) => r.tie !== undefined && r.bend).sort((a, b) => a.at - b.at)) {
    const voice = `${row.tie}:${row.pitch}:${row.channel ?? 0}:${row.bank ?? 0}:${row.program ?? 0}`;
    let last = open.get(voice);
    if (!last || last.run.at(-1).bend !== row.bend || Math.abs(last.end - row.at) * 1e6 > SLACK * ppq) { last = { run: [] }; runs.push(last.run); }
    last.run.push(row);
    open.set(voice, { run: last.run, end: row.at + row.length });
  }
  for (const run of runs) {
    if (run.length < 2) continue;
    const whole = run.reduce((sum, row) => sum + row.length, 0);
    let before = 0;
    for (const row of run) { parts.set(row, { from: part(before, whole), to: part(before + row.length, whole) }); before += row.length; }
  }
  return parts;
}
