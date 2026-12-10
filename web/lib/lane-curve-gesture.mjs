// Curves inside a note in the lower lane of the roll (ID07), pure: reading the curve of a row, finding the point or the note under a place, and the gesture that
// adds, moves and removes points. The roll (pianoroll-lite.js) and the tests call the same functions. Twin of the curve mode of PianoRollView in the Studio.
import { MAX_POINTS, curveAt, formatCurve, parseCurve } from './note-curves.mjs';

const SNAP = 1000;   // a point is placed to a thousandth of a beat
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/** The points [micro-beats from the note start, value] of the curve of a row in a lane, or []. */
export const readLaneCurve = (row, def) => (def.curve && typeof row[def.curve] === 'string' ? parseCurve(row[def.curve], -Infinity, Infinity) ?? [] : []);

/** The value of the lane for a note: its own mark, or the default of the lane. */
const baseOf = (row, def) => (def.key && row[def.key] !== undefined ? row[def.key] : def.reset ?? 0);

/** The text of a curve for the points (undefined when there is none), or null when the language would not accept it. */
export function laneCurveText(points, def) {
  if (points.length === 0) return undefined;
  const text = formatCurve(points);
  return parseCurve(text, def.min, def.max) ? text : null;
}

/** The place of a point: its x and the y of its value (what the roll draws). */
const place = (row, point, ctx) => ({ x: ctx.xOf(row.at + (point[0] / 1e6) * ctx.ppq), y: ctx.valueY(point[1]) });

/** The row and the point under a place: a point within `grab` pixels, else the note whose span holds the x and whose line is nearest (index -1). */
export function hitLaneCurve(rows, def, ctx, x, y, grab = 7) {
  let best = null, bestDistance = grab;
  for (const row of rows) {
    readLaneCurve(row, def).forEach((point, index) => {
      const p = place(row, point, ctx), d = Math.abs(p.x - x) + Math.abs(p.y - y);
      if (d < bestDistance) { bestDistance = d; best = { row, index }; }
    });
  }
  if (best) return best;
  let near = null, nearDistance = Infinity;
  for (const row of rows) {
    if (x < ctx.xOf(row.at) - 2 || x > ctx.xOf(row.at + row.length) + 2) continue;
    const micro = ((ctx.atOf(x) - row.at) / ctx.ppq) * 1e6, points = readLaneCurve(row, def);
    const value = points.length ? curveAt(points, Math.round(micro)) : baseOf(row, def), d = Math.abs(ctx.valueY(value) - y);
    if (d < nearDistance) { nearDistance = d; near = { row, index: -1 }; }
  }
  return near;
}

/** The gesture of the lane in curve mode: down(), move(), up(). `updates` is a Map of row index to { [curve mark]: text | undefined } for updateMany. */
export function createLaneCurveGesture(def, ctx) {
  let drag = null;
  const microOf = (row, x) => clamp(Math.round((((ctx.atOf(x) - row.at) / ctx.ppq) * 1e6) / SNAP) * SNAP, 0, Math.round((row.length / ctx.ppq) * 1e6));
  const updatesFor = (row, text) => new Map([[row.index, { [def.curve]: text }]]);
  return {
    get active() { return drag !== null; },
    down(rows, x, y, clicks = 1) {
      const hit = hitLaneCurve(rows, def, ctx, x, y);
      if (!hit) return { updates: null, refused: false };
      const { row } = hit, points = readLaneCurve(row, def);
      if (hit.index >= 0) {
        if (clicks >= 2) {
          points.splice(hit.index, 1);
          const onlyBase = points.length === 1 && points[0][0] === 0 && points[0][1] === baseOf(row, def);
          return { updates: updatesFor(row, onlyBase ? undefined : laneCurveText(points, def)), refused: false, final: true };
        }
        drag = { row, index: hit.index };
        return { updates: null, refused: false };
      }
      if (clicks >= 2) return { updates: null, refused: false };
      const micro = microOf(row, x), value = clamp(Math.round(ctx.valueAt(y)), def.min, def.max);
      if (points.length === 0 && micro > 0) points.push([0, baseOf(row, def)]);
      let at = points.findIndex((p) => p[0] > micro);
      if (at < 0) at = points.length;
      points.splice(at, 0, [micro, value]);
      const text = points.length > MAX_POINTS ? null : laneCurveText(points, def);
      if (text === null) return { updates: null, refused: true };
      drag = { row, index: at };
      return { updates: updatesFor(row, text), refused: false };
    },
    move(rows, x, y) {
      if (!drag) return null;
      const row = rows.find((r) => r.index === drag.row.index) ?? drag.row, points = readLaneCurve(row, def);
      if (drag.index >= points.length) return null;
      const low = drag.index > 0 ? points[drag.index - 1][0] : 0, high = drag.index + 1 < points.length ? points[drag.index + 1][0] : Math.round((row.length / ctx.ppq) * 1e6);
      points[drag.index] = [clamp(microOf(row, x), low, Math.max(low, high)), clamp(Math.round(ctx.valueAt(y)), def.min, def.max)];
      const text = laneCurveText(points, def);
      return text === null ? null : updatesFor(row, text);
    },
    up() { drag = null; },
    cancel() { drag = null; },
  };
}
