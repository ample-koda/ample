import test from 'node:test';
import assert from 'node:assert/strict';
import { bitcrusherAudio } from '../clientside-bitcrusher.mjs';
import { sameSamples } from './sample-compare.mjs';

test('bitcrusher reduces bit depth and holds samples while mix zero stays dry', async () => {
  const audio = { sampleRate: 8, channels: [Float32Array.of(0.8, 0.22, 0.33, 0.9)] };
  const held = await bitcrusherAudio(audio, { bits: '2', downsample: '2', mix: '100%' }, new AbortController().signal);
  assert.equal(held.channels[0][1], held.channels[0][0]);
  assert.equal(held.channels[0][3], held.channels[0][2]);
  assert.notEqual(held.channels[0][0], held.channels[0][2]);
  const dry = await bitcrusherAudio(audio, { bits: '2', downsample: '2', mix: '0%' }, new AbortController().signal);
  sameSamples([...dry.channels[0]], [...audio.channels[0]]);
});

test('bitcrusher bypass preserves source and cancellation is honored', async () => {
  const audio = { sampleRate: 8, channels: [Float32Array.of(0.25)] };
  assert.equal(await bitcrusherAudio(audio, { enabled: 'off' }, new AbortController().signal), audio);
  const controller = new AbortController(); controller.abort();
  await assert.rejects(() => bitcrusherAudio(audio, {}, controller.signal), { name: 'AbortError' });
});

// 2026-12-07 audit: the bitcrusher as Effects.Crush reads it, worked out by hand. bits 4 (shift 12), downsample 2, mix 60 (6000 of 10000):
// held = (x >> 12) << 12 at every second sample; out = trunc(x * 4000 / 10000) + trunc(held * 6000 / 10000).
// 1000: held 0, out 400. -1000 (held 0): -400. 12345: held 12288, out 4938 + 7372 = 12310. 300 (held 12288): 120 + 7372 = 7492.
test('a partial mix cuts dry and wet to whole sample values as the build does', async () => {
  const audio = { sampleRate: 8, channels: [Float32Array.of(1000, -1000, 12345, 300).map((v) => v / 32768)] };
  const out = await bitcrusherAudio(audio, { bits: '4', downsample: '2', mix: '60' });
  assert.deepEqual([...out.channels[0]].map((v) => Math.round(v * 32768)), [400, -400, 12310, 7492]);
});

test('bits and downsample follow curves as the build reads them; a flat curve is the fixed value', async () => {
  // tempo 240 at rate 1000: a bar is 1000 samples; the input is i % 97 * 256 (whole 16-bit values)
  const audio = { sampleRate: 1000, channels: [Float32Array.from({ length: 2000 }, (_, i) => (i % 97) * 256 / 32768)] };
  const run = async (params) => [...(await bitcrusherAudio(audio, params, new AbortController().signal, 240, 1)).channels[0]];
  assert.deepEqual(await run({ bits: 'auto(1:5, 3:5)', downsample: 'auto(1:4, 3:4)' }), await run({ bits: '5', downsample: '4' }));
  assert.deepEqual(await run({ bits: 'auto(1:8, 3:8)' }), await run({}));
  // the hold is 1 + 2 * i / 1000 rounded: 1 before sample 250, 2 from it
  const y = (await run({ bits: '16', downsample: 'auto(1:1, 2:3)' })).map((v) => Math.round(v * 32768));
  assert.deepEqual(y.slice(249, 254), [249 % 97 * 256, 250 % 97 * 256, 250 % 97 * 256, 252 % 97 * 256, 252 % 97 * 256]);
  // bits 4 at bar 1, 12 at bar 2: half way 8
  const z = (await run({ bits: 'auto(1:4, 2:12)' })).map((v) => Math.round(v * 32768));
  assert.equal(z[500], ((500 % 97 * 256) >> 8) << 8);
  assert.equal(z[1000], ((1000 % 97 * 256) >> 4) << 4);
});
