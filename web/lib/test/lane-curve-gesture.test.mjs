import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createLaneCurveGesture, readLaneCurve } from '../lane-curve-gesture.mjs';
import { LANE_DEFS } from '../note-lanes.mjs';

const ppq = 1000, pxBeat = 100;
const ctx = (def) => ({
  xOf: (t) => (t / ppq) * pxBeat,
  atOf: (x) => (x / pxBeat) * ppq,
  ppq,
  valueY: (v) => 100 * (1 - (v - def.min) / (def.max - def.min)),
  valueAt: (y) => def.min + (1 - y / 100) * (def.max - def.min),
});

test('a curve is drawn, moved and removed in the lane, one set of updates per step', () => {
  const def = LANE_DEFS.x, rows = [{ index: 0, at: 0, length: 2000, x: 20 }];
  const g = createLaneCurveGesture(def, ctx(def));
  let r = g.down(rows, 100, 40);
  const first = r.updates.get(0).xcurve;
  assert.match(first, /^auto\(0:20,1:60\)$/);
  rows[0].xcurve = first;
  const moved = g.move(rows, 150, 10).get(0).xcurve;
  assert.equal(moved, 'auto(0:20,1.5:90)');
  g.up();
  rows[0].xcurve = moved;
  const g2 = createLaneCurveGesture(def, ctx(def));
  r = g2.down(rows, 150, 10, 2);
  assert.ok(r.updates.has(0)); assert.equal(r.updates.get(0).xcurve, undefined);
});

test('the pitch lane has a curve only and reads its points', () => {
  const def = LANE_DEFS.pitch;
  assert.equal(def.curveOnly, true);
  assert.deepEqual(readLaneCurve({ pitchcurve: 'auto(0:0,1:300)' }, def), [[0, 0], [1_000_000, 300]]);
});
