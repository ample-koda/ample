import test from 'node:test';
import assert from 'node:assert/strict';
import { ringmodAudio, ringmodSetting, ringmodNeedsServer, RINGMOD_PRESETS } from '../clientside-ringmod.mjs';
import { sameSamples } from './sample-compare.mjs';

const flat = (n, rate) => ({ sampleRate: rate, channels: [new Float32Array(n).fill(1)] });
const crossings = (x, from = 0, to = x.length) => { let c = 0; for (let i = from + 1; i < to; i++) if ((x[i - 1] < 0) !== (x[i] < 0)) c++; return c; };

test('a flat sound becomes the tone at full mix, and mix 0 or off keeps it', async () => {
  const out = await ringmodAudio(flat(16000, 16000), { frequency: '100 Hz' }, 60, 1);
  assert.ok(Math.abs(crossings(out.channels[0]) - 200) <= 2);
  const dry = await ringmodAudio(flat(100, 16000), { frequency: '100 Hz', mix: '0' }, 60, 1);
  sameSamples([...dry.channels[0]], new Array(100).fill(1));
  const input = flat(10, 16000);
  assert.equal(await ringmodAudio(input, { enabled: 'off' }, 60, 1), input);
});

test('presets fill in what the block does not write; the block wins', () => {
  assert.equal(ringmodSetting({ preset: 'robot' }, 'frequency'), '30 Hz');
  assert.equal(ringmodSetting({ preset: 'robot', frequency: '200 Hz' }, 'frequency'), '200 Hz');
  assert.equal(ringmodSetting({}, 'frequency'), '440 Hz');
  assert.deepEqual(Object.keys(RINGMOD_PRESETS), ['robot', 'bell', 'alien', 'radio']);
});

test('square at mix 30 never lies between its two levels (radio)', async () => {
  const out = await ringmodAudio(flat(1600, 16000), { preset: 'radio' }, 60, 1);
  for (const v of out.channels[0]) assert.ok(Math.abs(v - 1) < 1e-6 || Math.abs(v - 0.4) < 1e-6, String(v));
});

test('a steady tone runs on the song clock: bar 2 continues bar 1', async () => {
  // 60 bpm, 4 beats: a bar is 4 s; 110.125 Hz * 4 s = 440.5 cycles, so bar 2 is bar 1 upside down
  const rate = 1000, a = await ringmodAudio(flat(4000, rate), { frequency: '110.125 Hz' }, 60, 1), b = await ringmodAudio(flat(4000, rate), { frequency: '110.125 Hz' }, 60, 2);
  for (let i = 0; i < 4000; i += 37) assert.ok(Math.abs(a.channels[0][i] + b.channels[0][i]) < 1e-6);
});

test('notes, curves and controls go to the build', async () => {
  assert.equal(ringmodNeedsServer({ follow: 'notes' }), true);
  assert.equal(ringmodNeedsServer({ frequency: 'auto(1:30, 5:600)' }), true);
  assert.equal(ringmodNeedsServer({ preset: 'alien' }), false);
  await assert.rejects(ringmodAudio(flat(10, 1000), { follow: 'notes' }, 60, 1));
});

test('an unknown shape is refused and a frequency of 0 is kept at the lowest frequency', async () => {
  await assert.rejects(ringmodAudio(flat(10, 1000), { shape: 'squre' }, 60, 1), /Unsupported ring mod shape/);
  const zero = await ringmodAudio(flat(4000, 1000), { frequency: '0' }, 60, 1);
  assert.ok(Math.max(...zero.channels[0].slice(2000)) > 0);
});

test('a range build with a wobble gives the samples of the full build (the carrier runs on the song clock)', async () => {
  // 60 bpm, 4 beats: a bar is 4 s; 1000 Hz rate
  const params = { frequency: '100.3 Hz', wobble_rate: '0.7 Hz', wobble_depth: '50 %' };
  const signal = (n, from = 0) => ({ sampleRate: 1000, channels: [Float32Array.from({ length: n }, (_, i) => 0.5 + ((from + i) % 97) / 400)] });
  const full = await ringmodAudio(signal(12000), params, 60, 1), range = await ringmodAudio(signal(4000, 8000), params, 60, 3);
  for (let i = 0; i < 4000; i++) assert.ok(Math.abs(full.channels[0][8000 + i] - range.channels[0][i]) < 1e-9, `frame ${i}`);
});
