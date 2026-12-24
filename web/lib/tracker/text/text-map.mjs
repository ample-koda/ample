// The twin of src/Ample.Tracker/Contract/TrackerTextMap.cs,
// src/Ample.Tracker/Text/TextMap.cs: the same names, the same order of work, the same bits.
import { trackerPlace } from '../model/enums.mjs';
import { lexerCountLines, lexerIsSpace, lexerLineEnd } from './lexer.mjs';
import { TrackerColumn, textSpan } from './options.mjs';
import { rowTextRead } from './row-text.mjs';

// Where everything of a module stands in its text, and the way back. Null spans are things that are not in the text.
export class TrackerTextMap {
  byNumber = new Map();
  linesField = 0;
  // The text.
  text = null;
  // Its statements in order.
  sections = null;
  // The format it was read for.
  format = 0;

  // Makes it for a text and its statements.
  constructor(text, sections, format) {
    this.text = text;
    this.sections = sections;
    this.format = format;
    for (const s of sections) {
      let kind = TrackerTextMap.kindOf(s.keyword);
      if (kind < 0 || s.result === null || s.result.number < 0) continue;
      let key = kind * 100000 + s.result.number;
      if (!this.byNumber.has(key)) this.byNumber.set(key, s);
    }
  }

  static kindOf(keyword) { return (keyword === 'pattern' ? 0
    : keyword === 'instrument' ? 1 : keyword === 'sample' ? 2
    : keyword === 'sequence' ? 3 : keyword === 'channel' ? 4
    : keyword === 'tuning' ? 5 : keyword === 'plugin' ? 6 : keyword === 'raw-periods' ? 7 : -1); }

  // The statement with a first word and a number as it is written; null when there is none.
  find(keyword, number) {
    let key = TrackerTextMap.kindOf(keyword) * 100000 + number;
    return this.byNumber.has(key) ? this.byNumber.get(key) : null;
  }

  // The first statement with this first word.
  first(keyword) {
    for (const s of this.sections) {
      if (s.keyword === keyword) return s;
    }

    return null;
  }

  static spanOf(s) { return s === null ? null : textSpan(s.start, s.end - s.start); }

  lineOfRow(pattern, row) {
    let s = this.find('pattern', pattern);
    if (s === null || row < 0 || row >= s.result.rowLines.length || s.result.rowLines[row] < 0) return -1;
    return s.line + s.result.rowLines[row];
  }

  spanOfRow(pattern, row) {
    let s = this.find('pattern', pattern);
    if (s === null || row < 0 || row >= s.result.rowStarts.length || s.result.rowStarts[row] < 0) return null;
    let from = s.result.rowStarts[row], to = lexerLineEnd(s.text, from), brace = s.text.indexOf('}', from);
    if (brace >= 0 && brace < to && to === s.text.length && s.closed) to = brace;
    while (to > from && lexerIsSpace(s.text[to - 1])) to--;
    return textSpan(s.start + from, to - from);
  }

  spanOfCell(pattern, row, channel, column) {
    let span = this.spanOfRow(pattern, row);
    if (span === null) return null;
    let words = rowTextRead(this.text, span.start, span.start + span.length);
    for (const cell of words.cells) {
      if (cell.channel !== channel) continue;
      let at = cell.from + 1 + Math.min(column, 3);
      if (at >= cell.to) return null;
      let w = words.words[at];
      let parameter = words.words[cell.from + 1].value === 'PC' || words.words[cell.from + 1].value === 'PCs';
      if (column === TrackerColumn.Effect && !parameter) return textSpan(w.start, 1);
      if (column === TrackerColumn.Param && !parameter) return textSpan(w.start + 1, w.end - w.start - 1);
      return textSpan(w.start, w.end - w.start);
    }

    return null;
  }

  spanOfPattern(number) { return TrackerTextMap.spanOf(this.find('pattern', number)); }

  spanOfInstrument(number) { return TrackerTextMap.spanOf(this.find('instrument', number)); }

  spanOfSample(number) { return TrackerTextMap.spanOf(this.find('sample', number)); }

  spanOfSequence(number) { return TrackerTextMap.spanOf(this.find('sequence', number + 1)); }

  spanOfChannel(number) { return TrackerTextMap.spanOf(this.find('channel', number)); }

  // The statement that a place is in, or null.
  sectionAt(offset) {
    let low = 0, high = this.sections.length - 1;
    while (low <= high) {
      let middle = Math.trunc((low + high) / 2);
      let s = this.sections[middle];
      if (offset < s.start) high = middle - 1;
      else if (offset > s.end) low = middle + 1;
      else return s;
    }

    return null;
  }

  placeAt(offset) {
    offset = Math.min(this.text.length, Math.max(0, offset));
    let s = this.sectionAt(offset);
    let from = s === null ? 0 : s.start, line = (s === null ? 1 : s.line) + lexerCountLines(this.text, from, offset);
    let start = offset === 0 ? -1 : this.text.lastIndexOf('\n', offset - 1);
    let place = trackerPlace(line, offset - start);
    if (s === null || s.result === null) return place;
    let r = s.result;
    if (s.keyword === 'pattern') {
      place = ({ ...place, pattern: r.number });
      for (let row = 0; row < r.rowLines.length; row++) {
        if (r.rowLines[row] < 0 || s.line + r.rowLines[row] !== line || offset < s.start + r.rowStarts[row]) continue;
        return ({ ...place, row, channel: this.channelAt(s.start + r.rowStarts[row], offset) });
      }

      return place;
    }

    if (s.keyword !== 'sequence') return ({ ...place, field: r.number >= 0 ? `${s.keyword} ${r.number}` : s.keyword });
    for (let i = 0; i < r.orders.length; i++) {
      if (offset >= s.start + r.orders[i].start && offset <= s.start + r.orders[i].end) return ({ ...place, field: 'sequence',
        sequence: r.number - 1, order: i });
    }

    return ({ ...place, field: 'sequence', sequence: r.number - 1 });
  }

  // The channel of the cell that a place of a row is in, or -1.
  channelAt(start, offset) {
    let row = rowTextRead(this.text, start, lexerLineEnd(this.text, start));
    let found = -1;
    for (const cell of row.cells) {
      if (offset >= row.words[cell.from].start && cell.channel > 0) found = cell.channel;
    }

    return found;
  }

  get lines() { return this.linesField === 0 ? this.counted() : this.linesField; }

  counted() {
    this.linesField = 1 + lexerCountLines(this.text, 0, this.text.length);
    return this.linesField;
  }
}
