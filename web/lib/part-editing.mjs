// The arithmetic of editing the parts of a block (\`at 1 for 8 as intro, 9 for 8\`): snap, clamp, overlap, and the new list of parts for a move, a resize, a split,
// a repeat and a delete. Pure and tested without a DOM; the Playlist and the Arrangement use the same rules (the limits of Edits.SetParts: a part starts at bar 1
// or later, lasts at least one bar, and ends by bar 256). `flows`: the parts of a sound file that begins again in each may overlap by two (clip-places.mjs, flowsOver). @ample:part-editing
import { inTurn } from './clip-places.mjs';

export const LAST_BAR = 256;

/** Rounds a bar to the grid (1 = every bar, 4 = every 4 bars; the first bar of a grid step is 1, 5, 9, ...). */
export const snapBar = (bar, step = 1) => (step <= 1 ? Math.round(bar) : Math.round((bar - 1) / step) * step + 1);

/** The reason a list of parts is not allowed, or null. */
export function partsProblem(parts, flows = false) {
  for (const p of parts) {
    if (!Number.isInteger(p.at) || p.at < 1) return 'A part starts at bar 1 or later.';
    if (!Number.isInteger(p.length) || p.length < 1) return 'A part lasts at least one bar.';
    if (p.at + p.length - 1 > LAST_BAR) return `A part ends by bar ${LAST_BAR}.`;
  }
  const sorted = [...parts].sort((a, b) => a.at - b.at);
  if (flows) return inTurn(sorted) ? null : 'Two clips of a sound file may overlap, not three, and not one inside another.';
  for (let i = 1; i < sorted.length; i++) if (sorted[i].at < sorted[i - 1].at + sorted[i - 1].length) return 'Two parts of one block may not overlap.';
  return null;
}

const finish = (parts, flows) => { const problem = partsProblem(parts, flows); return problem ? { problem } : { parts: [...parts].sort((a, b) => a.at - b.at) }; };
// `clip` (which clip of the block it is) goes along where the parts have one
const copy = (parts) => parts.map((p) => ({ at: p.at, length: p.length, name: p.name || '', ...(p.clip === undefined ? {} : { clip: p.clip }) }));

/** { parts } or { problem }. The new place of part `index` (the first bar). */
export function movePart(parts, index, at, flows = false) { const next = copy(parts); next[index].at = at; return finish(next, flows); }
/** The new length of part `index`. */
export function resizePart(parts, index, length, flows = false) { const next = copy(parts); next[index].length = length; return finish(next, flows); }
/** Moves several parts (of one block) by `delta` bars; one refused part refuses all. */
export function movePartsBy(parts, indexes, delta, flows = false) {
  const next = copy(parts);
  for (const i of indexes) next[i].at += delta;
  return finish(next, flows);
}
/** Splits part `index` at a bar (the first bar of the second piece); both pieces are at least one bar. */
export function splitPart(parts, index, bar, flows = false) {
  const p = parts[index];
  if (!(bar > p.at && bar < p.at + p.length)) return { problem: 'Split inside the clip, not at its edge.' };
  const next = copy(parts);
  next.splice(index, 1, { at: p.at, length: bar - p.at, name: p.name || '' }, { at: bar, length: p.at + p.length - bar, name: '' });
  return finish(next, flows);
}
/** Adds a part after part `index`, of the same length (the "Repeat" action); starts where the part ends. */
export function repeatPart(parts, index, flows = false) {
  const p = parts[index];
  const next = copy(parts);
  next.push({ at: p.at + p.length, length: p.length, name: '' });
  return finish(next, flows);
}
/** Adds a new part (a clip drawn on an empty stretch). */
export function addPart(parts, at, length) { return finish([...copy(parts), { at, length, name: '' }]); }
/** Takes part `index` out; null when it was the only one (the caller decides what to do with a block that has no part left). */
export function removePart(parts, index, flows = false) { return parts.length <= 1 ? null : finish(copy(parts).filter((_, i) => i !== index), flows); }

/** The first bar of the grid at a pixel position, for a timeline with `bw` pixels per bar. */
export const barAt = (x, bw) => Math.floor(x / bw) + 1;

/**
 * A part as clip.arrange wants it. A clip on another bar was moved and takes its notes along; one whose left edge was dragged (`edge`) only hides or shows bars.
 * @param {{clip: number, at: number, length: number}} p the part, with which clip it is
 * @param {{at: number}[]} before the parts as they were
 */
export const clipWish = (p, before, edge = false) => ({ clip: p.clip, at: p.at, bars: Number(p.length), ...(!edge && before[p.clip]?.at !== p.at ? { moved: true } : {}) });
