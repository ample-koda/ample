import test from 'node:test';
import assert from 'node:assert/strict';
import { renderLlama, llamaNumberCurves } from '../clientside-delay-llama.mjs';

const energy = (a, from, count) => { let s = 0; for (let i = from; i < from + count; i++) s += a[i] * a[i]; return s; };
const rate = 22050, length = 2 * rate, perBar = rate * 2, notes = [{ start: 0, length: 2 * rate, pitch: 57, velocity: 100 }];

test('a curve on the gain fades the voice in, as the build does', () => {
  const flat = renderLlama(notes, { gainDb: -6 }, rate, length, 1).left;
  const curves = llamaNumberCurves({ gain: 'auto(1:-40, 2:-6)' }, 1, perBar, rate, length);
  assert.ok(curves.gainDb);
  const fade = renderLlama(notes, { gainDb: -6 }, rate, length, 1, curves).left;
  assert.ok(energy(fade, 3000, 4000) < 0.1 * energy(flat, 3000, 4000));
  assert.ok(energy(fade, length - 8000, 4000) > 0.2 * energy(flat, length - 8000, 4000));
});

test('a text that is no curve gives no curve, and the attack curve is read at each note start', () => {
  assert.deepEqual(llamaNumberCurves({ vibrato: '30%', gain: '-6 dB' }, 1, perBar, rate, length), {});
  const two = [{ start: 0, length: rate, pitch: 57, velocity: 100 }, { start: 2 * rate, length: rate, pitch: 57, velocity: 100 }];
  const attack = new Float64Array(4 * rate).map((_, i) => (i < rate ? 1500 : 0));
  const slow = renderLlama(two, { attackMs: 0 }, rate, 4 * rate, 1, { attackMs: attack }).left;
  assert.ok(energy(slow, 2000, 4000) < 0.2 * energy(slow, 2 * rate + 2000, 4000));
});
