// The twin of src/Ample.Tracker/Editing/FindEdits.cs: the same names, the same order of work, the same bits.
import { cellEditsAt, cellEditsRead } from './cell-edits.mjs';
import { effectLettersLetterOf, effectLettersVolumeLetterOf, effectLettersVolumeMax } from '../formats/effect-letters.mjs';
import { numToHex } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { cellTextNoteName, cellTextNoteOf } from '../text/cell-text.mjs';

// Finds cells and changes them.

export function findEditsIn(value, from, to) { return (from === null || value >= from) && (to === null || value <= to); }

// The number of a note of the question; -1 when nothing is asked, -2 and refused when it is no note.
export function findEditsNoteOf(state, text) {
  if (text === null) return -1;
  let note = cellTextNoteOf(text);
  if (note >= 0) return note;
  state.bad(`${text} is no note.`);
  return -2;
}

export function findEditsHasEffect(cell, letter, format) {
  if (cell.effect === TrackerEffect.None || cell.effect === TrackerEffect.Raw || trackerNoteIsParameter(cell.note)) return false;
  if (effectLettersLetterOf(format, cell.effect) !== letter.toUpperCase()[0]) return false;
  return letter.length === 1 || numToHex(Math.trunc(cell.param / 16), 1) === letter.slice(1, 1 + 1).toUpperCase();
}

export function findEditsMatches(cell, f, low, high, format) {
  let parameter = trackerNoteIsParameter(cell.note);
  if (low >= 0 || high >= 0) {
    if (cell.note < (low < 0 ? 1 : low) || cell.note > (high < 0 ? 120 : high)) return false;
  }

  if (f.instrumentFrom !== null || f.instrumentTo !== null) {
    if (parameter || !findEditsIn(cell.instrument, f.instrumentFrom, f.instrumentTo)) return false;
  }

  if (f.volumeLetter !== null || f.volumeFrom !== null || f.volumeTo !== null) {
    if (parameter || cell.volumeCommand === VolumeCommand.None || !findEditsIn(cell.volume, f.volumeFrom, f.volumeTo)) return false;
    if (f.volumeLetter !== null && effectLettersVolumeLetterOf(cell.volumeCommand) !== f.volumeLetter.toLowerCase()[0]) return false;
  }

  if (f.effectLetter === null && f.paramFrom === null && f.paramTo === null) return true;
  if (f.effectLetter !== null && !findEditsHasEffect(cell, f.effectLetter, format)) return false;
  let any = cell.effect !== TrackerEffect.None || cell.param !== 0;
  return !parameter && any && findEditsIn(cell.param, f.paramFrom, f.paramTo);
}

// The columns of a found cell with what it gets; null and refused when a value cannot be.
export function findEditsChanged(state, cell, r, place) {
  let format = state.format;
  if (r.note !== null) cell = ({ ...cell, note: ((r.note.length === 0 ? 0 : cellTextNoteOf(r.note)) & 255) });
  if (r.noteDelta !== 0 && trackerNoteIsNote(cell.note)) {
    let note = cell.note + r.noteDelta;
    if (note < 1 || note > 120) {
      state.refuse('AMP7093',
        `${cellTextNoteName(cell.note)} in pattern ${place.pattern}, row ${place.row}, channel ${place.channel} cannot move by ${r.noteDelta}.`,
        place);
      return null;
    }

    cell = ({ ...cell, note: (note & 255) });
  }

  if (trackerNoteIsParameter(cell.note)) return cell;
  if (r.instrument !== null) cell = ({ ...cell, instrument: (r.instrument & 255) });
  if (cell.instrument > 0) {
    cell = ({ ...cell, instrument: (Math.min(255, Math.max(1, cell.instrument + r.instrumentDelta)) & 255) });
  }
  if (r.volume !== null) {
    let text = r.volume.length === 1 && cell.volumeCommand !== VolumeCommand.None ? `${r.volume}${cell.volume}` : r.volume;
    let read = cellEditsRead(state, `... .. ${(text.length === 0 ? '...' : text)}`, place);
    if (read === null) return null;
    cell = ({ ...cell, volumeCommand: read.volumeCommand, volume: read.volume });
  }

  if (cell.volumeCommand !== VolumeCommand.None) {
    cell = ({ ...cell, volume: (Math.min(effectLettersVolumeMax(format, cell.volumeCommand), Math.max(0,
      cell.volume + r.volumeDelta)) & 65535) });
  }

  if (r.effect !== null) {
    // One letter keeps the number of the cell; a letter and a digit keep the digit behind them.
    let number = numToHex(cell.param & 255, 2), text = r.effect;
    if (text.length === 1 || text.length === 2) text += number.slice(text.length - 1, text.length - 1 + (3 - text.length));
    let read = cellEditsRead(state, `... .. ... ${(text.length === 0 ? '...' : text)}`, place);
    if (read === null) return null;
    cell = ({ ...cell, effect: read.effect, param: read.param });
  }

  if (cell.effect !== TrackerEffect.None) {
    cell = ({ ...cell, param: (Math.min(255, Math.max(0, cell.param + r.paramDelta)) & 65535) });
  }
  return cell;
}

// Changes every cell that matches, in a selection, a pattern, or the whole song.
export function findEditsReplace(state, find, replace, sel, pattern) {
  let low = findEditsNoteOf(state, find.noteFrom), high = findEditsNoteOf(state, find.noteTo);
  if (high === -1 && low > TrackerNote.Max) high = low;
  if (replace.note !== null && replace.note.length > 0) findEditsNoteOf(state, replace.note);
  if (find.volumeLetter !== null && find.volumeLetter.length !== 1) state.bad('The volume to find is one letter.');
  if (find.effectLetter !== null && !(find.effectLetter.length === 1
    || find.effectLetter.length === 2)) state.bad('The effect to find is a letter, or a letter and a digit.');
  if (replace.instrument !== null) state.within('The instrument', replace.instrument, 0, 255);
  let s = sel === null || state.refused ? null : state.inside(sel);
  if (pattern !== null && sel === null && !state.refused) state.pattern(pattern);
  if (state.refused) return;
  let m = state.now;
  let patterns = [...m.patterns];
  let from = s !== null ? s.pattern : pattern ?? 0, to = s !== null ? s.pattern : pattern ?? (patterns.length - 1);
  for (let i = from; i <= to; i++) {
    let p = patterns[i];
    let cells = [...p.cells];
    let found = 0;
    for (let k = 0; k < cells.length; k++) {
      let row = Math.trunc(k / p.channels), channel = k % p.channels + 1;
      if (s !== null && (row < s.row1 || row > s.row2 || channel < s.channel1 || channel > s.channel2)) continue;
      if (!findEditsMatches(cells[k], find, low, high, state.format)) continue;
      let made = findEditsChanged(state, cells[k], replace, cellEditsAt(i, row, channel));
      if (made === null) return;
      cells[k] = made;
      found++;
    }

    if (found > 0) patterns[i] = ({ ...p, cells: [...cells] });
  }

  state.now = ({ ...m, patterns: [...patterns] });
}
