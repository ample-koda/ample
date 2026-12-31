// `placements restart`: what a block plays begins again at every placement (at 1 for 4, 15 for 4). Without it a second placement goes on in the block's own time. The twin of
// src/Ample.Language/ClipPlaces.cs; spec-tests/clip-placements/cases.json holds both to it. Pure: no DOM. @ample:placements

import { hiddenBars, withoutHeld } from './clip-window.mjs';
import { TIE_TOLERANCE } from './preview-note-sources.mjs';

const word = (value) => String(value ?? '').trim().replace(/^"|"$/g, '').trim();

/** Whether the parameters of a block say that it begins again at every placement. */
export const restarts = (params) => word(params?.placements) === 'restart';
/**
 * Whether the notes that a block plays begin again at every clip: the midi-clip it reads (itself, or up its notes input) says `placements restart`.
 * The word decides, not the number of clips: a clip that is split in two has two from then on, and the second would begin again.
 * @param {{ name: string, type: string, parameters?: { name: string, value: string }[], froms?: { block: string, input: string, disabled?: boolean }[] }[]} blocks the blocks of the song
 * @param {string} block the block whose clip is split
 */
export function beginsAgainIn(blocks, block) {
  const at = (name) => blocks.find((b) => b.name === name);
  let now = at(block);
  for (let guard = 0; now && now.type !== 'midi-clip' && guard < 16; guard++) now = at(now.froms?.find((f) => !f.disabled && f.input === 'notes')?.block);
  return !!now && restarts(Object.fromEntries((now.parameters ?? []).map((p) => [p.name, p.value])));
}

/** Whether two placements of a block may overlap (ClipPlaces.Flows): a sound file that begins again at each. The first flows into the second. @ample:clip-crossfade */
export const flowsOver = (type, params) => type === 'import-audio' && restarts(params);

/** Whether parts ({ at, length }) follow each other (ClipPlaces.InTurn): each begins and ends later than the one before it, and no three play at the same time. Two may overlap. */
export function inTurn(parts) {
  const sorted = [...parts].sort((a, b) => a.at - b.at), end = (p) => p.at + p.length;
  return sorted.every((p, i) => i === 0 || (p.at > sorted[i - 1].at && end(p) > end(sorted[i - 1]) && (i < 2 || p.at >= end(sorted[i - 2]))));
}

/**
 * The placements of a block that begins again at each, in its own time: [{ offset, bars }], offset 0 for the first one; null when what it plays goes on, or there is one placement and nothing
 * to begin again.
 * @param {{ at: number, length: number }[] | undefined} parts @param {Record<string, unknown> | undefined} params
 */
export function clipPlaces(parts, params) {
  if (!Array.isArray(parts) || parts.length < 2 || !restarts(params)) return null;
  const sorted = [...parts].sort((a, b) => a.at - b.at), origin = sorted[0].at;
  return sorted.map((p) => ({ offset: p.at - origin, bars: Math.max(1, Number(p.length) || 1) }));
}

/**
 * The placements of a midi-clip, with the bars it hides at its start as `from` (ClipPlace.From, see clip-window.mjs). A clip that goes on and hides bars has one placement: as long as its
 * parts with the gaps between them, or its `bars`; Infinity when it says no length.
 */
export function notePlaces(parts, params) {
  const from = hiddenBars(params), again = clipPlaces(parts, params);
  if (!from) return again;
  if (again) return again.map((p) => ({ ...p, from }));
  const said = /^\d+$/.test(word(params?.bars)) ? Number(word(params.bars)) : 0;
  const bars = parts?.length ? Math.max(...parts.map((p) => p.at + (Number(p.length) || Infinity))) - Math.min(...parts.map((p) => p.at)) : said || Infinity;
  return [{ offset: 0, bars, from }];
}

/**
 * Notes ({ bar, beat, beats, ... }, bar from 1) once for every placement. A note outside the bars of a placement is left out there; tied pieces keep their marks. A piece whose first part
 * is not in the placement can only be there when bars are hidden, and is left out then: a cut-off note is not heard further on. beats: those of a bar.
 */
export function placeNotes(notes, places, beats = 4) {
  if (!places || !notes) return notes;
  const hidden = places[0]?.from ?? 0, at = (n) => ((n.bar - 1) * beats) + n.beat;
  const read = (n) => ({ at: at(n), end: at(n) + n.beats, key: `${n.pitch}:${n.channel ?? 0}:${n.copy ?? 0}`, goesOn: n.tie === true });
  const heard = hidden ? withoutHeld(notes, hidden * beats, read, TIE_TOLERANCE / 1e6) : notes;
  return places.flatMap(({ offset, bars, from = 0 }) => heard.filter((n) => n.bar > from && n.bar <= from + bars)
    .map((n) => (offset === from ? n : { ...n, bar: n.bar + offset - from })));
}

/** Where the bars of a block lie in the song, for a player that counts song bars: { origin, places }, or null for a block without a placement. */
export const placementOf = (parts, params) => (parts?.length ? { origin: Math.min(...parts.map((p) => p.at)), places: clipPlaces(parts, params) } : null);

/** The bar of what a block plays at a bar of the song: its own bar, counted from its first placement, or from every placement when it begins again. */
export function playedBar(placement, bar) {
  if (!placement) return bar;
  const own = bar - placement.origin + 1;
  return placedBar(placement.places, own) || own;
}

/** The bar of what a block plays at a bar of its own time (from 1); 0 in a gap, where nothing plays. */
export function placedBar(places, bar) {
  if (!places) return bar;
  const at = places.find((p) => bar > p.offset && bar <= p.offset + p.bars);
  return at ? bar - at.offset : 0;
}
