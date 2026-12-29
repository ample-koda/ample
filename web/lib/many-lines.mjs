// A song with many lines: when they fold, which groups there are, what stays in view and the small clips of a closed group. For the Playlist and the mixer. The twin of
// src/Ample.Serendipity/ManyLines.cs; both are held to spec-tests/twins/many-lines.json. It is a matter of the view: the song and its sound stay as they are.

/** The lines in a block of lines without a group. */
export const BLOCK_SIZE = 16;
/** The bands of small clips on the bar of a closed group. */
export const BANDS = 4;
/** From how many lines on they fold, unless the project says otherwise. */
export const DEFAULT_FROM = 17;

/** The choices with their words and what they do, the default first. */
export const CHOICES = [
  ['auto', 'Automatic', 'A song with many lines opens with its groups closed. Lines without a group stand in blocks of 16.'],
  ['open', 'All open', 'Every line is in view.'],
  ['sounding', 'Only what sounds', 'The lines that have a clip at the playhead are in view.'],
];

const listeners = new Set();
/** The choice of the open project, and the blocks that sound at the playhead (null when no view follows it). */
export const many = { choice: 'auto', from: DEFAULT_FROM, sounding: null };
/** Calls back when the choice or what sounds has changed; gives the function that ends it. */
export function onMany(fn) { listeners.add(fn); return () => listeners.delete(fn); }
const changed = () => { for (const fn of listeners) fn(); };

/** Takes the choice of the project that is open; what is unknown is the default. */
export function useMany(choice, from) {
  const known = CHOICES.some(([value]) => value === choice) ? choice : 'auto', number = Number.isInteger(from) && from >= 2 && from <= 512 ? from : DEFAULT_FROM;
  if (known === many.choice && number === many.from) return;
  many.choice = known; many.from = number;
  changed();
}

/** Tells which blocks sound at the playhead. */
export function useSounding(blocks) { many.sounding = blocks; changed(); }

/** Whether the lines of a song are folded: its groups begin closed and lines without a group stand in blocks. */
export const folds = (choice, count, from) => choice === 'auto' && count >= from;

/** The groups and blocks of a list of lines ({ group, number }), in the order of their first line: [{ title, block, lines: [index] }]. A block holds the lines whose numbers are in the same sixteen. */
export function parts(lines) {
  const found = new Map();
  lines.forEach(({ group = null, number }, i) => {
    const block = group === null ? Math.floor((Math.max(1, number) - 1) / BLOCK_SIZE) : 0, key = JSON.stringify([group, block]);
    if (!found.has(key)) found.set(key, { group, block, lines: [] });
    found.get(key).lines.push(i);
  });
  return [...found.values()].map((p) => ({ title: p.group ?? numbers(p.block, Math.max(...p.lines.map((i) => lines[i].number))), block: p.group === null, lines: p.lines }));
}

// "17–32", or up to the last line there is; one line on its own has one number
const numbers = (block, last) => { const first = block * BLOCK_SIZE + 1; return last <= first ? String(first) : `${first}–${last}`; };

/** Whether a line is in view: `kept` is the chosen line or a soloed one, `only` what a search or "only what sounds" says about it (null when there is neither). */
export const shows = (isFolded, open, kept, only = null) => only ?? (open || (isFolded && kept));

/** Whether a line is found by what was typed: every word is in its name or in the name of one of its blocks. */
export const matches = (search, names) => search.split(' ').filter(Boolean).every((word) => names.some((n) => n.toUpperCase().includes(word.toUpperCase())));

/** Whether one of the clips ({ start, length }) is at a bar (1 is the start of the song). */
export const soundsAt = (clips, bar) => clips.some((c) => bar >= c.start && bar < c.start + c.length);

/** The small clips of a closed group: its lines share a few bands from the top to the bottom, and clips that touch in a band are one: [{ band, start, length }]. */
export function smallClips(lines, bands = BANDS) {
  const made = [], rows = Math.min(bands, lines.length);
  for (let band = 0; band < rows; band++) {
    let now = null;
    const own = lines.filter((_, i) => Math.floor((i * rows) / lines.length) === band).flat().filter((c) => c.length > 0).sort((a, b) => a.start - b.start);
    for (const { start, length } of own) {
      if (now && start <= now.start + now.length) { now.length = Math.max(now.length, start + length - now.start); continue; }
      now = { band, start, length };
      made.push(now);
    }
  }
  return made;
}

/** Which groups of a view are open. While the lines are folded a group is closed until it is opened; otherwise it is open until it is closed. */
export class FoldState {
  folds = false;
  #opened = new Set();
  #closed = new Set();
  isOpen(title) { return this.folds ? this.#opened.has(title) : !this.#closed.has(title); }
  set(title, open) { const own = this.folds ? this.#opened : this.#closed; if (this.folds === open) own.add(title); else own.delete(title); }
}
