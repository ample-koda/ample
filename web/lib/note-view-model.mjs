// What the source editors (web and Remix) draw for notes lines: the hint chips after the notes, the folded lines with their summary and the
// controls in the gutter. View only: the text of the song is never changed here. Pure: no DOM (web/app/note-view.js draws it).
import { noteHint, readCompact, summaryOf } from './note-lines.mjs';
import { gutterAt, versionOf } from './line-actions.mjs';
import { drumFold, drumHints } from './drum-line-actions.mjs';

/** The default settings: hints on, a notes line wider than the editor folded, ask before expanding more than 32 notes. */
export const NOTE_VIEW_DEFAULTS = Object.freeze({ hints: true, foldWide: true, askAbove: 32 });

/**
 * What the editor shows for a text.
 * options: hints (bool), foldWide (bool), columns (characters across the editor), folded and unfolded (Sets of line texts the person folded or
 * opened by hand; a line is found again by its text after other lines moved).
 * Returns { hints: [{ pos, text }], folds: [{ from, to, text, line }], controls: { [line number]: [{ kind, glyph, tooltip, actionId }] } }.
 */
export function noteViewOf(text, { hints = true, foldWide = true, columns = Infinity, folded = new Set(), unfolded = new Set() } = {}) {
  const lines = text.split('\n');
  const version = versionOf(text);
  const out = { hints: [], folds: [], controls: {} };
  let offset = 0;
  for (let i = 0; i < lines.length; offset += lines[i].length + 1, i++) {
    const line = lines[i].endsWith('\r') ? lines[i].slice(0, -1) : lines[i];
    const marks = gutterAt(lines, i, version);
    if (!marks.length) continue;
    const fold = marks.find((m) => m.kind === 'fold');
    if (fold?.source === 'drums') {
      // a one-line drum pattern: folded to its summary, else a hint after each voice
      const isFolded = folded.has(line) || (foldWide && line.trimEnd().length > columns && !unfolded.has(line));
      fold.glyph = isFolded ? '▸' : '▾';
      fold.tooltip = isFolded ? 'Unfold line' : 'Fold line';
      const summary = drumFold(lines, i);
      if (isFolded && summary) out.folds.push({ from: offset + summary.from, to: offset + line.trimEnd().length, text: summary.text, line: i });
      else if (hints) for (const h of drumHints(lines, i)) out.hints.push({ pos: offset + h.column, text: h.text });
    } else if (fold) {
      const n = readCompact(line);
      const isFolded = folded.has(line) || (foldWide && line.trimEnd().length > columns && !unfolded.has(line));
      fold.glyph = isFolded ? '▸' : '▾';
      fold.tooltip = isFolded ? 'Unfold line' : 'Fold line';
      if (isFolded) {
        const first = n.words[0].start - (n.quoted ? 1 : 0);
        const text = summaryOf(n.words.map((w) => w.entry))?.text ?? `${n.words.length} notes`;
        out.folds.push({ from: offset + first, to: offset + line.trimEnd().length, text, line: i });
      } else if (hints) {
        for (const w of n.words) out.hints.push({ pos: offset + w.start + w.text.length, text: noteHint(w.entry) });
      }
    }
    out.controls[i + 1] = marks;
  }
  return out;
}

/** The view commands of the quick actions at a line: hints on or off, fold or unfold (labels as the list shows them). */
export function viewCommandsAt(text, line, { hints = true, folded = false } = {}) {
  const lines = text.split('\n');
  const marks = gutterAt(lines, line, versionOf(text));
  const out = [];
  if (marks.some((m) => m.kind === 'fold')) out.push({ id: 'view.fold', label: folded ? 'Unfold line' : 'Fold line' });
  const notes = marks.length > 0 || /^\s*note\s/.test(lines[line] ?? '');
  const drums = marks.some((m) => m.source === 'drums');
  if (drums) out.push({ id: 'view.hints', label: hints ? 'Hide drum hints' : 'Show drum hints' });
  else if (notes) out.push({ id: 'view.hints', label: hints ? 'Hide note hints' : 'Show note hints' });
  return out;
}
