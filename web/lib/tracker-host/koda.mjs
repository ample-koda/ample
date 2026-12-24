// What Koda is asked from the tracker, and what it is told about the place. Pure: no DOM. The twin of src/Ample.Serendipity/Tracker/TrackerKoda.cs;
// the corpus is spec-tests/tracker-ui/koda.json. @ample:koda
import { cellCodec } from '../tracker/text/facade.mjs';
import { cellAt, cellWords, effectLine } from './cells.mjs';
import { rangeOf } from './grid-model.mjs';

/** The longest piece of a pattern that goes along with a question; Koda can read the rest itself. */
export const MOST_CHARACTERS = 3500;

/** The questions, in the order of the menu. changes: the answer is a change (a draft that the person accepts), and not only words. */
export const KODA_PHRASES = [
  { id: 'effect', label: 'Explain this effect', changes: false },
  { id: 'pattern', label: 'What does this pattern do?', changes: false },
  { id: 'bass', label: 'Write a bass for these rows', changes: true },
];

// the selection, or the whole pattern; a bass is written for what all the channels play in those rows
function range(id, module, grid) {
  const pattern = module.patterns[grid.pattern], s = grid.selection ? rangeOf(grid) : null;
  const whole = { pattern: grid.pattern, row1: s?.row1 ?? 0, channel1: 1, column1: 0, row2: s?.row2 ?? pattern.rows - 1, channel2: pattern.channels, column2: 4 };
  return s === null || id === 'bass' ? whole : { ...whole, channel1: s.channel1, channel2: s.channel2 };
}

/** Where a question is about, in words. */
export function kodaPlace(id, module, grid) {
  if (id === 'effect') return `the effect in row ${grid.row}, channel ${grid.channel} of pattern ${grid.pattern}`;
  const s = range(id, module, grid);
  return `pattern ${s.pattern}, rows ${s.row1} to ${s.row2}, channels ${s.channel1} to ${s.channel2}`;
}

/** What stands at the place: the cell and the help of its effect, or the rows as they are copied, cut at a whole row. */
export function kodaCells(id, module, grid) {
  if (id === 'effect') {
    const cell = cellAt(module, grid.pattern, grid.row, grid.channel), { format } = module.profile;
    return `${cellWords(cell, format).join(' ')}\n${effectLine(cell, format)}`;
  }
  const lines = cellCodec.writeBlock(module, range(id, module, grid)).replace(/\n+$/, '').split('\n');
  let most = 0, length = 0;
  while (most < lines.length && length + lines[most].length + 1 <= MOST_CHARACTERS) length += lines[most++].length + 1;
  const text = lines.slice(0, most).join('\n');
  return most === lines.length ? text : `${text}\n(and ${lines.length - most} more rows with something in them: read them with ample_tracker)`;
}

/** What Koda looks at: file is the tracker file, the module, or the song of the block; block is null for a file. */
export const kodaTrackerSubject = (id, file, block, module, grid) => ({
  kind: 'tracker', file, name: block ?? '', place: kodaPlace(id, module, grid), text: kodaCells(id, module, grid),
});
