// The drums part of the source editors (web and Remix): the gutter controls of a pattern line (twin of DrumLineActions.Gutter in
// src/Ample.Language/DrumLineActions.cs), the hint after each voice of a one-line pattern and the text of a folded one. Pure: no DOM.
import { collapseBlock, isOpener, laneHint, patternSummary, expandPattern, withoutComment } from './drum-pattern-block.mjs';

const SINCE = 2;
const indentOf = (s) => s.length - s.trimStart().length;

/** Whether a line lies in the body of a drums block: the nearest line above it with less indent is the head of a drums block. */
export function inDrums(lines, line) {
  const own = indentOf(lines[line]);
  for (let k = line - 1; k >= 0; k--) {
    const t = lines[k].trim();
    if (!t || t[0] === '#' || indentOf(lines[k]) >= own) continue;
    return /^drums[ \t]/.test(t) && t.endsWith('{');
  }
  return false;
}

/** The steps of a bar (the block's steps, else four a beat) and the beats of a bar (the meter of the composition line, else 4). */
export function meterAt(lines, line) {
  let beats = 4;
  for (const raw of lines) {
    if (!/^\s*(?:composition|project)\b/.test(raw)) continue;
    const m = /\bmeter\s+(\d+)\/(\d+)/.exec(withoutComment(raw));
    if (m && Number(m[2]) > 0) beats = (4 * Number(m[1])) / Number(m[2]);
    break;
  }
  let head = line;
  while (head > 0 && !(/^\s*drums\b/.test(lines[head]) && lines[head].trimEnd().endsWith('{'))) head--;
  for (let k = head + 1; k < lines.length && lines[k].trim() !== '}'; k++) {
    const m = /^steps\s+(\d+)$/.exec(withoutComment(lines[k]).trim());
    if (m && Number(m[1]) >= 1) return { steps: Number(m[1]), beats };
  }
  return { steps: Math.max(1, Math.round(4 * beats)), beats };
}

/** The value of a one-line pattern of a drums block that holds only that statement (no ; after a space), or null. */
export function compactAt(lines, line) {
  const t = withoutComment(lines[line] ?? '').trim();
  if (!t.startsWith('pattern ') || isOpener(t) || !inDrums(lines, line)) return null;
  if (/;(\s|$)/.test(t)) return null;
  return t.slice('pattern '.length).trim();
}

/** The opener and closer lines of the expanded pattern a line lies in, or null. */
export function bodyAt(lines, line) {
  let open = -1;
  for (let k = line; k >= 0; k--) {
    const t = withoutComment(lines[k]).trim();
    if (isOpener(t)) { open = k; break; }
    if (k < line && (t === '}' || t.endsWith('{'))) return null;
  }
  if (open < 0 || !inDrums(lines, open)) return null;
  for (let k = open + 1; k < lines.length; k++) {
    if (withoutComment(lines[k]).trim() !== '}') continue;
    return indentOf(lines[k]) < indentOf(lines[open]) || k < line ? null : { open, close: k };
  }
  return null;
}

/** The drums controls of a line: fold and + on a one-line pattern, - on the opener of an expanded one. */
export function drumGutter(lines, line, version) {
  const value = compactAt(lines, line);
  if (value !== null && patternSummary(value, 16)) {
    const marks = [{ kind: 'fold', glyph: '▸', tooltip: 'Fold line', actionId: null, source: 'drums' }];
    const { steps, beats } = meterAt(lines, line);
    if (version >= SINCE && expandPattern(value, steps, beats)) marks.push({ kind: 'expand', glyph: '+', tooltip: 'Expand pattern', actionId: 'drums.expand' });
    return marks;
  }
  if (version >= SINCE && isOpener(lines[line])) {
    const body = bodyAt(lines, line);
    if (body && collapseBlock(lines.slice(body.open, body.close + 1))) {
      return [{ kind: 'collapse', glyph: '-', tooltip: 'Collapse pattern', actionId: 'drums.collapse' }];
    }
  }
  return [];
}

/** The text of a folded one-line pattern ("pattern 4 voices · 13 hits · 1 bar") and where the fold starts (the column after "pattern "). */
export function drumFold(lines, line) {
  const value = compactAt(lines, line);
  if (value === null) return null;
  const raw = lines[line];
  return { from: raw.indexOf('pattern') + 'pattern '.length, text: patternSummary(value, meterAt(lines, line).steps) };
}

/** The hints after the voices of a one-line pattern: [{ column, text }] (the column after each voice). */
export function drumHints(lines, line) {
  if (compactAt(lines, line) === null) return [];
  const { steps, beats } = meterAt(lines, line);
  const raw = withoutComment(lines[line]), out = [];
  const stop = (c) => c === ' ' || c === '\t' || c === '"' || c === '|' || c === ';';
  for (let k = raw.indexOf('pattern') + 'pattern'.length; k < raw.length;) {
    if (stop(raw[k])) { k++; continue; }
    const s = k;
    while (k < raw.length && !stop(raw[k])) k++;
    const text = laneHint(raw.slice(s, k), steps, beats);
    if (text) out.push({ column: k, text });
  }
  return out;
}
