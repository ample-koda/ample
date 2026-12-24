// The curves inside one note (ID07), twin of NoteCurves in src/Ample.Language/NoteCurves.cs: the marks pitchcurve, xcurve, ycurve, pressurecurve and
// timbrecurve hold auto(position:value,...) with the positions in beats from the start of the note and the values in the unit of the lane (cents for the
// pitch, percent for the others). The shared table is spec-tests/note-curves/cases.json.
export const MAX_POINTS = 16, MAX_TEXT = 256, MAX_MICRO = 1_000_000_000;
import { splitAutoPoints } from './auto-points.mjs';
export const CURVE_LANES = [
  { key: 'pitchcurve', lane: 'pitch', min: -2400, max: 2400 },
  { key: 'xcurve', lane: 'x', min: 0, max: 100 },
  { key: 'ycurve', lane: 'y', min: 0, max: 100 },
  { key: 'pressurecurve', lane: 'pressure', min: 0, max: 100 },
  { key: 'timbrecurve', lane: 'timbre', min: 0, max: 100 },
];
export const isCurveKey = (key) => CURVE_LANES.some((l) => l.key === key);
const digits = (t) => /^[0-9]*$/.test(t);
const microOf = (text) => {
  const dot = text.indexOf('.');
  const whole = dot < 0 ? text : text.slice(0, dot), fraction = dot < 0 ? '' : text.slice(dot + 1);
  if (whole.length === 0 || whole.length > 4 || fraction.length > 6 || (dot >= 0 && fraction.length === 0)) return null;
  if (!digits(whole) || !digits(fraction)) return null;
  const micro = Number(whole) * 1_000_000 + (fraction ? Number(fraction.padEnd(6, '0')) : 0);
  return micro <= MAX_MICRO ? micro : null;
};
/** The points [micro-beats, value] of the text of a curve mark, or null when it is not a curve of a lane with this range. */
export function parseCurve(text, min, max) {
  if (typeof text !== 'string' || text.length === 0 || text.length > MAX_TEXT) return null;
  const parts = splitAutoPoints(text, false);
  if (!parts || parts.length === 0 || parts.length > MAX_POINTS) return null;
  const points = [];
  for (const { position, value: valueText } of parts) {
    const micro = microOf(position);
    if (micro === null || (points.length && micro < points[points.length - 1][0])) return null;
    if (!/^[+-]?[0-9]+$/.test(valueText) || valueText.startsWith('+')) return null;
    const value = Number(valueText);
    if (!Number.isSafeInteger(value) || value < min || value > max) return null;
    points.push([micro, value]);
  }
  return points;
}
/** The value of a curve at a place (micro-beats from the note start): a straight line between points, held before the first and after the last. */
export function curveAt(points, micro) {
  if (!points.length) return 0;
  if (micro <= points[0][0]) return points[0][1];
  for (let i = 1; i < points.length; i++) {
    if (micro > points[i][0]) continue;
    const [a, va] = points[i - 1], [b, vb] = points[i];
    return b === a ? vb : va + ((vb - va) * (micro - a)) / (b - a);
  }
  return points[points.length - 1][1];
}
/** The curve marks of an extension text in the order of the lanes, as written (no check of the values). */
export const curveMarks = (ext) => CURVE_LANES.map((l) => ext.split(';').find((p) => p.startsWith(`${l.key}=`))).filter(Boolean).map((p) => `;${p}`).join('');
const positionText = (micro) => (micro % 1_000_000 === 0 ? String(micro / 1_000_000) : `${Math.floor(micro / 1_000_000)}.${String(micro % 1_000_000).padStart(6, '0').replace(/0+$/, '')}`);
/** The text of a curve mark for points [micro-beats, value]. */
export const formatCurve = (points) => `auto(${points.map(([micro, value]) => `${positionText(micro)}:${value}`).join(',')})`;
/** The text of a curve with the positions moved by `scale` (micro-beats -> micro-beats); the old text when it is not a curve or the new one would be too long. */
export function scaleCurve(text, scale) {
  const points = parseCurve(text, -Infinity, Infinity);
  if (!points) return text;
  const scaled = formatCurve(points.map(([micro, value]) => [Math.min(MAX_MICRO, Math.max(0, scale(micro))), value]));
  return scaled.length > MAX_TEXT ? text : scaled;
}
/** An extension text (;pan=5;xcurve=auto(...)) with its curves scaled. */
export const scaleCurveExt = (ext, scale) => (ext.includes('curve=')
  ? ext.split(';').filter(Boolean).map((pair) => {
    const eq = pair.indexOf('=');
    return `;${eq > 0 && isCurveKey(pair.slice(0, eq)) ? `${pair.slice(0, eq + 1)}${scaleCurve(pair.slice(eq + 1), scale)}` : pair}`;
  }).join('')
  : ext);
const REDUCED_POINTS = 12;   // what a thinned curve keeps at most: room for a person to add points
/** Converts a 7-bit pressure or controller value to the percent of a lane. */
export const percentOf = (value) => Math.trunc((Math.min(127, Math.max(0, value)) * 100 + 63) / 127);
/** Drops the points that lie no more than the tolerance away from the straight line between the points that stay; the first and the last always do. */
export function simplifyCurve(points, tolerance) {
  if (points.length <= 2) return [...points];
  const keep = points.map((_, i) => i === 0 || i === points.length - 1), work = [[0, points.length - 1]];
  while (work.length) {
    const [from, to] = work.pop();
    let worst = -1, at = -1;
    for (let i = from + 1; i < to; i++) {
      const [a, va] = points[from], [b, vb] = points[to];
      const off = Math.abs(points[i][1] - (va + ((vb - va) * (points[i][0] - a)) / Math.max(1, b - a)));
      if (off > worst) { worst = off; at = i; }
    }
    if (at < 0 || worst <= tolerance) continue;
    keep[at] = true;
    work.push([from, at], [at, to]);
  }
  return points.filter((_, i) => keep[i]);
}
/** The points a curve inside a note needs: at most 12, in a text that fits; one when the value never moves. */
export function reduceCurve(points, tolerance) {
  const events = [];
  for (const [micro, value] of points) {
    const last = events.at(-1);
    if (events.length >= 2 && last[1] === value && events.at(-2)[1] === value) events[events.length - 1] = [micro, value];
    else if (last && last[0] === micro) events[events.length - 1] = [micro, value];
    else events.push([micro, value]);
  }
  for (let eps = tolerance; ; eps = eps * 2 + 1) {
    let kept = simplifyCurve(events, eps);
    if (kept.length === 2 && kept[0][1] === kept[1][1]) kept = [kept[0]];
    if (kept.length <= REDUCED_POINTS && formatCurve(kept).length <= MAX_TEXT - 8) return kept;
  }
}
