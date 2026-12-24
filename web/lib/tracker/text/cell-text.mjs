// The twin of src/Ample.Tracker/Text/CellText.cs: the same names, the same order of work, the same bits.
import { effectLettersAll, effectLettersEffectOf, effectLettersHas, effectLettersHasVolume, effectLettersIsNumbered, effectLettersLetterOf, effectLettersVolumeCommandOf, effectLettersVolumeLetterOf, effectLettersVolumeMax } from '../formats/effect-letters.mjs';
import { FormatRules } from '../formats/format-rules.mjs';
import { numHex, numInt, numText, numToHex } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerCell } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';

// What reading the columns of a cell gave.
export class CellRead {
  // The cell, with the columns that could be read.
  cell = null;
  // What is wrong; empty when nothing is.
  code = null;
  // The sentence for a person.
  message = null;
  // The column that is wrong, from 0.
  word = 0;

  // Makes it.
  constructor(cell, code, message, word) {
    this.cell = cell;
    this.code = code;
    this.message = message;
    this.word = word;
  }
}

// Reads and writes cells.
export const CellText = {
  Names: 'C-C#D-D#E-F-F#G-G#A-A#B-',
  // The columns, for a person.
  Columns: ['note', 'instrument', 'volume', 'effect'],
};

// Whether a cell says nothing.
export function cellTextIsEmpty(c) { return c.note === 0 && c.instrument === 0
  && c.volumeCommand === VolumeCommand.None && c.effect === TrackerEffect.None && c.param === 0; }

// The name of a note.
export function cellTextNoteName(note) {
  if (note >= 1 && note <= 120) {
    return CellText.Names.slice((note - 1) % 12 * 2, (note - 1) % 12 * 2 + 2) + numText(Math.trunc((note - 1) / 12));
  }
  return (note === 255 ? '===' : note === 254 ? '^^^' : note === 253 ? 'PC ' : note === 252 ? 'PCs' : note === 251 ? '~~~' : '...');
}

// The note of a name, or -1.
export function cellTextNoteOf(text) {
  if (text === '...') return 0;
  if (text === '===') return TrackerNote.Off;
  if (text === '^^^') return TrackerNote.Cut;
  if (text === '~~~') return TrackerNote.Fade;
  if (text === 'PC ' || text === 'PC') return TrackerNote.Parameter;
  if (text === 'PCs') return TrackerNote.ParameterSmooth;
  if (text.length !== 3 || text[2] < '0' || text[2] > '9') return -1;
  let at = CellText.Names.indexOf(text.slice(0, 2).toUpperCase());
  return at < 0 || at % 2 !== 0 ? -1 : (text[2].charCodeAt(0) - '0'.charCodeAt(0)) * 12 + Math.trunc(at / 2) + 1;
}

// Reads the words of a cell, from the first column on.
export function cellTextRead(words, from, to, format) {
  let note = 0, instrument = 0, volume = 0, param = 0;
  let command = VolumeCommand.None;
  let effect = TrackerEffect.None;
  let code = '', message = '';
  let bad = -1;
  for (let i = from; i < to && bad < 0; i++) {
    let w = words[i].value;
    let column = i - from;
    if (column > 3) {
      code = 'AMP7011';
      message = 'A cell has four columns: note, instrument, volume, effect.';
      bad = column;
    } else if (column === 0) {
      note = cellTextNoteOf(w);
      if (note >= 0) continue;
      note = 0;
      code = 'AMP7011';
      message = `${w} is no note. Notes are C-0 to B-9 (C#5, never Db5), === is key off, ^^^ cut, ~~~ fade, ... nothing.`;
      bad = column;
    } else if (note === TrackerNote.Parameter || note === TrackerNote.ParameterSmooth) {
      let v = w === '...' || w === '..' ? 0 : numInt(w, -1), most = column === 1 ? ModelLimits.Plugins : 999;
      if (v < 0 || v > most) {
        code = 'AMP7011';
        message = `${w} is no ${(column === 1 ? 'plugin slot' : column === 2 ? 'parameter number' : 'value')} from 0 to ${most}. A parameter cell is: PC 02 005 500.`;
        bad = column;
      } else if (column === 1) instrument = v;
      else if (column === 2) volume = v;
      else param = v;
    } else if (column === 1) {
      let v = w === '...' || w === '..' ? 0 : numInt(w, -1);
      if (v < 0 || v > 255 || w[0] === '-') {
        code = 'AMP7011';
        message = `${w} is no instrument number from 1 to 255; .. is none.`;
        bad = column;
      } else {
        instrument = v;
      }
    } else if (column === 2) {
      if (w === '...' || w === '..') continue;
      let letter = w[0] >= 'A' && w[0] <= 'Z' ? w.slice(0, 1).toLowerCase()[0] : w[0];
      let digits = w.slice(1, 1 + (w.length - 1));
      if (letter === '?') {
        let hex = numHex(digits);
        command = VolumeCommand.Raw;
        volume = Math.min(255, Math.max(0, hex));
        if (hex >= 0 && hex < 256) continue;
        code = 'AMP7011';
        message = `${w} is no kept volume byte: ? and two hex digits.`;
        bad = column;
        continue;
      }

      command = effectLettersVolumeCommandOf(format, letter);
      let v = numInt(digits, -1), most = command === VolumeCommand.None ? 999 : effectLettersVolumeMax(format, command);
      if (command === VolumeCommand.None) {
        let known = effectLettersVolumeCommandOf(TrackerFormat.Mptm,
          letter) !== VolumeCommand.None || effectLettersVolumeCommandOf(TrackerFormat.Xm, letter) !== VolumeCommand.None;
        code = known ? 'AMP7012' : 'AMP7011';
        message = known ? `${FormatRules.of(format).name} has no ${letter} in the volume column; it has ${cellTextVolumeLetters(format)}.` : `${w} is no volume. Write v64, or ... for none.`;
        bad = column;
      } else if (v < 0 || v > most || digits[0] === '-') {
        code = 'AMP7003';
        message = `${w}: the number behind ${letter} is 0 to ${most}.`;
        command = VolumeCommand.None;
        bad = column;
      } else {
        volume = v;
      }
    } else {
      if (w === '...') continue;
      let letter = w[0] >= 'a' && w[0] <= 'z' ? w.slice(0, 1).toUpperCase()[0] : w[0];
      let hex = numHex(w.slice(1, 1 + (w.length - 1)));
      if (letter === '?' && w.length === 5 && hex >= 0) {
        effect = TrackerEffect.Raw;
        param = hex;
        continue;
      }

      if (letter === '.' && w.length === 3 && hex >= 0 && !effectLettersIsNumbered(format)) {
        param = hex;
        continue;
      }

      let found = w.length === 3 && hex >= 0 ? effectLettersEffectOf(format, letter, hex) : TrackerEffect.Raw;
      if (found === TrackerEffect.Raw) {
        let better = w.length === 3 && hex >= 0 ? cellTextBetter(format, letter, hex) : '';
        code = better.length > 0 ? 'AMP7012' : 'AMP7011';
        message = better.length > 0 ? better
          : `${w} is no effect of ${FormatRules.of(format).name}: a letter of ${effectLettersAll(format)} and two hex digits.`;
        bad = column;
      } else {
        effect = found;
        param = hex;
      }
    }
  }

  return new CellRead(trackerCell((note & 255), (instrument & 255), command, (volume & 65535), effect, (param & 65535)), code, message,
    bad);
}

// The letters of the volume column of a format, with commas.
export function cellTextVolumeLetters(format) {
  let all = '';
  for (let i = 1; i < VolumeCommand.Raw; i++) {
    if (!effectLettersHasVolume(format, i)) continue;
    all += (all.length > 0 ? ', ' : '') + effectLettersVolumeLetterOf(i);
  }

  return all.length === 0 ? 'none' : all;
}

// An effect of another family, said in the letters of this one.
export function cellTextBetter(format, letter, param) {
  let other = effectLettersIsNumbered(format) ? TrackerFormat.Mptm : TrackerFormat.Xm;
  let meant = effectLettersEffectOf(other, letter, param);
  if (meant === TrackerEffect.Raw || meant === TrackerEffect.None) {
    meant = effectLettersEffectOf(effectLettersIsNumbered(format) ? TrackerFormat.Xm : TrackerFormat.Mptm, letter, param);
    return meant === TrackerEffect.Raw || meant === TrackerEffect.None ? '' : `${FormatRules.of(format).name} has no effect ${letter}.`;
  }

  if (!effectLettersHas(format, meant)) {
    return `${letter} is an effect of ${FormatRules.of(other).name}, and ${FormatRules.of(format).name} has nothing like it.`;
  }
  return `${letter} is a letter of ${FormatRules.of(other).name}; in ${FormatRules.of(format).name} it is ${effectLettersLetterOf(format, meant)}.`;
}

export function cellTextTwo(n) { return numText(n).padStart(2, '0'); }

// The columns of a cell; the ones after the last one in use are left out.
export function cellTextWrite(c, format) {
  if (cellTextIsEmpty(c)) return '';
  let note = cellTextNoteName(c.note);
  if (c.note === TrackerNote.Parameter || c.note === TrackerNote.ParameterSmooth) {
    return `${note} ${cellTextTwo(c.instrument)} ${numText(c.volume).padStart(3, '0')} ${numText(c.param).padStart(3, '0')}`;
  }
  let volume = '...', effect = '...';
  if (c.volumeCommand === VolumeCommand.Raw) volume = '?' + numToHex(c.volume, 2);
  else if (c.volumeCommand !== VolumeCommand.None) volume = effectLettersVolumeLetterOf(c.volumeCommand) + cellTextTwo(c.volume);
  if (c.effect === TrackerEffect.Raw) effect = '?' + numToHex(c.param, 4);
  else if (c.effect !== TrackerEffect.None) effect = effectLettersLetterOf(format, c.effect) + numToHex(c.param, 2);
  else if (c.param !== 0) effect = '.' + numToHex(c.param, 2);
  let text = note;
  if (effect !== '...') {
    return `${note} ${(c.instrument === 0 ? '..' : cellTextTwo(c.instrument))} ${volume} ${effect}`;
  }
  if (volume !== '...') return `${note} ${(c.instrument === 0 ? '..' : cellTextTwo(c.instrument))} ${volume}`;
  if (c.instrument !== 0) text += ' ' + cellTextTwo(c.instrument);
  return text;
}
