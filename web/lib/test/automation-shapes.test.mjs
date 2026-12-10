import test from 'node:test';
import assert from 'node:assert/strict';
import { panPoints } from '../live-pan-auto.mjs';
import { curveAt } from '../clientside-control-curves.mjs';
import { parseShape, splitShape, expShare, sShare } from '../automation-shapes.mjs';

// The vectors of tests/Ample.Engine.Tests/AutomationShapesTests.cs: the segment shapes (plan ID13) make the same samples as the server.
const BAR = 8820, RATE = 44100;
const VECTORS = [
  ['auto(1:0 hold, 3:100)', 1, 637755493],
  ['auto(1:0 exp 40, 3:100)', 1, 471423907],
  ['auto(1:0 exp -60, 3:100)', 1, 2727742582],
  ['auto(1:0 s, 3:100)', 1, 4054920583],
  ['auto(1:0 s 50, 3:100)', 1, 2781164500],
  ['auto(1:0 s -50, 3:100)', 1, 4035091917],
  ['auto(1:0 sine 4, 3:100)', 1, 4010903498],
  ['auto(1:0 saw 3, 3:100)', 1, 2567207512],
  ['auto(1:0 square 4, 3:100)', 1, 2188254181],
  ['auto(1:0 pulse 4 25, 3:100)', 1, 2140012517],
  ['auto(1:0 stairs 5, 3:100)', 1, 2641398549],
  ['auto(1:100 exp, 2:20 s, 3:60 hold, 4:0 sine 2, 6:50)', 1, 2952662261],
  ['auto(1:-6.5 dB exp 30, 3:0)', 100, 2793191213],
  ['auto(1:0 linear, 3:100)', 1, 2537985901],
];
const checksum = (text, scale) => {
  const raw = panPoints(text, BAR, RATE, scale === 100);
  const points = scale === 100 ? raw.map((p) => ({ sample: p.sample, value: Math.round(p.value * 100) })) : raw;
  let hash = 2166136261;
  for (const v of curveAt(points, 1, BAR, 6 * BAR)) hash = Math.imul((hash ^ (v >>> 0)) >>> 0, 16777619) >>> 0;
  return hash;
};

test('every shape makes the checksum the server makes', () => {
  for (const [text, scale, expected] of VECTORS) assert.equal(checksum(text, scale), expected, text);
});

test('shape words are read as the server reads them and refused the same way', () => {
  assert.deepEqual(splitShape('-6.5 dB exp 40'), { value: '-6.5 dB', shape: 'exp 40' });
  assert.deepEqual(parseShape('pulse 4 25').shape, { kind: 'pulse', count: 4, amount: 25 });
  assert.deepEqual(parseShape('').shape, { kind: 'linear', count: 1, amount: 0 });
  for (const bad of ['wobble', 'exp 500', 'sine 0', 'pulse 2 100', 'stairs 1', 'hold 3', 'exp 1 2']) assert.ok(parseShape(bad).error, bad);
  assert.equal(panPoints('auto(1:0 wobble, 3:100)', BAR, RATE), null);
});

test('tension bends the way it says and zero is straight', () => {
  const half = 32768;
  assert.ok(expShare(half, 60) < half && expShare(half, -60) > half);
  assert.ok(Math.abs(expShare(half, 0) - half) <= 2);
  assert.ok(sShare(16384, 0) < 16384 && sShare(49152, 0) > 49152);
});

test('the editor model keeps the shape of a segment through a read and a write, and draws it as the server joins it', async () => {
  const { parseAuto, formatAuto, automationValueAt, unreadableAuto, segmentPath } = await import('../automation-model.mjs');
  const text = 'auto(1:0 exp 40, 3:100 hold, 5:20 sine 4, 7:80)';
  const points = parseAuto(text);
  assert.deepEqual(points.map((p) => p.shape ?? ''), ['exp 40', 'hold', 'sine 4', '']);
  assert.equal(formatAuto(points), text);
  assert.equal(formatAuto(parseAuto('auto(1:0 linear, 3:100)')), 'auto(1:0, 3:100)');
  for (const bad of ['auto(1:0 wobble, 3:100)', 'auto(1:0 exp 500, 3:100)']) assert.ok(parseAuto(bad) === null && unreadableAuto(bad), bad);
  const held = parseAuto('auto(1:0 hold, 3:100)');
  assert.equal(automationValueAt(held, 2.9), 0);
  assert.equal(automationValueAt(held, 3), 100);
  const plain = parseAuto('auto(1:0, 3:100)');
  assert.equal(segmentPath(plain[0], plain[1]).length, 2);
  const stairs = parseAuto('auto(1:0 stairs 3, 3:100)');
  assert.deepEqual([...new Set(segmentPath(stairs[0], stairs[1]).map((p) => p.value))], [0, 50, 100]);
});

test('the lanes draw a shaped segment through the points the shape is written out as (jam lanes and playlist)', async () => {
  const { parseAuto, drawnPath } = await import('../automation-model.mjs');
  const { curvePath } = await import('../playlist-automation.mjs');
  const straight = drawnPath(parseAuto('auto(1:0, 3:100)'));
  assert.deepEqual(straight, [{ bar: 1, value: 0 }, { bar: 3, value: 100 }]);
  const stairs = drawnPath(parseAuto('auto(1:0 stairs 4, 3:100, 5:0)'));
  assert.ok(stairs.length > 4, `${stairs.length} points`);
  assert.deepEqual(stairs[0], { bar: 1, value: 0 });
  assert.deepEqual(stairs.at(-1), { bar: 5, value: 0 });
  assert.ok(stairs.some((p) => p.value === 33) && stairs.some((p) => p.value === 66), 'the steps of the stairs are drawn');
  const range = { min: 0, max: 100 };
  const plain = curvePath(parseAuto('auto(1:0, 3:100)'), range, 10, 100, 30), shaped = curvePath(parseAuto('auto(1:0 sine 2, 3:100)'), range, 10, 100, 30);
  assert.ok(shaped.split('L').length > plain.split('L').length, 'the playlist path has the points of the shape');
});
