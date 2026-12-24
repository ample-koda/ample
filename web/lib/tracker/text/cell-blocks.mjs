// The twin of src/Ample.Tracker/Text/CellBlocks.cs: the same names, the same order of work, the same bits.
import { effectLettersHas, effectLettersHasVolume, effectLettersIsNumbered, effectLettersVolumeMax } from '../formats/effect-letters.mjs';
import { numInt, numText } from '../foundations/num.mjs';
import { TrackerEffect, VolumeCommand, emptyCell, trackerCell } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { trackerPattern } from '../model/pattern.mjs';
import { cellTextNoteOf, cellTextRead } from './cell-text.mjs';
import { trackerCellBlock } from './cells-contract.mjs';
import { trackerSelection } from './edit-contract.mjs';
import { Word, WordKind } from './lexer.mjs';
import { TrackerColumn } from './options.mjs';
import { rowTextChannelWidth, rowTextRead, rowTextRowWidth, rowTextWrite } from './row-text.mjs';
import { TextWords } from './text-words.mjs';

// Blocks of cells as text, for the clipboard: AMPLE's own form and that of OpenMPT.
export const CellBlocks = {
  First: 'tracker-cells',
  MptFirst: 'ModPlug Tracker ',
};

// The columns that a selection takes along from a channel; those between its first and its last column in all channels.
export function cellBlocksFields(s) {
  if (s.channel1 !== s.channel2) return 'nivep';
  const all = 'nivep';
  let from = s.column1, to = s.column2;
  return from <= to ? all.slice(from, from + (to - from + 1)) : all.slice(to, to + (from - to + 1));
}

// Whether a column of a channel is in a selection.
export function cellBlocksTakes(s, channel, column) {
  if (channel < s.channel1 || channel > s.channel2) return false;
  if (channel === s.channel1 && column < s.column1) return false;
  return channel !== s.channel2 || column <= s.column2;
}

// A selection with its first corner above and left of the second, inside a pattern.
export function cellBlocksSorted(s, rows, channels) {
  let turn = s.channel1 > s.channel2 || (s.channel1 === s.channel2 && s.column1 > s.column2);
  let left = turn ? s.channel2 : s.channel1, right = turn ? s.channel1 : s.channel2;
  let from = turn ? s.column2 : s.column1, to = turn ? s.column1 : s.column2;
  if (right > channels) to = TrackerColumn.Param;
  if (left < 1) from = TrackerColumn.Note;
  return trackerSelection(s.pattern, Math.min(rows - 1, Math.max(0, Math.min(s.row1, s.row2))), Math.min(channels, Math.max(1, left)),
    from, Math.min(rows - 1, Math.max(0, Math.max(s.row1, s.row2))), Math.min(channels, Math.max(1, right)), to);
}

// A cell with only the columns of a selection.
export function cellBlocksCut(s, channel, c) { return trackerCell(cellBlocksTakes(s, channel, TrackerColumn.Note) ? c.note : (0 & 255),
  cellBlocksTakes(s, channel, TrackerColumn.Instrument) ? c.instrument : (0 & 255), cellBlocksTakes(s, channel,
  TrackerColumn.Volume) ? c.volumeCommand : VolumeCommand.None, cellBlocksTakes(s, channel,
  TrackerColumn.Volume) ? c.volume : (0 & 65535), cellBlocksTakes(s, channel, TrackerColumn.Effect) ? c.effect : TrackerEffect.None,
  cellBlocksTakes(s, channel, TrackerColumn.Param) ? c.param : (0 & 65535)); }

// A selection as text.
export function cellBlocksWrite(m, selection) {
  let p = m.patterns[Math.min(m.patterns.length - 1, Math.max(0, selection.pattern))];
  let s = cellBlocksSorted(selection, p.rows, p.channels);
  let rows = s.row2 - s.row1 + 1, channels = s.channel2 - s.channel1 + 1;
  let cells = new Array(rows * channels).fill(emptyCell);
  for (let r = 0; r < rows; r++) {
    for (let c = 0; c < channels; c++) {
      cells[r * channels + c] = cellBlocksCut(s, s.channel1 + c, p.cells[(s.row1 + r) * p.channels + s.channel1 + c - 1]);
    }
  }

  let part = trackerPattern(rows, channels, [...cells]);
  let format = m.profile.format;
  let text = [];
  text.push(`${CellBlocks.First} ${TextWords.Formats[format]} ${numText(rows)} ${numText(channels)} ${cellBlocksFields(s)}\n`);
  let rowWidth = rowTextRowWidth(rows), channelWidth = rowTextChannelWidth(part);
  for (let r = 0; r < rows; r++) {
    let line = rowTextWrite(part, r, rowWidth, channelWidth, format);
    if (line.length > 0) text.push(line + '\n');
  }

  return text.join('');
}

// The cells of a text; null when it is no block.
export function cellBlocksRead(text, format) {
  let lines = text.replaceAll('\r', '').split('\n');
  let first = 0;
  while (first < lines.length && lines[first].trim().length === 0) first++;
  if (first === lines.length) return null;
  if (lines[first].startsWith(CellBlocks.MptFirst)) return cellBlocksMpt(lines, first, format);
  let head = lines[first].trim().split(' ');
  if (head.length !== 5 || head[0] !== CellBlocks.First) return null;
  let from = TextWords.Formats.indexOf(head[1]), rows = numInt(head[2], 0), channels = numInt(head[3], 0);
  if (from < 0 || rows < 1 || rows > ModelLimits.Rows || channels < 1
    || channels > ModelLimits.Channels || head[4].length === 0) return null;
  let cells = new Array(rows * channels).fill(emptyCell);
  for (let i = first + 1; i < lines.length; i++) {
    let row = rowTextRead(lines[i], 0, lines[i].length);
    if (row.row < 0 || row.row >= rows) continue;
    for (const c of row.cells) {
      if (c.channel < 1 || c.channel > channels) continue;
      cells[row.row * channels + c.channel - 1] = cellBlocksFit(cellTextRead(row.words, c.from + 1, c.to, from).cell, format);
    }
  }

  return trackerCellBlock(rows, channels, head[4], cells);
}

// A cell in another format: what that format does not have is left out.
export function cellBlocksFit(c, format) {
  if (!effectLettersHas(format, c.effect) || (c.effect === TrackerEffect.None && effectLettersIsNumbered(format))) c = ({ ...c,
    effect: TrackerEffect.None, param: 0 });
  if (!effectLettersHasVolume(format, c.volumeCommand)) c = ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 });
  else if (c.volumeCommand !== VolumeCommand.None && c.volumeCommand !== VolumeCommand.Raw) {
    c = ({ ...c, volume: (Math.min(c.volume, effectLettersVolumeMax(format, c.volumeCommand)) & 65535) });
  }
  return c;
}

// OpenMPT's form: a line with the format in three letters, then rows in which every cell stands behind a bar with fixed columns:
// note 3, instrument 2, volume 3, effect 3. A dot is nothing that is written, a space nothing that was copied.
export function cellBlocksMpt(lines, first, format) {
  let kind = lines[first].slice(CellBlocks.MptFirst.length, CellBlocks.MptFirst.length
    + (lines[first].length - CellBlocks.MptFirst.length)).trim().toLowerCase();
  let from = kind === 'mod' ? TrackerFormat.Mod : kind === 's3m'
    ? TrackerFormat.S3m : kind === 'xm' ? TrackerFormat.Xm : kind === 'it' ? TrackerFormat.It : TrackerFormat.Mptm;
  let rows = [];
  let channels = 0;
  for (let i = first + 1; i < lines.length && rows.length < ModelLimits.Rows; i++) {
    if (!lines[i].startsWith('|')) break;
    rows.push(lines[i]);
    channels = Math.max(channels, Math.min(ModelLimits.Channels, lines[i].split('|').length - 1));
  }

  if (rows.length === 0 || channels === 0) return null;
  let cells = new Array(rows.length * channels).fill(emptyCell);
  for (let r = 0; r < rows.length; r++) {
    let parts = rows[r].split('|');
    for (let c = 1; c < parts.length && c <= channels; c++) {
      cells[r * channels + c - 1] = cellBlocksFit(cellBlocksMptCell(parts[c].padEnd(11), from), format);
    }
  }

  return trackerCellBlock(rows.length, channels, 'nivep', cells);
}

export function cellBlocksMptCell(text, format) {
  let note = text.slice(0, 3), instrument = text.slice(3, 3 + 2), volume = text.slice(5, 5 + 3), effect = text.slice(8, 8 + 3);
  let words = [];
  if (note.startsWith('PC')) {
    cellBlocksPut(words, note.trim(), 'PC');
    cellBlocksPut(words, instrument, '..');
    cellBlocksPut(words, volume, '...');
    cellBlocksPut(words, effect, '...');
  } else {
    cellBlocksPut(words, cellTextNoteOf(note) < 0 ? '...' : note, '...');
    cellBlocksPut(words, instrument, '..');
    cellBlocksPut(words, volume, '...');
    cellBlocksPut(words, effect === ' ..' ? '...' : effect, '...');
  }

  return cellTextRead(words, 0, words.length, format).cell;
}

export function cellBlocksPut(words, text, nothing) {
  let word = text.trim();
  let empty = word.length === 0 || word === '.' || word === '..' || word === '...';
  words.push(new Word(WordKind.Word, 0, 0, empty ? nothing : word, false));
}
