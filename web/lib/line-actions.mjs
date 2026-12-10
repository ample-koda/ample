// The controls in the gutter of the source editors (web and Remix): the twin of LineActions.GutterAt (src/Ample.Language/LineActions.cs). A control
// with an actionId runs the code action of the language server whose data.id is that id, so the text change itself comes from C# only; a control
// without one (fold) is a view of the editor. A new kind (drums) is one more function in PROVIDERS. Pure: no DOM.
import { NOTE_LINES_FROM, blockAt, readCompact } from './note-lines.mjs';
import { drumGutter } from './drum-line-actions.mjs';

/** Whether a line lies in the body of a midi-clip: the nearest line above it with less indent is the head of a midi-clip. */
export function inMidiClip(lines, line) {
  const indent = (s) => s.length - s.trimStart().length;
  const own = indent(lines[line]);
  for (let k = line - 1; k >= 0; k--) {
    const t = lines[k].trim();
    if (!t || t[0] === '#' || indent(lines[k]) >= own) continue;
    return /^midi-clip[ \t]/.test(t) && t.endsWith('{');
  }
  return false;
}

/** The notes controls of a line: fold and expand on a notes line, collapse on the head of an expanded block. */
export function noteGutter(lines, line, version) {
  if (readCompact(lines[line]) && inMidiClip(lines, line)) {
    const marks = [{ kind: 'fold', glyph: '▸', tooltip: 'Fold line', actionId: null }];
    if (version >= NOTE_LINES_FROM) marks.push({ kind: 'expand', glyph: '+', tooltip: 'Expand notes', actionId: 'notes.expand' });
    return marks;
  }
  if (version >= NOTE_LINES_FROM && lines[line].trim() === 'notes {' && blockAt(lines, line) && inMidiClip(lines, line)) {
    return [{ kind: 'collapse', glyph: '-', tooltip: 'Collapse notes', actionId: 'notes.collapse' }];
  }
  return [];
}

/** The providers of gutter controls, in order (drums: add one function here). */
export const PROVIDERS = [noteGutter, drumGutter];

/** The gutter controls of a line (0-based) of the lines of a song of the given AMPLE version. */
export const gutterAt = (lines, line, version) => (line < 0 || line >= lines.length ? [] : PROVIDERS.flatMap((p) => p(lines, line, version)));

/** The AMPLE version a song states (`ample N` on its composition line), 1 when it states none (AmpleVersions.OfText). */
export function versionOf(text) {
  for (const raw of text.split('\n')) {
    const line = raw.trim();
    if (!line || line[0] === '#') continue;
    const m = /^composition\b.*\bample\s+(\d+)\b/.exec(line);
    return m ? Number(m[1]) : 1;
  }
  return 1;
}
