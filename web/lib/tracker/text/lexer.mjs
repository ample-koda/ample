// The twin of src/Ample.Tracker/Text/Lexer.cs: the same names, the same order of work, the same bits.
import { numHex, numToHex } from '../foundations/num.mjs';

// The kinds of words.
export const WordKind = Object.freeze({
  // Letters, digits and signs without a space.
  Word: 0,
  // A text in quotes.
  Text: 1,
  // An open brace.
  Open: 2,
  // A closing brace.
  Close: 3,
  // A bar.
  Bar: 4,
  // An equals sign.
  Equals: 5,
  // A comment, to the end of the line.
  Comment: 6,
  // A line that starts with a bar: its text is taken as it is.
  Line: 7,
  // A quote that is not closed.
  Bad: 8,
  // Behind the last word.
  End: 9,
});

// One word with its place.
export class Word {
  // What it is.
  kind = 0;
  // Its first character.
  start = 0;
  // Behind its last character.
  end = 0;
  // The word; of a text what the quotes hold.
  value = null;
  // Whether it is the first of its line.
  first = false;

  // Makes it.
  constructor(kind, start, end, value, first) {
    this.kind = kind;
    this.start = start;
    this.end = end;
    this.value = value;
    this.first = first;
  }
}

// A statement of a text, with everything up to its closing brace.
export class TextSection {
  // Its first word.
  keyword = null;
  // Its first character in the whole text.
  start = 0;
  // Behind its last character.
  end = 0;
  // The line of its first character, from 1.
  line = 0;
  // How many lines it has.
  lines = 0;
  // Its characters.
  text = null;
  // Whether every brace is closed.
  closed = false;
  // What it says; null until it is read.
  result = null;
  // How far its first character is from the margin.
  indent = 0;
  // The format it was read for.
  readAs = -1;

  // Makes it.
  constructor(keyword, start, end, line, lines, text, closed) {
    this.keyword = keyword;
    this.start = start;
    this.end = end;
    this.line = line;
    this.lines = lines;
    this.text = text;
    this.closed = closed;
  }

  // The same statement at another place.
  moved(by, lines) { return Object.assign(new TextSection(this.keyword, this.start + by, this.end + by, this.line + lines, this.lines,
    this.text, this.closed), { result: this.result, readAs: this.readAs, indent: this.indent }); }
}

// Cuts a text into statements and words.
export const Lexer = {
  // Statements that also end a section in front of them that was never closed. Words that an instrument knows too are not among them.
  Enders: ['pattern', 'instrument', 'sequence', 'sample', 'channel', 'message', 'macros', 'chunk', 'history', 'tracker'],
};

// Whether a character parts words.
export function lexerIsSpace(c) { return c === ' ' || c === '\t' || c === '\r' || c === '\uFEFF'; }

// The first character from a place on that is no space, or the end.
export function lexerSkipSpace(text, from, to) {
  while (from < to && lexerIsSpace(text[from])) from++;
  return from;
}

// The end of a line: the place of the line feed, or the end of the text.
export function lexerLineEnd(text, from) {
  let at = text.indexOf('\n', from);
  return at < 0 ? text.length : at;
}

// The letters, digits and hyphens from a place on.
export function lexerName(text, from, to) {
  let end = from;
  while (end < to && ((text[end] >= 'a' && text[end] <= 'z')
    || (text[end] >= 'A' && text[end] <= 'Z') || (text[end] >= '0' && text[end] <= '9') || text[end] === '-')) end++;
  return text.slice(from, from + (end - from));
}

// Adds the statements from a place on (the start of a line). It ends at the first of the stops that it comes to with no brace open, and
// gives it; else -1.
export function lexerSections(text, from, line, stops, found) {
  let at = from, depth = 0, start = -1, first = 0, next = 0;
  let keyword = '';
  while (at < text.length) {
    if (depth === 0 && start < 0) {
      while (next < stops.length && stops[next] < at) next++;
      if (next < stops.length && stops[next] === at) return at;
    }

    let end = lexerLineEnd(text, at), p = lexerSkipSpace(text, at, end);
    if (depth > 0 && p === at && p < end && lexerEnds(text, p, end)) {
      found.push(lexerMake(text, keyword, start, at, first, line - first, false));
      depth = 0;
      start = -1;
    }

    if (depth === 0 && p < end && text[p] !== '#') {
      start = p;
      first = line;
      keyword = lexerName(text, p, end);
    }

    if (start >= 0 && (depth === 0 || p === end || text[p] !== '|')) depth = lexerDepth(text, p, end, depth);
    if (start >= 0 && depth <= 0) {
      found.push(lexerMake(text, keyword, start, end, first, line - first + 1, depth === 0));
      start = -1;
      depth = 0;
    }

    line++;
    at = end + 1;
  }

  if (start >= 0) found.push(lexerMake(text, keyword, start, text.length, first, line - first, false));
  return -1;
}

export function lexerMake(text, keyword, start, end, line, lines, closed) {
  while (end > start && (lexerIsSpace(text[end - 1]) || text[end - 1] === '\n')) end--;
  let indent = start === 0 ? 0 : start - text.lastIndexOf('\n', start - 1) - 1;
  return Object.assign(new TextSection(keyword, start, end, line, lines, text.slice(start, start + (end - start)), closed), { indent });
}

// Whether a line that starts at the margin starts a statement, though a brace is still open.
export function lexerEnds(text, from, end) {
  let c = text[from];
  if (c < 'a' || c > 'z') return false;
  return Lexer.Enders.indexOf(lexerName(text, from, end)) >= 0;
}

// The braces that are open behind a line.
export function lexerDepth(text, from, end, depth) {
  let quoted = false, row = from < end && text[from] >= '0' && text[from] <= '9';
  for (let i = from; i < end; i++) {
    let c = text[i];
    if (quoted) {
      if (c === '\\') i++;
      // quotes-ok: the pattern text of a tracker has its own reader; a backslash takes the next character there too
      else if (c === '"') quoted = false;
    } else if (c === '"') {
      quoted = !row;
    } else if (c === '#' && (i === from || lexerIsSpace(text[i - 1])) && !lexerIsColor(text, i, end) && !(row && lexerIsHexPair(text,
      i + 1, end))) {
      break;
    } else if (c === '{') {
      depth++;
    } else if (c === '}') {
      depth--;
    }
  }

  return depth;
}

// Whether a hash sign starts a colour: six hex digits behind the word color.
export function lexerIsColor(text, at, end) {
  if (at + 7 > end || (at + 7 < end && !lexerIsSpace(text[at + 7]))) return false;
  for (let i = 1; i <= 6; i++) {
    if (!lexerIsHex(text[at + i])) return false;
  }

  let p = at;
  while (p > 0 && lexerIsSpace(text[p - 1])) p--;
  return p >= 5 && text.slice(p - 5, p - 5 + 5) === 'color';
}

// Whether a character is a hex digit.
export function lexerIsHex(c) { return (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'); }

// Whether two hex digits stand alone at a place.
export function lexerIsHexPair(text, at, end) { return at + 2 <= end
  && lexerIsHex(text[at]) && lexerIsHex(text[at + 1]) && (at
  + 2 === end || lexerIsSpace(text[at + 2]) || text[at + 2] === '|' || text[at + 2] === '\n'); }

// The words of a piece of a text, line by line.
export function lexerWords(text, from, to) {
  let words = [];
  let at = from;
  while (at < to) {
    let end = Math.min(lexerLineEnd(text, at), to), p = lexerSkipSpace(text, at, end);
    if (p < end && text[p] === '|') {
      let last = end > p && text[end - 1] === '\r' ? end - 1 : end;
      words.push(new Word(WordKind.Line, p, last, text.slice(p + 1, p + 1 + (last - p - 1)), true));
    } else {
      lexerLine(text, p, end, words);
    }

    at = end + 1;
  }

  return words;
}

export function lexerLine(text, p, end, words) {
  let first = true;
  while (p < end) {
    let c = text[p];
    let start = p;
    let kind = WordKind.Word;
    let value = '';
    if (c === '#' && !lexerIsColor(text, p, end)) {
      p = end > start && text[end - 1] === '\r' ? end - 1 : end;
      kind = WordKind.Comment;
      value = text.slice(start, start + (p - start));
    } else if (c === '"') {
      p = lexerQuote(text, start, end);
      kind = p < 0 ? WordKind.Bad : WordKind.Text;
      if (p < 0) p = end;
      value = kind === WordKind.Bad ? text.slice(start, start + (p - start)) : lexerUnquote(text, start + 1, p - 1);
    } else if (c === '{' || c === '}' || c === '|' || c === '=') {
      p++;
      kind = c === '{' ? WordKind.Open : c === '}' ? WordKind.Close : c === '|' ? WordKind.Bar : WordKind.Equals;
      value = text.slice(start, start + 1);
    } else {
      while (p < end && !lexerIsSpace(text[p]) && text[p] !== '{'
        && text[p] !== '}' && text[p] !== '|' && text[p] !== '=' && text[p] !== '"') p++;
      value = text.slice(start, start + (p - start));
    }

    words.push(new Word(kind, start, p, value, first));
    first = false;
    p = lexerSkipSpace(text, p, end);
  }
}

// Behind the closing quote, or -1.
export function lexerQuote(text, start, end) {
  for (let i = start + 1; i < end; i++) {
    if (text[i] === '\\') i++;
    else if (text[i] === '"') return i + 1;
  }

  return -1;
}

export function lexerUnquote(text, from, to) {
  let value = [];
  for (let i = from; i < to; i++) {
    let c = text[i];
    if (c !== '\\' || i + 1 >= to) {
      value.push(c);
      continue;
    }

    let e = text[++i];
    if (e === 'n') value.push('\n');
    else if (e === 't') value.push('\t');
    else if (e === 'x' && i + 2 < to && lexerIsHex(text[i + 1]) && lexerIsHex(text[i + 2])) {
      value.push(String.fromCharCode(numHex(text.slice(i + 1, i + 1 + 2))));
      i += 2;
    } else value.push(e);
  }

  return value.join('');
}

// A text in quotes.
export function lexerQuoted(value) {
  let text = [];
  text.push('"');
  for (let i = 0; i < value.length; i++) {
    let c = value[i];
    if (c === '"' || c === '\\') text.push('\\');
    if (c === '\n') text.push('\\n');
    else if (c === '\t') text.push('\\t');
    else if (c < ' ' || c === '\u007F' || c === '\uFEFF') text.push('\\x' + numToHex(c.charCodeAt(0) & 255, 2));
    else text.push(c);
  }

  text.push('"');
  return text.join('');
}

// How many line feeds a piece of a text has.
export function lexerCountLines(text, from, to) {
  let count = 0;
  for (let at = text.indexOf('\n', from); at >= 0 && at < to; at = text.indexOf('\n', at + 1)) count++;
  return count;
}
