import assert from 'node:assert/strict';
import test from 'node:test';
import { isRandomCurve, randomCurvePoints } from '../random-curves.mjs';
import { curveControl } from '../clientside-control-curves.mjs';

// The same golden numbers as tests/Ample.Engine.Tests/RandomCurveTests.cs: the engine and the preview must agree.
const PER_BAR = 88200, RATE = 44100;
const pairs = (points, n) => points.slice(0, n).map((p) => [p.sample, p.value]);

test('random is sample and hold with the golden values', () => {
  const points = randomCurvePoints('random(1, 200, 800, seed=7)', PER_BAR, RATE);
  assert.equal(points.length, 514);
  assert.deepEqual(pairs(points, 8), [[0, 518], [88199, 518], [88200, 505], [176399, 505], [176400, 770], [264599, 770], [264600, 412], [352799, 412]]);
});

test('walk moves by at most the step and stays between low and high', () => {
  const points = randomCurvePoints('walk(0.5, 200, 800, 100, seed=7)', PER_BAR, RATE);
  assert.equal(points.length, 513);
  assert.deepEqual(pairs(points, 6), [[0, 500], [44100, 597], [88200, 565], [132300, 549], [176400, 573], [220500, 666]]);
  for (let i = 1; i < points.length; i++) assert.ok(Math.abs(points[i].value - points[i - 1].value) <= 100);
  assert.ok(points.every((p) => p.value >= 200 && p.value <= 800));
});

test('a rate in seconds and the seed decide the curve', () => {
  assert.deepEqual(pairs(randomCurvePoints('random(0.5s, 0, 10, seed=1)', PER_BAR, RATE), 6), [[0, 5], [22049, 5], [22050, 4], [44099, 4], [44100, 0], [66149, 0]]);
  const a = randomCurvePoints('random(1, 0, 1000, seed=3)', PER_BAR, RATE);
  assert.deepEqual(a, randomCurvePoints('random(1, 0, 1000, seed=3)', PER_BAR, RATE));
  assert.notDeepEqual(a, randomCurvePoints('random(1, 0, 1000, seed=4)', PER_BAR, RATE));
});

test('the widest bounds of a whole number give the same values as the engine', () => {
  const still = randomCurvePoints('walk(1, -2000000000, 2000000000, 0, seed=1)', PER_BAR, RATE);
  assert.ok(still.every((p) => p.value === 0));   // the middle of the range, not past low
  assert.deepEqual(pairs(randomCurvePoints('random(1, -2147483648, 2147483647, seed=7)', PER_BAR, RATE), 6),
    [[0, 597440862], [88199, 597440862], [88200, 1639088221], [176399, 1639088221], [176400, -1828124756], [264599, -1828124756]]);
  assert.deepEqual(pairs(randomCurvePoints('walk(1, -2147483647, 2147483647, 2147483647, seed=7)', PER_BAR, RATE), 5),
    [[0, 0], [88200, -213369494], [176400, -1942871164], [264600, -2147483647], [352800, -1758324415]]);
  assert.equal(randomCurvePoints('random(1, -2147483649, 5, seed=1)', PER_BAR, RATE), null);
});

test('a malformed random curve is not read (the server reports AMP5371)', () => {
  const bad = ['random(1, 200, 800)', 'random(1, 800, 200, seed=1)', 'random(0, 1, 5, seed=1)', 'random(0.0001, 1, 5, seed=1)',
    'random(1, 1, 5, seed=-1)', 'walk(1, 1, 5, seed=1)', 'walk(1, 1, 5, -2, seed=1)', 'random(1, a, 5, seed=1)'];
  for (const text of bad) {
    assert.equal(randomCurvePoints(text, PER_BAR, RATE), null, text);
  }
  assert.ok(isRandomCurve('walk(1,2,3,4,seed=1)') && !isRandomCurve('auto(1:0)'));
});

test('the curve block of the preview gives the values the engine builds', () => {
  const at = [0, 500, 999, 1000, 1500, 2000, 2999, 3000];
  const random = curveControl({ value: 'random(1, 200, 800, seed=7)' }, 1, 4, PER_BAR, RATE).values;
  assert.deepEqual(at.map((i) => random[i]), [518, 518, 518, 518, 518, 505, 505, 505]);
  const walk = curveControl({ value: 'walk(0.5, 200, 800, 100, seed=7)' }, 1, 4, PER_BAR, RATE).values;
  assert.deepEqual(at.map((i) => walk[i]), [500, 548, 596, 597, 581, 565, 550, 549]);
  assert.equal(curveControl({ value: 'random(1, 200, 800)' }, 1, 4, PER_BAR, RATE), null);   // malformed: the server makes it
});
