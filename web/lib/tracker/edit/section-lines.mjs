// The twin of src/Ample.Tracker/Editing/SectionLines.cs: the same names, the same order of work, the same bits.
import { textPatch } from '../text/edit-contract.mjs';
import { WordKind, lexerIsSpace, lexerSkipSpace, lexerWords } from '../text/lexer.mjs';
import { rowTextRead } from '../text/row-text.mjs';

// A comment of a statement and the line that it belongs to.
export class KeptComment {
  // The first word of its line, or of the line under it, and how often that word came before.
  key = null;
  // The comment with its hash sign.
  text = null;
  // Whether it has a line of its own.
  alone = false;
  // Whether it found its place.
  placed = false;

  // Makes it.
  constructor(key, text, alone) {
    this.key = key;
    this.text = text;
    this.alone = alone;
  }
}

// Writes a statement again and keeps its comments.

// The first word of a line, and how often it came before in the same statement; the head and a closing brace have names of their own.
export function sectionLinesKeyOf(first, line, seen) {
  if (line === 0) return '';
  if (first.length > 0 && first[0] === '}') return '}';
  let n = seen.has(first) ? seen.get(first) : 0;
  seen.set(first, n + 1);
  return `${first} ${n}`;
}

export function sectionLinesFirstWord(line) {
  let from = lexerSkipSpace(line, 0, line.length), to = from;
  while (to < line.length && !lexerIsSpace(line[to])) to++;
  return line.slice(from, from + (to - from));
}

// The comment of a line, or an empty text.
export function sectionLinesCommentOf(line, row) {
  if (row) {
    let words = rowTextRead(line, 0, line.length);
    return words.comment < 0 ? '' : words.words[words.comment].value;
  }

  for (const w of lexerWords(line, 0, line.length)) {
    if (w.kind === WordKind.Comment) return w.value;
  }

  return '';
}

export function sectionLinesComments(text, pattern) {
  let found = [];
  let waiting = [];
  let seen = new Map();
  let lines = text.split('\n');
  for (let i = 0; i < lines.length; i++) {
    let line = lines[i], first = sectionLinesFirstWord(line);
    if (first.length === 0) continue;
    let comment = sectionLinesCommentOf(line, pattern && i > 0).trimEnd();
    if (first[0] === '#') {
      waiting.push(comment);
      continue;
    }

    let key = sectionLinesKeyOf(first, i, seen);
    for (const w of waiting) found.push(new KeptComment(key, w, true));
    waiting = [];
    if (comment.length > 0) found.push(new KeptComment(key, comment, false));
  }

  for (const w of waiting) found.push(new KeptComment('}', w, true));
  return found;
}

// The lines of a statement with the comments of the text that they replace.
export function sectionLinesWithComments(lines, old, pattern) {
  let comments = sectionLinesComments(old, pattern);
  if (comments.length === 0) return lines;
  let made = [];
  let seen = new Map();
  for (let i = 0; i < lines.length; i++) {
    let key = sectionLinesKeyOf(sectionLinesFirstWord(lines[i]), i, seen), behind = '';
    for (const c of comments) {
      if (c.placed || c.key !== key) continue;
      c.placed = true;
      if (c.alone) made.push('  ' + c.text);
      else behind += '  ' + c.text;
    }

    made.push(lines[i] + behind);
  }

  // A comment of a line that is gone stands in front of the last line, or in front of the whole statement when that is one line.
  let at = lines.length > 1 ? made.length - 1 : 0;
  for (const c of comments) {
    if (c.placed) continue;
    made.splice(at, 0, (lines.length > 1 ? '  ' : '') + c.text);
    at++;
  }

  return made;
}

// Changes of a text, in any order.
export class PatchList {
  patches = [];

  // A stretch of the text becomes another text; changes at one place come behind each other.
  put(start, length, text) { this.patches.push(textPatch(start, length, text)); }

  // The changes in order, apart from each other; null when two of them are about the same characters.
  sorted() {
    // Few and nearly in order: each goes to its place from the end.
    let sorted = [];
    for (const p of this.patches) {
      let at = sorted.length;
      while (at > 0 && (sorted[at - 1].start > p.start || (sorted[at - 1].start === p.start
        && p.length === 0 && sorted[at - 1].length > 0))) at--;
      sorted.splice(at, 0, p);
    }

    let made = [];
    for (const p of sorted) {
      if (made.length === 0) {
        made.push(p);
        continue;
      }

      let last = made[made.length - 1];
      let end = last.start + last.length;
      if (p.start < end) return null;
      if (p.start === end) {
        made[made.length - 1] = textPatch(last.start, last.length + p.length, last.replacement + p.replacement);
      } else made.push(p);
    }

    return made;
  }

  // A text with changes in it.
  static patched(text, patches) {
    let made = [];
    let at = 0;
    for (const p of patches) {
      made.push(text.slice(at, at + (p.start - at)));
      made.push(p.replacement);
      at = p.start + p.length;
    }

    made.push(text.slice(at, at + (text.length - at)));
    return made.join('');
  }
}
