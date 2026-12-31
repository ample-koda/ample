import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { PHYSICAL_DEFAULTS, PhysicalLive, blockText, gainOf, withTuning } from '../physical-stream.mjs';
import { knobsOf, MODELS, PhysicalPlayer } from '../stk/stk-models.mjs';
import { sameSamples } from './sample-compare.mjs';

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/physical.json', import.meta.url), 'utf8'));
const RATE = 44100;

// the live block in blocks of 128 samples, a note from `on` to `off` (in samples)
function live(params, pitch, on, off, length) {
  const core = new PhysicalLive(RATE), out = new Float32Array(length), right = new Float32Array(length);
  core.settings(params);
  core.noteOn(pitch, 100, on / RATE);
  core.noteOff(pitch, off / RATE);
  for (let at = 0; at < length; at += 128) {
    const n = Math.min(128, length - at);
    core.render(out.subarray(at, at + n), right.subarray(at, at + n), n, at / RATE);
  }
  assert.deepEqual(right, out);
  return out;
}

// the same note as a note of the take, through the player of the build
function take(params, pitch, on, off, length) {
  const text = blockText(params), out = new Float32Array(length);
  const p = new PhysicalPlayer(knobsOf(text), text, [{ start: on, held: off - on, pitch, velocity: 100 }], RATE, 1n, length, null, gainOf(text) / 32768);
  for (let i = 0; i < length; i++) out[i] = p.next();
  return out;
}

test('the defaults of the live block are the defaults of the template', () => {
  // all but `math` (#2515): its template default (exact) is the reading from ample 3 on, and a block that says nothing plays the reading of its song's version
  // (MathReading.IsExact, mathOf of sample-math.mjs). A default in the knob texts would answer exact for an ample 1 or 2 block, so the live block has none.
  // and but `gap-notes`: the player never reads it, the notes of a gap are left out before they come to it (playedNotes), by the version of the song when the block says nothing
  const apart = ['math', 'gap-notes'], knobs = template.parameters.filter((p) => !apart.includes(p.name));
  assert.equal(template.parameters.length - knobs.length, apart.length);
  assert.deepEqual(PHYSICAL_DEFAULTS, Object.fromEntries(knobs.map((p) => [p.name, String(p.default ?? '')])));
  for (const name of apart) assert.equal(blockText({})(name), '');
});

test('a live note plays the samples of the same note in the take, for every model', () => {
  for (const model of Object.keys(MODELS)) {
    const params = { model, voices: '2' };
    sameSamples(live(params, 60, 300, 9000, 12000), take(params, 60, 300, 9000, 12000), model);
  }
});

test('the options and the gain of the block reach the live note', () => {
  const params = { model: 'flute', jet: '30 %', vibrato: '40 %', gain: '-6 dB' };
  const played = live(params, 67, 0, 6000, 8000);
  sameSamples(played, take(params, 67, 0, 6000, 8000));
  assert.notDeepEqual(played, live({ model: 'flute' }, 67, 0, 6000, 8000));
});

test('a block that is off is silent, and all-off ends every note', () => {
  assert.ok(live({ model: 'plucked', enabled: 'off' }, 60, 0, 4000, 4096).every((v) => v === 0));
  const core = new PhysicalLive(RATE), out = new Float32Array(128);
  core.settings({ model: 'bowed' });
  core.noteOn(55, 100, 0);
  for (let t = 0; t < 40; t++) core.render(out, out, 128, (t * 128) / RATE);
  core.allOff();
  let last = 0;
  for (let t = 40; t < 400; t++) { core.render(out, out, 128, (t * 128) / RATE); last = Math.max(...out.map(Math.abs)); }
  assert.ok(last < 1e-3, `still ${last} after all-off`);
});

test('a flute of an ample 3 song keeps its high notes as they were, a written word goes first (HighNotes)', () => {
  assert.equal(withTuning({}, 3)['high-notes'], 'ample-legacy-v0.3.2');
  assert.equal(withTuning({}, 4)['high-notes'], undefined);
  assert.equal(withTuning({ 'high-notes': 'held' }, 3)['high-notes'], 'held');
});

test('a held velvet note from g5 to b6 keeps its tone, in tune, at every velocity (HighNotes)', () => {
  const rate = 44100, length = rate * 2, from = rate, window = 8192;
  for (const preset of ['velvet', 'velvet-pure']) for (const velocity of [60, 120]) for (let pitch = 79; pitch <= 95; pitch++) {
    const text = blockText({ model: 'flute', preset }), out = new Float64Array(length);
    const player = new PhysicalPlayer(knobsOf(text), text, [{ start: 0, held: length, pitch, velocity }], rate, 1n, length, null, 1);
    for (let i = 0; i < length; i++) out[i] = player.next();
    const power = (cents) => {
      const w = 2 * Math.PI * 440 * 2 ** ((pitch - 69 + cents / 100) / 12) / rate;
      let re = 0, im = 0;
      for (let i = 0; i < window; i++) { const h = 0.5 - 0.5 * Math.cos(2 * Math.PI * i / window); re += h * out[from + i] * Math.cos(w * i); im += h * out[from + i] * Math.sin(w * i); }
      return (re * re + im * im) * 8 / (window * window);
    };
    let best = 0, at = 0, total = 0;
    for (let cents = -60; cents <= 60; cents += 2) { const p = power(cents); if (p > best) { best = p; at = cents; } }
    for (let i = 0; i < window; i++) total += out[from + i] ** 2 / window;
    assert.ok(best > 0.8 * total && Math.abs(at) <= 6, `${preset} v${velocity} note ${pitch}: ${(best / total).toFixed(2)} of the sound is the tone, ${at} cents off`);
  }
});
