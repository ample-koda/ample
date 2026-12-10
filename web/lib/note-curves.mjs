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
