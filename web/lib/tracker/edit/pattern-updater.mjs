// The twin of src/Ample.Tracker/Editing/PatternUpdater.cs: the same names, the same order of work, the same bits.
import { same } from '../base.mjs';
import { numText } from '../foundations/num.mjs';
import { cellTextIsEmpty } from '../text/cell-text.mjs';
import { lexerLineEnd, lexerSkipSpace } from '../text/lexer.mjs';
import { patternParserBrace } from '../text/pattern-parser.mjs';
import { rowTextChannelWidth, rowTextRead, rowTextRowWidth, rowTextWrite } from '../text/row-text.mjs';
import { soundWriterPatternHead } from '../text/sound-writer.mjs';

// Changes the rows of a pattern in its text, one by one.
export class PatternUpdater {
  s = null;
  old = null;
  now = null;
  before = 0;
  after = 0;
  patches = null;
  newline = null;
  brace = 0;
  close = 0;

  // Makes it for the statement of a pattern.
  constructor(s, old, now, before, after, patches, newline) {
    this.s = s;
    this.old = old;
    this.now = now;
    this.before = before;
    this.after = after;
    this.patches = patches;
    this.newline = newline;
    this.brace = patternParserBrace(s.text);
    this.close = this.closingLine();
  }

  // Whether the rows stand on lines of their own, between the brace and the closing brace.
  get canRows() { return this.close > 0; }

  // The start of the line with the closing brace; -1 when there is none, or when there is a row behind the opening one.
  closingLine() {
    if (this.brace < 0) return -1;
    let end = lexerLineEnd(this.s.text, this.brace), p = lexerSkipSpace(this.s.text, this.brace + 1, end);
    if (p < end && this.s.text[p] !== '#') return -1;
    for (let at = end + 1; at < this.s.text.length; at = lexerLineEnd(this.s.text, at) + 1) {
      p = lexerSkipSpace(this.s.text, at, this.s.text.length);
      if (p < this.s.text.length && this.s.text[p] === '}') return at;
    }

    return -1;
  }

  // The first line, when it says something else.
  head(from, to) {
    if (soundWriterPatternHead(1, this.old) !== soundWriterPatternHead(1, this.now)) {
      this.patches.put(this.s.start, this.brace + 1, soundWriterPatternHead(to, this.now));
      return;
    }

    let at = this.s.result.at;
    if (from !== to) this.patches.put(this.s.start + at.start, at.end - at.start, numText(to));
  }

  sameRow(row) {
    if (row >= this.old.rows || row >= this.now.rows || this.before !== this.after) return false;
    for (let c = 0; c < Math.max(this.old.channels, this.now.channels); c++) {
      let one = c < this.old.channels, two = c < this.now.channels;
      if (one && two && !same(this.old.cells[row * this.old.channels + c], this.now.cells[row * this.now.channels + c])) return false;
      if (one !== two && !cellTextIsEmpty(one ? this.old.cells[row * this.old.channels
        + c] : this.now.cells[row * this.now.channels + c])) return false;
    }

    return true;
  }

  // The rows that say something else.
  rows() {
    let starts = this.s.result.rowStarts;
    let next = this.close, rowWidth = rowTextRowWidth(this.now.rows), channelWidth = rowTextChannelWidth(this.now);
    let places = [];
    for (let row = Math.max(starts.length, this.now.rows) - 1; row >= 0; row--) {
      if (row < starts.length && starts[row] >= 0) next = this.lineStart(starts[row]);
      places.push(next);
    }

    for (let row = 0; row < places.length; row++) {
      let written = row < starts.length && starts[row] >= 0;
      if (this.sameRow(row) || (!written && row >= this.now.rows)) continue;
      let line = row < this.now.rows ? rowTextWrite(this.now, row, rowWidth, channelWidth, this.after) : '';
      let place = places[places.length - 1 - row];
      if (written) this.row(row, place, starts[row], line, rowWidth);
      else if (line.length > 0) this.patches.put(this.s.start + place, 0, line + this.newline);
    }
  }

  lineStart(at) { return at === 0 ? 0 : this.s.text.lastIndexOf('\n', at - 1) + 1; }

  // A row that is written gets other cells, or goes; its comment stays.
  row(row, place, start, line, rowWidth) {
    let end = lexerLineEnd(this.s.text, start);
    let words = rowTextRead(this.s.text, start, end);
    let count = words.comment < 0 ? words.words.length : words.comment, last = words.words[count - 1].end;
    if (line.length > 0) {
      if (this.s.text.slice(place, place + (last - place)) !== line) this.patches.put(this.s.start + place, last - place, line);
      return;
    }

    if (words.comment < 0) {
      this.patches.put(this.s.start + place, Math.min(end + 1, this.s.text.length) - place, '');
    } else if (row >= this.now.rows) this.patches.put(this.s.start + place, words.words[words.comment].start - place, '  ');
    else if (!words.star) {
      this.patches.put(this.s.start + place, last - place, `  ${numText(row).padStart(rowWidth)}  *`);
    }
  }
}
