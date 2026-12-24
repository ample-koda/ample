// The twin of src/Ample.Tracker/Text/WordCursor.cs: the same names, the same order of work, the same bits.
import { numHex, numInt, numIsNumber, numParse, numShortest } from '../foundations/num.mjs';
import { TrackerSeverity, trackerIssue, trackerPlace } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { base64TextRead } from './base64-text.mjs';
import { Word, WordKind, lexerCountLines, lexerIsHex, lexerWords } from './lexer.mjs';
import { TextWords, textWordsNear } from './text-words.mjs';

// Reads the words of a statement one after the other, and reports what it cannot read.
export class WordCursor {
  textField = null;
  words = null;
  issues = null;
  place = null;
  last = null;
  at = 0;

  // Makes it for a statement; comments are left out.
  constructor(text, place, issues) {
    this.textField = text;
    this.place = place;
    this.issues = issues;
    this.words = [];
    for (const w of lexerWords(text, 0, text.length)) {
      if (w.kind !== WordKind.Comment) this.words.push(w);
    }

    this.last = new Word(WordKind.End, text.length, text.length, '', true);
  }

  // The next word; it stays.
  get peek() { return this.at < this.words.length ? this.words[this.at] : this.last; }

  // Whether there are no more words.
  get done() { return this.at >= this.words.length; }

  // Whether the next word starts as a number does.
  get isNumber() { return this.peek.kind === WordKind.Word && this.peek.value.length > 0 && numIsNumber(this.peek.value); }

  // The next word; it is taken.
  take() {
    let w = this.peek;
    this.at++;
    return w;
  }

  // Takes the next word when it is this one.
  takeIf(word) {
    if (this.peek.kind !== WordKind.Word || this.peek.value !== word) return false;
    this.at++;
    return true;
  }

  // Takes the next word when it is of this kind.
  takeKind(kind) {
    if (this.peek.kind !== kind) return false;
    this.at++;
    return true;
  }

  // Reports something wrong about a word.
  put(code, severity, message, w, fix = null) { this.issues.push(trackerIssue(code, severity, message,
    WordCursor.placeOf(this.textField, w.start, w.end), fix)); }

  // Reports an error about a word.
  error(code, message, w, fix = null) { this.put(code, TrackerSeverity.Error, message, w, fix); }

  // The place of a piece of a statement: its line from 0 and its columns from 1.
  static placeOf(text, start, end) {
    let line = lexerCountLines(text, 0, start), from = start === 0 ? -1 : text.lastIndexOf('\n', start - 1);
    return trackerPlace(line, start - from, Math.max(end, start + 1) - from);
  }

  // Skips the rest of the line, but no brace.
  skipLine() {
    if (!this.done) this.at++;
    while (!this.done && !this.peek.first && this.peek.kind !== WordKind.Open && this.peek.kind !== WordKind.Close) this.at++;
  }

  // Skips a block with everything in it.
  skipBlock() {
    let depth = 0;
    while (!this.done) {
      let w = this.take();
      if (w.kind === WordKind.Open) depth++;
      if (w.kind === WordKind.Close) depth--;
      if (depth <= 0) return;
    }
  }

  // Reports a word that the statement does not know.
  unknown(place) {
    let w = this.take();
    let names = [];
    for (const known of TextWords.All) {
      if (known.place === place) names.push(known.name);
    }

    let near = textWordsNear(w.value, [...names]);
    let end = near.length > 0 ? `; ${near} was meant?` : '.';
    let what = w.kind === WordKind.Text ? 'A text' : w.value;
    let message = w.kind === WordKind.Bad ? 'This text has no closing quote.' : `${what} has no meaning here${end}`;
    this.error('AMP7007', message, w, near.length > 0 ? `write ${near}` : null);
    if (w.kind === WordKind.Open) {
      this.at--;
      this.skipBlock();
    }
  }

  // A whole number in a range; else it is reported and the other value is given.
  int(what, from, to, otherwise) {
    let w = this.peek;
    let v = w.kind === WordKind.Word ? numInt(w.value, -2147483648) : -2147483648;
    if (v === -2147483648) {
      this.error('AMP7003', `${what} needs a whole number from ${from} to ${to}${WordCursor.behind(w)}`, w);
      if (w.kind === WordKind.Word && w.value.length > 0 && !(w.value[0] >= 'a' && w.value[0] <= 'z')) this.at++;
      return otherwise;
    }

    this.at++;
    if (v >= from && v <= to) return v;
    this.error('AMP7003', `${what} is ${from} to ${to}, not ${v}.`, w);
    return otherwise;
  }

  static behind(w) { return w.kind === WordKind.End ? '.' : w.kind === WordKind.Text ? ', not a text.' : `, not ${w.value}.`; }

  // A number with a point in a range.
  number(what, from, to, otherwise) {
    let w = this.peek;
    let v = w.kind === WordKind.Word ? numParse(w.value) : NaN;
    if (Number.isNaN(v)) {
      this.error('AMP7003', `${what} needs a number from ${numShortest(from)} to ${numShortest(to)}${WordCursor.behind(w)}`, w);
      if (w.kind === WordKind.Word && w.value.length > 0 && !(w.value[0] >= 'a' && w.value[0] <= 'z')) this.at++;
      return otherwise;
    }

    this.at++;
    if (v >= from && v <= to) return v;
    this.error('AMP7003', `${what} is ${numShortest(from)} to ${numShortest(to)}, not ${w.value}.`, w);
    return otherwise;
  }

  // A tempo in 1/10000 beats per minute.
  tempo(what, otherwise) { return (Math.floor(this.number(what, 1, 1000, otherwise / 10000.0) * 10000 + 0.5) | 0); }

  // A text in quotes.
  text(what) {
    let w = this.peek;
    if (w.kind === WordKind.Text) {
      this.at++;
      return w.value;
    }

    this.error('AMP7003', w.kind === WordKind.Bad ? `${what}: this text has no closing quote.`
      : `${what} needs a text in quotes${WordCursor.behind(w)}`, w);
    if (w.kind === WordKind.Bad) this.at++;
    return '';
  }

  // One of a list of words, by number; -1 and a report when it is none of them.
  choice(what, choices) {
    let w = this.peek;
    let found = w.kind === WordKind.Word ? choices.indexOf(w.value) : -1;
    if (found >= 0) {
      this.at++;
      return found;
    }

    let near = w.kind === WordKind.Word ? textWordsNear(w.value, choices) : '';
    let all = choices.join(', ');
    this.error('AMP7007', `${what} is one of: ${all}${WordCursor.behind(w)}`, w, near.length > 0 ? `write ${near}` : null);
    if (w.kind === WordKind.Word) this.at++;
    return -1;
  }

  // Two numbers with two points between them, as one number each; null and a report when it is no range.
  range(what, most) {
    let w = this.peek;
    let dots = w.kind === WordKind.Word ? w.value.indexOf('..') : -1;
    let from = dots > 0 ? numInt(w.value.slice(0, dots), -1) : -1, to = dots > 0 ? numInt(w.value.slice(dots + 2,
      dots + 2 + (w.value.length - dots - 2)), -1) : -1;
    if (w.kind === WordKind.Word) this.at++;
    if (from >= 0 && to >= from && to <= most) return Int32Array.of(from, to);
    this.error('AMP7003',
      `${what} needs two numbers such as 0..${Math.min(most, 100)}, the first not above the second and at most ${most}${WordCursor.behind(w)}`,
      w);
    return null;
  }

  // Six hex digits behind a hash sign; null and a report when it is none.
  color() {
    let w = this.take();
    if (w.kind === WordKind.Word && w.value.length === 7 && w.value[0] === '#') return numHex(w.value.slice(1, 1 + 6));
    this.error('AMP7003', `A colour is a hash sign and six hex digits, such as #FF8800${WordCursor.behind(w)}`, w);
    return null;
  }

  // Hex digits of a number of 64 behind an equals sign, in the lower case.
  hash() {
    let w = this.peek;
    if (this.takeKind(WordKind.Equals)) {
      w = this.take();
      let good = w.kind === WordKind.Word && w.value.length === 64;
      for (let i = 0; i < w.value.length && good; i++) good = lexerIsHex(w.value[i]);
      if (good) return w.value.toLowerCase();
    }

    this.error('AMP7026', 'A fingerprint is sha256= and 64 hex digits.', w);
    return '';
  }

  // Weights with commas between them.
  swing(what) {
    let w = this.take();
    let parts = w.value.split(',');
    let swing = new Uint32Array(parts.length);
    for (let i = 0; i < parts.length; i++) {
      let v = w.kind === WordKind.Word ? numParse(parts[i]) : NaN;
      if (!(v >= 0 && v <= 4294967295 && v === Math.floor(v)) || parts.length > ModelLimits.Rows) {
        this.error('AMP7003', `${what} is a row of whole numbers with commas, one for each row of a beat; 16777216 is even.`, w);
        return Uint32Array.of();
      }

      swing[i] = (v >>> 0);
    }

    return swing;
  }

  // The opening brace of a block; without it the statement is reported.
  open(what) {
    if (this.takeKind(WordKind.Open)) return true;
    this.error('AMP7005', `${what} needs a { here${WordCursor.behind(this.peek)}`, this.peek);
    return false;
  }

  // Whether a block goes on; its closing brace is taken.
  inside() { return !this.done && !this.takeKind(WordKind.Close); }

  // The bytes in a block of base64, or those of a list of hex pairs.
  base64(what) {
    let first = this.peek;
    let all = '';
    if (!this.open(what)) return Uint8Array.of();
    while (this.inside()) {
      let w = this.take();
      all += w.kind === WordKind.Equals ? '=' : w.value;
    }

    let bytes = base64TextRead(all);
    if (bytes !== null) return bytes;
    this.error('AMP7026', `${what} holds characters that are no base64.`, first);
    return Uint8Array.of();
  }

  // The hex pairs that stand next.
  hex() {
    let bytes = [];
    while (this.peek.kind === WordKind.Word && this.peek.value.length % 2 === 0
      && lexerIsHex(this.peek.value[0]) && numHex(this.peek.value.slice(0, 2)) >= 0) {
      let w = this.peek;
      for (let i = 0; i < w.value.length; i += 2) {
        let v = numHex(w.value.slice(i, i + 2));
        if (v < 0) return Uint8Array.from(bytes);
        bytes.push((v & 255));
      }

      this.at++;
    }

    return Uint8Array.from(bytes);
  }

  // What is left of a line that should have ended is reported.
  finish() {
    while (!this.done) {
      let w = this.peek;
      if (w.kind === WordKind.Close) {
        this.error('AMP7000', 'This brace closes nothing.', w);
        this.at++;
        continue;
      }

      this.unknown(this.place);
    }
  }
}
