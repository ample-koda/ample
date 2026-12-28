// The strips of the Advanced Mixer and Bus: as many as the block has inputs (2 to 512), with the levels and pans of every lane kept when one is edited.
// Pure, so node --test checks it.
import { LISTED_INPUTS, MOST_INPUTS } from './mix-channels.mjs';

/** How many strips to show: the declared inputs, more when the lists already hold more words (never above 512, never below 2). */
export function stripCount(params = {}) {
  const declared = Math.round(Number(String(params.inputs ?? '').replace(/"/g, '')) || 4);
  const words = (text) => String(text ?? '').replace(/"/g, '').trim().split(/\s+/).filter(Boolean).length;
  return Math.max(2, Math.min(MOST_INPUTS, Math.max(declared, words(params.gains), words(params.pan))));
}

/** The words of a list padded with `fill` to `count` lanes: a lane that the text does not mention keeps its default and is written back. */
export function laneWords(text, count, fill) {
  const words = String(text ?? '').replace(/"/g, '').trim().split(/\s+/).filter(Boolean);
  return Array.from({ length: Math.max(count, words.length) }, (_, i) => words[i] ?? fill);
}

/** The strips the row offers (0 for strip 1): the first 16, those that are used, the strip of this sound and the next free one; never all 512. */
export function shownTracks(taken, track) {
  const shown = new Set(Array.from({ length: LISTED_INPUTS }, (_, i) => i));
  for (const lane of taken.keys()) shown.add(lane - 1);
  if (track) shown.add(track - 1);
  let free = 0;
  while (taken.has(free + 1)) free++;
  shown.add(free);
  return [...shown].filter((i) => i >= 0 && i < MOST_INPUTS).sort((a, b) => a - b);
}
