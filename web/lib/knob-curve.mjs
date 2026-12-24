// The movement of a knob during a recording, made into the points of one auto(...) curve (issue 68; the design is plan/nectar/handover/knob-curves.md). Twin of
// src/Ample.Serendipity/KnobCurve.cs; the shared cases are spec-tests/twins/knob-curve.json. Pure: the page says where the song was and what the knob showed.
import { automationValueAt, drawnPath, formatAuto, rounded } from './automation-model.mjs';
import { normalise } from './playlist-automation.mjs';

/** How far the drawn line may be from what was played, as a part of the range of the knob. */
export const TOLERANCE = 0.005;
/** The most points of a bar: more makes the text of the song unreadable, so the tolerance grows until it fits. */
export const PER_BAR = 8;
const REST = 0.05, STEP = 0.01;   // bars: a knob that rested longer than REST stays where it was until STEP before it moves again

const place = (bar) => Math.floor(bar * 10000 + 0.5) / 10000;
const held = (value, range) => { const steps = Number(`1e${range.decimals ?? 0}`); return Math.floor(value * steps + 0.5) / steps; };   // the old curve, as close as a point can hold

/** The moves of the last lap of a loop in which the knob was turned: a place before the one ahead of it starts a new lap. */
export function lastLap(moves) {
  let from = 0;
  for (let i = 1; i < moves.length; i++) if (moves[i].bar < moves[i - 1].bar - 1e-6) from = i;
  return moves.slice(from);
}

// the moves with one value per place, and the rests written out: between two movements the knob stood still, a straight line would have moved it
function played(moves) {
  const at = [];
  for (const { bar, value } of moves) {
    const here = place(Math.max(1, bar)), before = at.at(-1);
    if (before && before.bar === here) { before.value = value; continue; }
    if (before && here - before.bar > REST) at.push({ bar: place(here - STEP), value: before.value });
    at.push({ bar: here, value });
  }
  return at;
}

// the points that are needed so that the straight lines between them stay inside the tolerance (Ramer, Douglas and Peucker), without recursion
function needed(points, range, tolerance) {
  if (points.length <= 2) return points;
  const keep = new Set([0, points.length - 1]), todo = [[0, points.length - 1]];
  while (todo.length) {
    const [a, b] = todo.pop();
    let worst = tolerance, at = -1;
    for (let i = a + 1; i < b; i++) {
      const part = (points[i].bar - points[a].bar) / (points[b].bar - points[a].bar);
      const away = Math.abs(normalise(points[a].value + (points[b].value - points[a].value) * part, range) - normalise(points[i].value, range));
      if (away > worst) { worst = away; at = i; }
    }
    if (at >= 0) { keep.add(at); todo.push([a, at], [at, b]); }
  }
  return points.filter((_, i) => keep.has(i));
}

/** The fewest points that follow a movement: values inside the range, at most PER_BAR to a bar. */
export function thin(points, range) {
  if (!points.length) return [];
  const most = Math.max(2, Math.ceil(points.at(-1).bar - points[0].bar) * PER_BAR);
  let tolerance = TOLERANCE, kept = needed(points, range, tolerance);
  while (kept.length > most && tolerance < 1) { tolerance *= 1.5; kept = needed(points, range, tolerance); }
  return kept.map((p) => ({ bar: p.bar, value: rounded(p.value, range) }));
}

/** The points of what was turned: moves are { bar, value } in the order they came, bar 1 is the start of the song. */
export const movement = (moves, range) => thin(played(lastLap(moves)), range);

/** A curve with a movement in it: only the stretch from its first to its last point changes. `had`: the points of the curve that was there, or null. */
export function spliced(had, points, range) {
  if (!points.length) return had ?? [];
  if (!had?.length) return points;
  const list = [...had].sort((a, b) => a.bar - b.bar), from = points[0].bar, to = points.at(-1).bar, at = (bar) => held(automationValueAt(list, bar), range);
  const out = [];
  list.forEach((p, i) => {
    const next = list[i + 1];
    if (p.bar < from && (!next || next.bar < from)) out.push({ ...p });
    else if (p.bar < from) {   // the segment the movement begins in: a shape in it is written out as far as it was heard
      if (!p.shape) out.push({ bar: p.bar, value: p.value });
      else out.push(...cut(p, next, range, (bar) => bar < from));
    }
  });
  const last = out.at(-1);
  if (from - STEP > (last?.bar ?? 1)) out.push({ bar: place(from - STEP), value: at(from - STEP) });
  else if (last?.shape) delete last.shape;
  out.push(...points);
  const after = list.filter((p) => p.bar > to), inside = list.filter((p) => p.bar <= to).at(-1);
  if (!after.length || after[0].bar > to + STEP) out.push({ bar: place(to + STEP), value: at(to + STEP) });
  if (inside?.shape && after.length) out.push(...cut(inside, after[0], range, (bar) => bar > to + STEP && bar < after[0].bar));
  out.push(...after.map((p) => ({ ...p })));
  return out;
}

/** The text of a curve that holds the value of now up to its first point, as the edit auto.set writes it (CurveEdits.cs). now: the plain value that held, or null. */
export function curveText(points, now, range) {
  const first = points[0];
  if (first && first.bar > 1 && now !== null) {
    const start = Math.floor(Math.max(range.min, Math.min(range.max, now)) * 100 + 0.5) / 100;
    if (start !== first.value) return formatAuto([{ bar: 1, value: start, shape: 'hold' }, ...points]);
  }
  return formatAuto(points);
}

// the points a shaped segment is written out as, those that a rule keeps, thinned
const cut = (a, b, range, wanted) => thin(drawnPath([a, b]).filter((p) => wanted(p.bar)).map((p) => ({ bar: place(p.bar), value: p.value })), range);
