// The twin of src/Ample.Tracker/Text/TextTidy.cs: the same names, the same order of work, the same bits.
import { numText } from '../foundations/num.mjs';
import { cellTextRead, cellTextWrite } from './cell-text.mjs';
import { WordKind, lexerDepth, lexerIsSpace, lexerLineEnd, lexerSections, lexerSkipSpace } from './lexer.mjs';
import { patternParserBrace } from './pattern-parser.mjs';
import { rowTextRead, rowTextRowWidth } from './row-text.mjs';
import { sectionParserRead } from './section-parser.mjs';
import { textParserFormatOf } from './text-parser.mjs';

// Tidies a text that a person wrote: margins, rows and the spaces at the ends of lines. Comments, order and unknown words stay.

// The tidy text; tidying it again changes nothing.
export function textTidyTidy(text) {
  let first = text.indexOf('\n');
  let end = first > 0 && text[first - 1] === '\r' ? '\r\n' : '\n';
  let sections = [];
  lexerSections(text, 0, 1, [], sections);
  let format = textParserFormatOf(sections);
  let lines = [];
  let at = 0;
  for (const s of sections) {
    textTidyBetween(text, at, s.start - s.indent, lines);
    if (s.keyword === 'pattern') textTidyPattern(s, format, lines);
    else textTidySection(s, lines);
    at = Math.min(text.length, lexerLineEnd(text, s.end) + 1);
  }

  textTidyBetween(text, at, text.length, lines);
  while (lines.length > 0 && lines[lines.length - 1].length === 0) lines.splice(lines.length - 1, 1);
  let tidy = [];
  for (const line of lines) {
    tidy.push(line);
    tidy.push(end);
  }

  return tidy.join('');
}

// Comments and empty lines between two statements; more than one empty line becomes one.
export function textTidyBetween(text, from, to, lines) {
  while (from < to) {
    let end = Math.min(lexerLineEnd(text, from), to);
    let line = textTidyTrimmed(text, from, end);
    if (line.length > 0 || (lines.length > 0 && lines[lines.length - 1].length > 0)) lines.push(line);
    from = end + 1;
  }
}

// A piece of one line without the spaces around it.
export function textTidyTrimmed(text, from, to) {
  from = lexerSkipSpace(text, from, to);
  while (to > from && lexerIsSpace(text[to - 1])) to--;
  return text.slice(from, from + (to - from));
}

export function textTidyMargin(depth) { return ''.padStart(Math.max(0, depth) * 2); }

export function textTidySection(s, lines) {
  let depth = 0;
  for (let at = 0; at <= s.text.length; ) {
    let end = lexerLineEnd(s.text, at), p = lexerSkipSpace(s.text, at, end);
    if (depth > 0 && p < end && s.text[p] === '|') {
      let last = s.text[end - 1] === '\r' ? end - 1 : end;
      lines.push(textTidyMargin(depth) + s.text.slice(p, p + (last - p)));
      at = end + 1;
      continue;
    }

    let line = textTidyTrimmed(s.text, at, end);
    let left = depth;
    for (let i = p; i < end && s.text[i] === '}'; i++) left--;
    lines.push(line.length === 0 ? '' : textTidyMargin(left) + line);
    depth = Math.max(0, lexerDepth(s.text, p, end, depth));
    at = end + 1;
  }
}

export function textTidyPattern(s, format, lines) {
  let open = patternParserBrace(s.text), body = open < 0 ? -1 : lexerLineEnd(s.text, open);
  if (body < 0 || body >= s.text.length || lexerSkipSpace(s.text, open + 1, body) < body && s.text[lexerSkipSpace(s.text, open + 1,
    body)] !== '#') {
    // A pattern on one line, or rows behind the brace: only its margins are set right.
    textTidySection(s, lines);
    return;
  }

  let r = sectionParserRead(s, format);
  let rowWidth = rowTextRowWidth(r.pattern.rows), channelWidth = 1;
  for (let at = body + 1; at < s.text.length; at = lexerLineEnd(s.text, at) + 1) {
    let row = rowTextRead(s.text, at, lexerLineEnd(s.text, at));
    if (row.row < 0) continue;
    for (const c of row.cells) channelWidth = Math.max(channelWidth, numText(c.channel).length);
  }

  for (let at = 0; at <= body; at = lexerLineEnd(s.text, at) + 1) lines.push((at > 0 ? '  ' : '') + textTidyTrimmed(s.text, at,
    lexerLineEnd(s.text, at)));
  for (let at = body + 1; at <= s.text.length; at = lexerLineEnd(s.text, at) + 1) {
    let end = lexerLineEnd(s.text, at);
    let line = textTidyTrimmed(s.text, at, end);
    if (line.length === 0) lines.push('');
    else if (line[0] === '}') lines.push(line);
    else lines.push(textTidyRow(line, rowWidth, channelWidth, format));
  }
}

// A row in its columns; a line that is no row only gets its margin.
export function textTidyRow(line, rowWidth, channelWidth, format) {
  let row = rowTextRead(line, 0, line.length);
  let good = row.row >= 0 && (row.star || row.cells.length > 0) && line.indexOf('}') < 0;
  let count = row.comment < 0 ? row.words.length : row.comment, bars = 0;
  for (let i = 0; i < count; i++) bars += row.words[i].kind === WordKind.Bar ? 1 : 0;
  for (const c of row.cells) good = good && c.channel > 0;
  if (!good || (!row.star && bars !== row.cells.length - 1)) return '  ' + line;
  let text = [];
  text.push(`  ${numText(row.row).padStart(rowWidth)}  `);
  if (row.star) text.push('*');
  for (let k = 0; k < row.cells.length; k++) {
    let c = row.cells[k];
    if (k > 0) text.push(' | ');
    text.push(numText(c.channel).padStart(channelWidth));
    let read = cellTextRead(row.words, c.from + 1, c.to, format);
    let cell = read.code.length > 0 ? '' : cellTextWrite(read.cell, format);
    for (let i = c.from + 1; i < c.to && cell.length === 0; i++) text.push(' ' + row.words[i].value);
    if (cell.length > 0) text.push(' ' + cell);
  }

  if (row.comment >= 0) text.push('  ' + row.words[row.comment].value.trimEnd());
  return text.join('');
}
