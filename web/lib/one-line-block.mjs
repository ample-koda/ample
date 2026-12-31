// A block on one line (`synth lead { release 200 ms; attack 5 ms }`): the JavaScript twin of Ample.Language.OneLineBlock and SpreadText
// (src/Ample.Language/OneLineBlock.cs, SpreadText.cs). The readers of the web go through the lines of a block: they get the block over several lines here, with the way
// back to the text as it is written. Shared corpus: spec-tests/one-line-block/cases.json. Pure. @ample:one-line-block
import { braceBalance, sectionStart } from './sections.mjs';
import { escapes } from './quotes.mjs';

// a line that starts with one of these is something else than a block, also with braces on it
const NO_BLOCK = new Set(['ample', 'blob', 'component', 'composition', 'dynamic', 'embedded', 'error', 'features', 'group', 'helper', 'import', 'layout', 'let', 'lint',
  'module', 'project', 'settings', 'strict', 'timeline', 'type', 'ui', 'view']);
// the bodies with a text of their own, by the type of the block
const OWN_TEXT = { sequencer: 'sequence', tracker: 'source', drums: 'pattern', 'midi-clip': 'notes', rewind: 'scratch' };
const HEADER_START = /^\s*([A-Za-z][\w./-]*(?:@[~^]?[\w.-]+)?)[ \t]+(?:"(?:[^"\\]|\\.)*"|[^\s{"]+)/;
const isSpace = (c) => c === ' ' || c === '\t';

// the brace that opens the block, or -1; what a header does not have before it (a ( or an =) means another kind of line
function opening(line) {
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const c = line[i];
    if (quoted) {
      if (escapes(line, i, true)) i++;
      else if (c === '"') quoted = false;
    } else if (c === '"') quoted = true;
    else if (c === '#' || c === '(' || c === '=' || c === '}') return -1;
    else if (c === '{') return i;
  }
  return -1;
}

/**
 * Whether a line has a block with its closing brace on it, and what is in it: { open, items: [{ text, column }], close, comment, problem } (columns from 0), or null when
 * the line is something else. problem is the column of what cannot be read, else null.
 */
export function readOneLine(line) {
  const text = String(line ?? '');
  if (!text.includes('}')) return null;
  const head = HEADER_START.exec(text);
  if (!head || NO_BLOCK.has(head[1])) return null;
  const open = opening(text);
  if (open < head[0].length) return null;
  const own = OWN_TEXT[head[1]], items = [];
  let start = -1, last = 0, spaces = 0, depth = 0, quoted = false, section = false;
  const take = () => { if (start >= 0) items.push({ text: text.slice(start, last), column: start }); start = -1; section = false; };
  const refused = (at) => ({ open, items, close: -1, comment: '', problem: at });
  for (let i = open + 1; i < text.length; i++) {
    const c = text[i];
    if (quoted) {
      if (escapes(text, i, true)) i++;
      else if (c === '"') quoted = false;
      last = Math.min(i + 1, text.length);
      continue;
    }
    if (isSpace(c)) { spaces++; continue; }
    if (c === '#' && !/[\p{L}\p{Nd}]/u.test(text[i - 1])) {
      const colour = start >= 0 && /[A-Za-z0-9]/.test(text[i + 1] ?? '') && !/[ \t]/.test(text.slice(start, i).trimEnd());
      if (!colour) return refused(i);
    }
    if (depth === 0 && c === '}') {
      take();
      const after = text.slice(i + 1).trim();
      if (after && after[0] !== '#') return refused(i + 1 + (text.length - i - 1 - text.slice(i + 1).trimStart().length));
      return { open, items, close: i, comment: after, problem: null };
    }
    if (depth === 0 && c === ';' && (i + 1 >= text.length || isSpace(text[i + 1]) || text[i + 1] === '}' || text[i + 1] === ';')) { take(); spaces = 0; continue; }
    // two spaces end an item where the next one can start: with a letter (not before a |> or a number, which go on with it), and not inside a cable that still
    // waits for its block or its input (from  a.audio  ->  audio1 is one cable, as it is over several lines)
    const waits = start >= 0 && /^from(?:$|[ \t].*->$)/.test(text.slice(start, last));
    if (depth === 0 && spaces >= 2 && /[A-Za-z]/.test(c) && !waits) take();
    if (start < 0) {
      start = i;
      const kind = sectionStart(text.slice(i));
      section = kind !== null;
      if (own && kind === own) return refused(i);
    }
    spaces = 0;
    last = i + 1;
    // quotes-ok: the rule is asked at the top of this loop, where the text is walked
    if (c === '"') quoted = true;
    else if (c === '{' || c === '(' || c === '[') depth++;
    else if (c === '}' || c === ')' || c === ']') {
      depth = Math.max(0, depth - 1);
      if (depth === 0 && c === '}' && section) take();
    }
  }
  return null;
}

/** The same block over several lines: the header with its brace, each setting on a line of its own, and the closing brace. A comment after it goes first in the block. */
export function blockLines(line, form = readOneLine(line)) {
  const indent = line.slice(0, line.length - line.trimStart().length);
  return [line.slice(0, form.open + 1), ...(form.comment ? [`${indent}  ${form.comment}`] : []), ...form.items.map((s) => `${indent}  ${s.text}`), `${indent}}`];
}

/**
 * The lines of a song with the block on line `header` over several lines: { lines, spread, here, there }. `here(line, column)` gives the place in the lines as they were,
 * `there(line, column)` the other way. A block that is not on one line gives the same lines.
 */
export function asLines(lines, header) {
  const raw = lines[header] ?? '', form = raw.includes('}') ? readOneLine(raw.replace(/\r$/, '')) : null;
  if (!form || form.problem !== null) {
    const same = (line, column = 0) => ({ line, column });
    return { lines, spread: false, here: same, there: same };
  }
  const block = blockLines(raw.replace(/\r$/, ''), form), added = block.length - 1;
  const indent = raw.length - raw.trimStart().length + 2;
  const places = [[0, 0], ...(form.comment ? [[raw.lastIndexOf(form.comment), indent]] : []), ...form.items.map((s) => [s.column, indent]), [form.close, indent - 2]];
  const here = (line, column = 0) => {
    if (line < header) return { line, column };
    if (line > header + added) return { line: line - added, column };
    const [at, from] = places[line - header];
    return { line: header, column: at + Math.max(0, column - from) };
  };
  const there = (line, column = 0) => {
    if (line !== header) return { line: line > header ? line + added : line, column };
    // the place that begins last before the column: the comment stands first in the block and last on the line, so the places are not in the order of the line
    let k = 0;
    places.forEach(([at], i) => { if (at <= column && at >= places[k][0]) k = i; });
    return { line: header + k, column: Math.min(places[k][1] + column - places[k][0], block[k].length) };
  };
  return { lines: [...lines.slice(0, header), ...block, ...lines.slice(header + 1)], spread: true, here, there };
}

/**
 * An edit of a block by its lines: change(lines) gives { lines } or { error }. A block on one line is written over several lines first, in the same edit; an edit that is
 * refused, or that changes nothing, leaves the block as it is.
 */
export function onLines(lines, header, change) {
  const at = asLines(lines, header), made = change(at.lines);
  if (!at.spread || !made?.lines) return made;
  return made.lines.length === at.lines.length && made.lines.every((l, i) => l === at.lines[i]) ? { ...made, lines } : made;
}

/**
 * Whether the lines of a song, one after the other, stand in a block over several lines, so that a section in it is never taken for a block: opens(line) for a line outside
 * one, holds(line) for every line. By the braces, as the parser reads them; the text of a sequence or a source has braces of its own and ends at the } under the word.
 */
function insideBlock() {
  let depth = 0, opener = null;
  const indentOf = (l) => l.length - l.trimStart().length;
  return {
    opens(line) { depth = Math.max(0, braceBalance(line)); return depth > 0; },
    holds(line) {
      if (depth === 0) return false;
      if (opener !== null) {
        const indent = indentOf(opener), own = indentOf(line);
        if (line.trim() === '}' && line.slice(0, own) === opener.slice(0, indent)) { opener = null; return true; }
        if (!opener.trimStart().startsWith('source') || own >= line.length || own >= indent || line.slice(0, own).includes('\t')) return true;
        opener = null;
      }
      if (depth === 1 && /^(sequence|source) \{/.test(line.trimStart()) && braceBalance(line) > 0) { opener = line; return true; }
      depth = Math.max(0, depth + braceBalance(line));
      return true;
    },
  };
}

/**
 * The text of a song with every block on one line over several lines: { text, line(n), offset(n), back(next) }, or null when it has none. `line` and `offset` give the
 * place in the text as it is written of a line (from 0) and of an offset of the spread text; `back` puts the blocks that an edit left alone on their one line again.
 */
export function spreadSong(text) {
  const source = String(text ?? '');
  if (!/^[ \t]*[A-Za-z][^\n]*\{[^\n]*\}/m.test(source)) return null;
  const out = [], origin = [], offsets = [], blocks = new Map();   // offsets: [offset in the spread text, offset in the source, length] for each line
  const inside = insideBlock();
  let from = 0, to = 0, comment = false, found = false;
  source.split('\n').forEach((raw, number) => {
    const line = raw.replace(/\r$/, ''), end = raw.slice(line.length), bare = line.trim(), indent = line.length - line.trimStart().length;
    let block = null, form = null;
    if (comment || line.trimStart().startsWith('/*')) comment = !line.includes('*/');
    else if (!inside.holds(line) && /^[A-Za-z]/.test(bare) && !inside.opens(line) && (form = readOneLine(line)) && form.problem === null) block = blockLines(line, form);
    if (block) { found = true; if (!blocks.has(block[0])) blocks.set(block[0], { block, line }); }
    const columns = block ? [0, ...(form.comment ? [line.lastIndexOf(form.comment) - indent - 2] : []), ...form.items.map((s) => s.column - indent - 2), form.close - indent] : [0];
    (block ?? [line]).forEach((one, k) => {
      offsets.push([to, from + columns[k], one.length]);
      out.push(one + end);
      origin.push(number);
      to += one.length + end.length + 1;
    });
    from += raw.length + 1;
  });
  if (!found) return null;
  const line = (n) => origin[n] ?? origin.at(-1) + n - (origin.length - 1);
  const offset = (n) => {
    let k = offsets.length - 1;
    while (k > 0 && offsets[k][0] > n) k--;
    return offsets[k][1] + (n - offsets[k][0]);
  };
  const back = (next) => {
    const lines = next.split('\n'), result = [], bare = (l) => l?.replace(/\r$/, '');
    for (let i = 0; i < lines.length; i++) {
      const part = blocks.get(bare(lines[i]));
      if (!part || !part.block.every((l, k) => bare(lines[i + k]) === l)) { result.push(lines[i]); continue; }
      i += part.block.length - 1;
      result.push(part.line + (lines[i].endsWith('\r') ? '\r' : ''));
    }
    return result.join('\n');
  };
  return { text: out.join('\n'), line, offset, back };
}

/** The song for something that only reads it: the text with every block over several lines. */
export const songOverLines = (text) => spreadSong(text)?.text ?? String(text ?? '');
