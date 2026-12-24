// What a person fills in to find and replace cells, a box per column: empty for anything, a value, a range (C-4..B-4, 1..4, v20..40, A00..A0F), or a letter alone
// (v, G, S8). The twin of src/Ample.Serendipity/Tracker/TrackerFindText.cs.
import { TrackerEffect, VolumeCommand, trackerNoteIsParameter } from '../tracker/model/cell.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';
import { cellWords, isEmptyCell, readWords } from './cells.mjs';

const whole = (text, most) => (/^\d+$/.test(text) && Number(text) <= most ? Number(text) : null);
const hex = (text) => (/^[0-9a-fA-F]{1,2}$/.test(text) ? parseInt(text, 16) : null);

function ends(text) {
  const trimmed = (text ?? '').trim(), dots = trimmed.indexOf('..');
  return dots <= 0 || trimmed === '...' ? [trimmed, trimmed] : [trimmed.slice(0, dots).trim(), trimmed.slice(dots + 2).trim()];
}

// the fields that are not filled in are not in the object: the JSON of the command has no nulls
const filled = (fields) => Object.fromEntries(Object.entries(fields).filter(([, v]) => v !== null));

/** Reads what to find: { find, problem }. */
export function readFind(note = '', instrument = '', volume = '', effect = '') {
  const f = {
    noteFrom: null, noteTo: null, instrumentFrom: null, instrumentTo: null, volumeLetter: null, volumeFrom: null, volumeTo: null, effectLetter: null,
    paramFrom: null, paramTo: null,
  };
  let problem = null, [low, high] = ends(note);
  if (low === '*') [low, high] = ['C-0', 'B-9'];
  if (low !== '') {
    if (cellCodec.noteOf(low) < 0 || cellCodec.noteOf(high) < 0) problem = `"${note.trim()}" is no note. Write C-5, a range C-4..B-4, ===, or * for any note.`;
    [f.noteFrom, f.noteTo] = [low.toUpperCase(), high.toUpperCase()];
  }
  [low, high] = ends(instrument);
  if (low === '*') [low, high] = ['1', '255'];
  if (low !== '' && !problem) {
    [f.instrumentFrom, f.instrumentTo] = [whole(low, 255), whole(high, 255)];
    if (f.instrumentFrom === null || f.instrumentTo === null || f.instrumentTo < f.instrumentFrom) {
      problem = `"${instrument.trim()}" is no instrument. Write 5, a range 1..4, or * for any.`;
    }
  }
  [low, high] = ends(volume);
  if (low !== '' && !problem) {
    const letter = low[0].toLowerCase();
    f.volumeLetter = letter;
    if (low.length > 1) {
      f.volumeFrom = whole(low.slice(1), 99);
      while (high !== '' && high[0].toLowerCase() === letter) high = high.slice(1);
      f.volumeTo = whole(high, 99);
    }
    if (!/\p{L}/u.test(letter) || (low.length > 1 && (f.volumeFrom === null || f.volumeTo === null || f.volumeTo < f.volumeFrom))) {
      problem = `"${volume.trim()}" is no volume. Write v for any volume, v40, or v20..40.`;
    }
  }
  [low, high] = ends(effect);
  if (low !== '' && !problem) {
    [low, high] = [low.toUpperCase(), high.toUpperCase()];
    let letter = low.length === 2 ? low : low[0];                                   // S8: a letter and the first digit
    const value = low.length === 3 && low.slice(1) !== 'XX';
    if (value) {
      f.paramFrom = hex(low.slice(1));
      f.paramTo = hex(high.length === 3 ? high.slice(1) : high);
      if (low[2] === 'X') [letter, f.paramFrom, f.paramTo] = [low.slice(0, 2), 0, 0];
    }
    if (low.length > 3 || (letter.length === 2 && hex(letter[1]) === null)
      || (value && (f.paramFrom === null || f.paramTo === null || f.paramTo < f.paramFrom))) {
      problem = `"${effect.trim()}" is no effect. Write G for any G, G10, G10..G40, or S8 for every S8x.`;
    }
    if (letter.length === 2) [f.paramFrom, f.paramTo] = [null, null];
    f.effectLetter = letter;
  }
  if (!problem && f.noteFrom === null && f.instrumentFrom === null && f.volumeLetter === null && f.effectLetter === null) problem = 'Fill in what to find.';
  return problem ? { find: null, problem } : { find: filled(f), problem: null };
}

// a text, or a number that is added
function part(text) {
  const trimmed = (text ?? '').trim();
  if (trimmed === '') return [null, 0];
  if (trimmed === '.') return ['', 0];
  return /^[+-]\d+$/.test(trimmed) && Math.abs(Number(trimmed)) <= 999 ? [null, Number(trimmed) + 0] : [trimmed, 0];
}

/** Reads what a found cell gets: { replace, problem }. Empty leaves a column, a full stop empties it, +12 or -1 adds (in the effect box: to the parameter). */
export function readReplace(note, instrument, volume, effect, format) {
  const [n, noteDelta] = part(note), [i, instrumentDelta] = part(instrument), [v, volumeDelta] = part(volume), [e, paramDelta] = part(effect);
  const number = i === null ? null : i === '' ? 0 : whole(i, 255);
  if (i !== null && number === null) return { replace: null, problem: `"${instrument.trim()}" is no instrument from 1 to 255.` };
  const { problem } = readWords([n || '...', '..', v || '...', e || '...'], format);
  if (problem) return { replace: null, problem };
  if (n === null && i === null && v === null && e === null && noteDelta === 0 && instrumentDelta === 0 && volumeDelta === 0 && paramDelta === 0) {
    return { replace: null, problem: 'Fill in what a found cell gets.' };
  }
  return { replace: { ...filled({ note: n, instrument: number, volume: v, effect: e }), noteDelta, instrumentDelta, volumeDelta, paramDelta }, problem: null };
}

function fits(cell, find, format) {
  if (isEmptyCell(cell) || trackerNoteIsParameter(cell.note)) return false;
  if (find.noteFrom !== undefined && (cell.note < cellCodec.noteOf(find.noteFrom) || cell.note > cellCodec.noteOf(find.noteTo ?? find.noteFrom))) return false;
  if (find.instrumentFrom !== undefined && (cell.instrument < find.instrumentFrom || cell.instrument > (find.instrumentTo ?? find.instrumentFrom))) return false;
  if (find.volumeLetter === undefined && find.effectLetter === undefined) return true;
  const words = cellWords(cell, format);
  if (find.volumeLetter !== undefined && (cell.volumeCommand === VolumeCommand.None || words[2][0] !== find.volumeLetter)) return false;
  if (find.volumeFrom !== undefined && (cell.volume < find.volumeFrom || cell.volume > (find.volumeTo ?? find.volumeFrom))) return false;
  if (find.effectLetter !== undefined && (cell.effect === TrackerEffect.None || !words[3].startsWith(find.effectLetter))) return false;
  return find.paramFrom === undefined || (cell.param >= find.paramFrom && cell.param <= (find.paramTo ?? find.paramFrom));
}

/** The cells that a question finds, by pattern, row and channel; only in a selection or a pattern when one is given. */
export function findMatches(module, find, selection = null, pattern = null) {
  const found = [], only = pattern ?? selection?.pattern ?? null, s = selection;
  module.patterns.forEach((grid, p) => {
    if (only !== null && only !== p) return;
    grid.cells.forEach((cell, i) => {
      const row = Math.floor(i / grid.channels), channel = i % grid.channels + 1;
      if (s && (row < s.row1 || row > s.row2 || channel < s.channel1 || channel > s.channel2)) return;
      if (fits(cell, find, module.profile.format)) found.push({ pattern: p, row, channel });
    });
  });
  return found;
}
