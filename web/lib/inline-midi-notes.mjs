// The notes line of a midi-clip that the inline note editor can open (the pencil in the gutter of the source editor). Pure: no DOM, no store.
import { isCompactMidiNotes } from './expanded-midi-notes.js';
import { asLines, readOneLine } from './one-line-block.mjs';

/** The lines of a song as the note editor reads them (CRLF read as LF). */
export const noteLinesOf = (source) => source.replace(/\r\n/g, '\n').split('\n');

function unquote(value) { return value.startsWith('"') && value.endsWith('"') ? value.slice(1, -1).replace(/\\(["\\nt])/g, (_, c) => ({ n: '\n', t: '\t' }[c] || c)) : value; }
export function head(line) {
  const match = /^\s*midi-clip\s+("(?:[^"\\]|\\.)*"|[^\s]+)\s+.*\{\s*$/.exec(readOneLine(line) ? line.slice(0, readOneLine(line).open + 1) : line);
  return match ? unquote(match[1]) : null;
}

/** The notes of the midi-clip named name, in the lines of the song (lineHint: the line of its header when known). */
export function locateLines(lines, name, lineHint = -1) {
  let first = lineHint >= 0 && head(lines[lineHint] || '') === name ? lineHint : lines.findIndex((line) => head(line) === name);
  if (first < 0) return null;
  lines = asLines(lines, first).lines;   // a clip on one line is written over several lines by the edit that changes it
  let depth = 1, close = -1, ppq = 1_000_000, notes = null;
  for (let i = first + 1; i < lines.length; i++) {
    const line = lines[i].trim();
    if (depth === 1) {
      const scale = /^ppq\s+(\d+)$/.exec(line);
      if (scale) ppq = Number(scale[1]);
      if (line.startsWith('notes ')) {
        if (line === 'notes {') {
          let nested = 1, end = i;
          for (let j = i + 1; j < lines.length; j++) {
            const item = lines[j].trim();
            if (item.endsWith('{')) nested++;
            else if (item === '}') nested--;
            if (!nested) { end = j; break; }
          }
          if (nested) return null;
          notes = { start: i, end, expanded: true, value: lines.slice(i, end + 1).map((x) => x.trimStart().replace(/^  /, '')).join('\n') };
          i = end;
        } else notes = { start: i, end: i, expanded: false, value: line.slice(6).trim().replace(/^"|"$/g, '') };
      }
    }
    if (line.endsWith('{')) { depth++; if (line === 'notes {' && notes?.expanded) depth--; }
    else if (line === '}' && --depth === 0) { close = i; break; }
  }
  if (close < 0) return null;
  if (!notes) notes = { start: close, end: close - 1, expanded: false, value: '' };
  return { lines, first, close, ppq, ...notes };
}

/** The header of the midi-clip a line belongs to: the nearest midi-clip header at or above it. */
export function clipAtLine(lines, lineIndex) {
  for (let i = lineIndex; i >= 0; i--) {
    const name = head(lines[i]);
    if (name) return { name, line: i };
  }
  return null;
}

/** Whether line lineIndex is the one-line notes of a midi-clip that the note editor can open. */
export function hasValidInlineNotesIn(lines, lineIndex) {
  if (!/^\s*notes\s+/.test(lines[lineIndex] || '') || lines[lineIndex].trim() === 'notes {') return false;
  const block = clipAtLine(lines, lineIndex);
  if (!block) return false;
  const info = locateLines(lines, block.name, block.line);
  return !!info && !info.expanded && info.start === lineIndex && isCompactMidiNotes(info.value, info.ppq);
}

/**
 * The indexes of every such line, for the gutter: the song is split once and only lines that start with notes are looked at
 * (it used to split the whole song for every line, on every key).
 */
export function inlineNoteLines(source) {
  const lines = noteLinesOf(source), found = [];
  for (let i = 0; i < lines.length; i++) if (/^\s*notes\s+/.test(lines[i]) && hasValidInlineNotesIn(lines, i)) found.push(i);
  return found;
}
