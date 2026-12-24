// A part of a curve inside a note (M26, EX1), twin of src/Ample.Language/NoteCurveParts.cs: what a note plays from a place on, with the positions counted from that place.
// A note that is split keeps its movement, and a later piece of a note over a bar line has the value of its own place, which a block with `ties restrike` hears.
// Both read spec-tests/nectar/note-curve-parts.json. No DOM.
import { CURVE_LANES, MAX_TEXT, curveAt, formatCurve, parseCurve } from './note-curves.mjs';

const rounded = (value) => Math.floor(value + 0.5);

/** The points [micro-beats, value] of a stretch of a curve; held ends make no point, so there are never more than there were. */
export function cutPoints(points, from, length) {
  if (!points.length) return [];
  const end = from + length, part = [];
  if (points[0][0] < from) part.push([0, rounded(curveAt(points, from))]);
  for (const [micro, value] of points) if (micro >= from && micro < end) part.push([micro - from, value]);
  if (points.at(-1)[0] >= end) part.push([length, rounded(curveAt(points, end))]);
  return part;
}

/** The text of a curve mark for a stretch of its note; the old text when it is no curve. */
export function cutCurve(text, from, length) {
  const points = parseCurve(text, -Infinity, Infinity);
  if (!points) return text;
  const part = cutPoints(points, from, length), written = formatCurve(part);
  return written.length <= MAX_TEXT ? written : formatCurve(part.map(([micro, value]) => [Math.floor((micro + 500) / 1000) * 1000, value]));
}

/** The curves of a note for a stretch of it, in ticks: { pressurecurve: 'auto(...)' }, empty for a note without curves. */
export function cutCurves(note, fromTicks, lengthTicks, ppq) {
  const micro = (ticks) => Math.round((ticks * 1_000_000) / ppq), out = {};
  for (const { key } of CURVE_LANES) if (note[key] !== undefined) out[key] = cutCurve(note[key], micro(fromTicks), micro(lengthTicks));
  return out;
}
