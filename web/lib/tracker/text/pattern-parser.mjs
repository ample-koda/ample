// The twin of src/Ample.Tracker/Text/PatternParser.cs: the same names, the same order of work, the same bits.
import { FormatRules } from '../formats/format-rules.mjs';
import { emptyCell, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { trackerPattern } from '../model/pattern.mjs';
import { cellTextNoteName, cellTextRead } from './cell-text.mjs';
import { Word, WordKind, lexerCountLines, lexerIsHexPair, lexerIsSpace, lexerLineEnd, lexerSkipSpace } from './lexer.mjs';
import { rowTextRead } from './row-text.mjs';
import { sectionParserHeading } from './section-parser.mjs';
import { SongValue } from './section-result.mjs';
import { WordCursor } from './word-cursor.mjs';

// Reads a pattern: its first line by words, its rows straight from the text.
export const PatternParser = {
  MostIssues: 100,
};

// Reads a pattern.
export function patternParserRead(s, r, format) {
  let text = s.text;
  let open = patternParserBrace(text), headEnd = open < 0 ? text.length : open;
  let head = text.slice(0, headEnd);
  let c = new WordCursor(head, 'pattern', r.issues);
  c.take();
  let name = sectionParserHeading(c, r, 'pattern', 0, ModelLimits.Patterns - 1);
  let rows = 0, beat = 0, measure = 0;
  let color = null;
  let swing = Uint32Array.of();
  let exists = true;
  let at = c.peek;
  while (!c.done) {
    if (c.takeIf('rows')) rows = c.int('The rows of a pattern', 1, ModelLimits.Rows, 64);
    else if (c.takeIf('color')) color = c.color();
    else if (c.takeIf('rows-per-beat')) beat = c.int('Rows per beat', 0, ModelLimits.Rows, 0);
    else if (c.takeIf('rows-per-measure')) measure = c.int('Rows per measure', 0, ModelLimits.Rows, 0);
    else if (c.takeIf('swing')) swing = c.swing('The swing');
    else if (c.takeIf('absent')) exists = false;
    else c.unknown('pattern');
  }

  if (rows === 0) {
    c.error('AMP7003', 'A pattern needs its number of rows: rows 64.', at, 'write rows 64 in front of the {');
    rows = 64;
  }

  let starts = new Int32Array(rows), lines = new Int32Array(rows);
  for (let i = 0; i < rows; i++) {
    starts[i] = -1;
    lines[i] = -1;
  }

  let found = [];
  let numbers = [];
  let seen = new Array(256).fill(false);
  let most = 1, last = -1, line = lexerCountLines(text, 0, headEnd);
  if (open < 0) {
    c.error('AMP7005', 'A pattern needs a { behind its first line.', new Word(WordKind.End, headEnd, headEnd, '', false));
  }
  for (let p = open < 0 ? text.length : open + 1; p < text.length; line++) {
    let end = lexerLineEnd(text, p), first = lexerSkipSpace(text, p, end);
    p = end + 1;
    if (first >= end || text[first] === '#') continue;
    if (text[first] === '}') {
      patternParserAfter(r, text, first + 1);
      break;
    }

    let stop = text.indexOf('}', first), here = line;
    if (stop >= 0 && stop < end && !patternParserInComment(text, first, stop)) {
      // Everything on one line, as in rows 64 { 0 1 C-5 }.
      p = stop;
      end = stop;
      line--;
    }

    let row = rowTextRead(text, first, end);
    if (row.row < 0 || row.row >= rows) {
      patternParserUnread(r, text, row, first, end, rows);
      continue;
    }

    if (row.row <= last) {
      let what = row.row === last || starts[row.row] >= 0 ? `Row ${row.row} is there twice.`
        : `Row ${row.row} stands behind row ${last}: rows must rise.`;
      patternParserPut(r, text, 'AMP7010', TrackerSeverity.Error, what, row.words[0]);
      continue;
    }

    last = row.row;
    starts[row.row] = first;
    lines[row.row] = here;
    let cells = patternParserCells(r, text, row, format, seen);
    most = Math.max(most, cells.length);
    found.push(cells);
    numbers.push(row.row);
  }

  let grid = new Array(rows * most).fill(emptyCell);
  for (let i = 0; i < found.length; i++) {
    for (let k = 0; k < found[i].length; k++) grid[numbers[i] * most + k] = found[i][k];
  }

  r.pattern = trackerPattern(rows, most, [...grid], { name, color, rowsPerBeat: beat, rowsPerMeasure: measure, swing: [...swing],
    exists });
  r.rowStarts = starts;
  r.rowLines = lines;
}

// The first brace that is not in quotes, or -1.
export function patternParserBrace(text) {
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    let c = text[i];
    if (quoted && c === '\\') i++;
    // quotes-ok: the pattern text has its own escape, read on the line above
    else if (c === '"') quoted = !quoted;
    else if (c === '{' && !quoted) return i;
  }

  return -1;
}

export function patternParserInComment(text, from, at) {
  for (let i = from + 1; i < at; i++) {
    if (text[i] === '#' && lexerIsSpace(text[i - 1]) && !lexerIsHexPair(text, i + 1, at)) return true;
  }

  return false;
}

export function patternParserAfter(r, text, from) {
  let rest = new WordCursor(text.slice(from, from + (text.length - from)), 'pattern', []);
  if (rest.done) return;
  let start = lexerSkipSpace(text, from, text.length);
  patternParserPut(r, text, 'AMP7000', TrackerSeverity.Error, 'Behind the closing brace of a pattern comes a new line.',
    new Word(WordKind.Word, start, text.length, '', false));
}

export function patternParserPut(r, text, code, severity, message, w, fix = null) {
  if (r.issues.length < PatternParser.MostIssues) {
    r.issues.push(trackerIssue(code, severity, message, WordCursor.placeOf(text, w.start, w.end), fix));
  }
}

export function patternParserUnread(r, text, row, first, end, rows) {
  let word = row.words.length > 0 ? row.words[0].value : '';
  let at = row.words.length > 0 ? row.words[0] : new Word(WordKind.Word, first, end, '', true);
  if (word === 'fill') {
    patternParserPut(r, text, 'AMP7015', TrackerSeverity.Error,
      'This fill line is expanded by AMPLE before the tracker reads the text; here it was not.', at);
  } else if (row.row >= rows) {
    patternParserPut(r, text, 'AMP7003', TrackerSeverity.Error,
      `Row ${row.row} is not in a pattern of ${rows} rows: they are 0 to ${rows - 1}.`, at);
  } else {
    patternParserPut(r, text, 'AMP7011', TrackerSeverity.Error, `A row starts with its number from 0 to ${rows - 1}, not with ${word}.`,
      at);
  }
}

export function patternParserCells(r, text, row, format, seen) {
  let rules = FormatRules.of(format);
  let last = 0, width = 0;
  for (const cell of row.cells) {
    if (cell.channel <= ModelLimits.Channels) width = Math.max(width, cell.channel);
  }

  let cells = new Array(width).fill(emptyCell);
  for (const cell of row.cells) {
    let number = row.words[cell.from];
    if (cell.channel === 0 || cell.channel > ModelLimits.Channels) {
      patternParserPut(r, text, 'AMP7011', TrackerSeverity.Error,
        `A cell starts with the number of its channel from 1 to ${ModelLimits.Channels}, not with ${number.value}.`, number);
      continue;
    }

    if (cell.channel <= last) {
      let what = cell.channel === last ? `Channel ${cell.channel} is there twice in this row.`
        : `Channel ${cell.channel} stands behind channel ${last}: channels must rise.`;
      patternParserPut(r, text, 'AMP7010', TrackerSeverity.Error, what, number);
      continue;
    }

    last = cell.channel;
    let read = cellTextRead(row.words, cell.from + 1, cell.to, format);
    if (read.code.length > 0) {
      patternParserPut(r, text, read.code, TrackerSeverity.Error, read.message, row.words[cell.from + 1 + read.word]);
    }
    cells[cell.channel - 1] = read.cell;
    let instrument = read.cell.instrument, note = read.cell.note;
    if (note >= 1 && note <= 120 && (note < rules.lowNote || note > rules.highNote) && !seen[0]) {
      seen[0] = true;
      let range = `${cellTextNoteName(rules.lowNote)} to ${cellTextNoteName(rules.highNote)}`;
      let what = `${cellTextNoteName(note)} is outside the notes of a ${rules.name} file (${range}): it plays, an export loses it.`;
      patternParserPut(r, text, 'AMP7004', TrackerSeverity.Warning, what, row.words[cell.from + 1]);
    }

    if (instrument === 0 || seen[instrument] || trackerNoteIsParameter(read.cell.note)) continue;
    seen[instrument] = true;
    r.uses.push(new SongValue('instrument', instrument, '', row.words[Math.min(cell.from + 2, cell.to - 1)]));
  }

  return cells;
}
