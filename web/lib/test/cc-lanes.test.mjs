import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { readCcLanes, parseCc, ccEvents } from '../cc-lanes.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths (CcLanes.Smoothed)

// The shared corpus of the controller lanes (tools/gen-cc-lanes-corpus.mjs); tests/Ample.Audio.Tests/CcLanesTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/cc-lanes/cases.json', import.meta.url), 'utf8'));

test('every controller of the corpus has the recorded value at every frame', () => {
  for (const c of corpus.cases) {
    const lanes = readCcLanes(c.controls, corpus.firstBar, corpus.samplesPerBar, corpus.rate, corpus.length);
    for (const [number, values] of Object.entries(c.values)) {
      corpus.at.forEach((f, i) => assert.ok(Math.abs((lanes?.value(Number(number), f, -1) ?? -1) * 127 - values[i]) < 1e-5, `${c.id}: cc${number} at ${f}`));
    }
  }
});

test('a cc parameter with a random or walk curve is read and a decibel value gives the controller of that attenuation', () => {
  assert.deepEqual(parseCc('cc "21=random(0.25, 10, 110, seed=7) 22=walk(1, 0, 127, 5, seed=1) 7=-6"'),
    [{ cc: 21, value: 'random(0.25, 10, 110, seed=7)', unit: 'raw' }, { cc: 22, value: 'walk(1, 0, 127, 5, seed=1)', unit: 'raw' }, { cc: 7, value: '-6', unit: 'raw' }]);
  assert.equal(ccEvents('0', 'db', 1, 16000, 8000, 100)[0].value, 127);
  assert.ok(ccEvents('-96', 'db', 1, 16000, 8000, 100)[0].value < 10);
});

test('a level with decimals gives the controller of that attenuation from ample 4, and no event before (ClipLevels)', () => {
  const level = (text, decimals) => ccEvents(text, 'db', 1, 16000, 8000, 100, null, decimals)?.map((e) => e.value) ?? null;
  // controller c is 40 * log10(127 / c) dB down: 104 is 3.47, 107 is 2.98, 123 is 0.56
  assert.deepEqual(level('-3.5', true), [104]);
  assert.deepEqual(level('-3.0', true), [107]);
  assert.deepEqual(level('-3', true), [107]);
  assert.deepEqual(level('-.5', true), [123]);
  assert.equal(level('-3.5', false), null);
  assert.equal(level('auto(1:-3.5, 2:0)', false), null);
  assert.deepEqual(level('-3', false), [107]);
});

test('the points of a control (an array) are a curve like auto', () => {
  const points = [{ sample: 0, value: 0 }, { sample: 16000, value: 100 }];
  const events = ccEvents(points, 'raw', 1, 16000, 8000, 16000);
  assert.equal(events[0].value, 0);
  assert.ok(events.at(-1).value > 90);
});

test('a smoothed controller lags a rising one by a one-pole filter (the same numbers as CcLanesTests)', () => {
  const lanes = readCcLanes([{ cc: 1, value: 'auto(1:0, 2:127)', unit: 'raw' }], 1, 16000, 8000, 32000);
  assert.equal(lanes.value(1, 8000, -1) * 127, 63);
  assert.equal(lanes.smoothed(1, 8000, -1, 0, 8000, EXACT) * 127, 63);
  assert.ok(Math.abs(lanes.smoothed(1, 8000, -1, 200, 8000, EXACT) * 127 - 50.248811642951445) < 1e-9);
  assert.ok(Math.abs(lanes.smoothed(1, 8000, -1, 5, 8000, EXACT) * 127 - 62.5431734308426) < 1e-9);
  assert.equal(lanes.smoothed(2, 8000, 0.25, 200, 8000, EXACT), 0.25);
});

test('a controller bound to a control (ctl:name) follows the points of the control, like ClipControls.Events with ControlBinding', () => {
  const points = [{ sample: 0, value: 0 }, { sample: 16000, value: 100 }];
  const lanes = readCcLanes([{ cc: 74, value: 'ctl:sweep', unit: 'raw' }], 1, 16000, 8000, 32000, new Map([['ctl:sweep', points]]));
  assert.equal(lanes.value(74, 0, -1) * 127, 0);
  assert.equal(lanes.value(74, 8000, -1) * 127, 50);
  assert.equal(lanes.value(74, 20000, -1) * 127, 100);
  assert.equal(readCcLanes([{ cc: 74, value: 'ctl:sweep', unit: 'raw' }], 1, 16000, 8000, 32000), null);
});

test('a lane reads the same value in any order (twin of A_lane_reads_the_same_value_in_any_order)', () => {
  const controls = [{ cc: 7, value: 'auto(1:0, 2:127, 3:5)', unit: 'raw' }];
  const forward = readCcLanes(controls, 1, 16000, 8000, 48000), backward = readCcLanes(controls, 1, 16000, 8000, 48000);
  const a = Array.from({ length: 48010 }, (_, i) => forward.value(7, i, -1)), b = new Array(48010);
  for (let i = 48009; i >= 0; i--) b[i] = backward.value(7, i, -1);
  assert.deepEqual(b, a);
  for (let k = 0; k < 2000; k++) { const i = (k * 7919) % 48020 - 10; assert.equal(backward.value(7, i, -1), a[Math.max(0, i)]); }
});
