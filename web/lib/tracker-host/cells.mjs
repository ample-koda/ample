// Cells as the tracker editor sees them: four texts next to each other, what a format can write in them, and how a cell is read aloud.
// The twin of src/Ample.Serendipity/Tracker/TrackerCells.cs, tested with the same corpus (spec-tests/tracker-ui/).
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, emptyCell, trackerNoteIsParameter } from '../tracker/model/cell.mjs';
import { cellCodec, trackerEffects } from '../tracker/text/facade.mjs';

const VOLUMES = ['', 'volume', 'pan', 'volume up', 'volume down', 'fine volume up', 'fine volume down', 'vibrato speed', 'vibrato depth',
  'pan left', 'pan right', 'slide to note', 'slide up', 'slide down', 'cue point', 'kept byte'];

export const FORMAT_NAMES = Object.freeze(['MOD', 'S3M', 'XM', 'IT', 'MPTM']);
export const two = (n) => String(n).padStart(2, '0');
export const paramHex = (n) => (n & 255).toString(16).toUpperCase().padStart(2, '0');
export const isEmptyCell = (c) =>
  c.note === 0 && c.instrument === 0 && c.volumeCommand === VolumeCommand.None && c.effect === TrackerEffect.None && c.param === 0;

/** The cell at a place (channel from 1); an empty one outside the pattern. */
export function cellAt(module, pattern, row, channel) {
  const p = module.patterns[pattern];
  return !p || row < 0 || row >= p.rows || channel < 1 || channel > p.channels ? emptyCell : p.cells[row * p.channels + channel - 1];
}

/** The four columns of a cell as they are written, also the empty ones: note, instrument, volume, effect. */
export function cellWords(cell, format) {
  const words = ['...', '..', '...', '...'];
  cellCodec.writeCell(cell, format).split(' ').filter(Boolean).slice(0, 4).forEach((w, i) => { words[i] = w; });
  return words;
}

/** Reads four columns: { problem, cell }; the problem is null, or why the format does not take them. */
export function readWords(words, format) {
  const { issue, cell } = cellCodec.readCell(words.join(' '), format);
  return { problem: issue ? issue.message : null, cell };
}

/** Why a format cannot write a sign (off, cut, fade) in the note column, or null. OpenMPT's table of formats: MOD has none, S3M only cut, XM only off. */
export function signProblem(format, note) {
  const has = format === TrackerFormat.It || format === TrackerFormat.Mptm || (note === TrackerNote.Cut && format === TrackerFormat.S3m)
    || (note === TrackerNote.Off && format === TrackerFormat.Xm);
  if (has) return null;
  const sign = note === TrackerNote.Off ? 'note off' : note === TrackerNote.Cut ? 'note cut' : 'note fade';
  const instead = format === TrackerFormat.Mod ? 'Set the volume to 0 with C00.'
    : format === TrackerFormat.S3m ? 'It has only note cut (^^^).' : 'It has only note off (===).';
  return `${FORMAT_NAMES[format]} has no ${sign}. ${instead}`;
}

/** The help of the effect in a cell, or null without an effect. */
export function effectOf(cell, format) {
  if (cell.effect === TrackerEffect.None || cell.effect === TrackerEffect.Raw || trackerNoteIsParameter(cell.note)) return null;
  return trackerEffects.for(format).find((i) => i.effect === cell.effect && (i.subCommand < 0 || i.subCommand === cell.param >> 4)) ?? null;
}

/** What an effect does, in one line for the status bar. */
export function effectLine(cell, format) {
  if (trackerNoteIsParameter(cell.note)) return `Parameter ${cell.volume} of plugin ${cell.instrument}: ${cell.param} of 999.`;
  if (cell.effect === TrackerEffect.None && cell.param === 0) return 'No effect.';
  const info = effectOf(cell, format);
  if (!info) return `${cellWords(cell, format)[3]} is no effect that ${FORMAT_NAMES[format]} knows.`;
  return `Effect ${info.letter}: ${info.name}. ${info.help}${info.range ? ` ${info.range}` : ''}${
    cell.param === 0 && info.memory ? ` ${info.memory}` : ''}`;
}

/** The effects of a letter, a line each, or one line that says the format does not have it. */
export function letterHelp(format, letter) {
  const upper = letter.toUpperCase();
  const lines = trackerEffects.for(format).filter((i) => i.letter.startsWith(upper))
    .map((i) => `${i.letter}: ${i.name}. ${i.help}${i.range ? ` ${i.range}` : ''}`);
  return lines.length ? lines.join('\n') : `${FORMAT_NAMES[format]} has no effect ${upper}.`;
}

const noteWord = (note) => (note === TrackerNote.Off ? 'note off' : note === TrackerNote.Cut ? 'note cut'
  : note === TrackerNote.Fade ? 'note fade' : cellCodec.noteName(note));

/** A cell as a screen reader says it: "C-5, instrument 7, volume 48, vibrato 4 6". */
export function spokenCell(cell, format) {
  if (isEmptyCell(cell)) return 'empty';
  if (trackerNoteIsParameter(cell.note)) return `plugin ${cell.instrument}, parameter ${cell.volume}, value ${cell.param}`;
  const parts = [];
  if (cell.note !== TrackerNote.None) parts.push(noteWord(cell.note));
  if (cell.instrument !== 0) parts.push(`instrument ${cell.instrument}`);
  if (cell.volumeCommand !== VolumeCommand.None) parts.push(`${VOLUMES[cell.volumeCommand]} ${cell.volume}`);
  if (cell.effect !== TrackerEffect.None || cell.param !== 0) {
    const info = effectOf(cell, format);
    const hex = cell.param.toString(16).toUpperCase().padStart(2, '0');
    const apart = info && !info.letter.endsWith('xx') && hex.length === 2;
    parts.push(`${info ? info.name.toLowerCase() : 'effect'} ${apart ? `${hex[0]} ${hex[1]}` : hex}`);
  }
  return parts.join(', ');
}
