// `placements restart`: what a block plays begins again at every placement (at 1 for 4, 15 for 4). Without it a second placement goes on in the block's own time. The twin of
// src/Ample.Language/ClipPlaces.cs; spec-tests/clip-placements/cases.json holds both to it. Pure: no DOM. @ample:placements

const word = (value) => String(value ?? '').trim().replace(/^"|"$/g, '').trim();

/** Whether the parameters of a block say that it begins again at every placement. */
export const restarts = (params) => word(params?.placements) === 'restart';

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
 * Notes ({ bar, beat, beats, ... }, bar from 1) once for every placement. A note outside the bars of a placement is left out there; tied pieces keep their marks, and a piece whose first part
 * is not in the placement cannot be there, because a placement begins at the first bar.
 */
export const placeNotes = (notes, places) =>
  places && notes ? places.flatMap(({ offset, bars }) => notes.filter((n) => n.bar >= 1 && n.bar <= bars).map((n) => (offset ? { ...n, bar: n.bar + offset } : n))) : notes;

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
