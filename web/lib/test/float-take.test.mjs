import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { decodeFloatTake, ditherChannel, encodeFloatTake, floatMaster, floatMasterLimit, isFloatTake, roundSample } from '../float-take.mjs';
import { sameSamples } from './sample-compare.mjs';

// the input of the shared case (also in tests/Ample.Engine.Tests/FloatTakeTests.cs): only additions, multiplications and divisions, rounded to float
const sharedInput = (frames, amplitude, step) => Float32Array.from({ length: frames }, (_, i) => Math.fround(((Number(BigInt(i) * BigInt(step) % 20001n)) - 10000) / 10000 * amplitude));
const SHARED_HASH = '844779dfe36e8aa08d5c7d8ec58404dbeed97427206cec5c654b521b8d25c9c2';

test('the master of the shared case gives the samples of the server (FloatTakeTests)', () => {
  const left = sharedInput(9000, 1.7, 7919), right = sharedInput(9000, 0.0004, 104729);
  const [l, r] = floatMasterLimit(-150, 44100, [left, right]);
  const a = ditherChannel(l, 0, 0, 44100), b = ditherChannel(r, 0, 1, 44100);
  const bytes = Buffer.alloc((a.length + b.length) * 2);
  a.forEach((v, i) => bytes.writeInt16LE(v, i * 2));
  b.forEach((v, i) => bytes.writeInt16LE(v, (a.length + i) * 2));
  assert.equal(createHash('sha256').update(bytes).digest('hex'), SHARED_HASH);
});

test('a float take keeps its samples and a 16-bit reader gets the nearest step', () => {
  const left = Float32Array.from([0, 0.5 / 32768, -1.5 / 32768, 0.25, -1.25, 2, 1e-7]);
  const right = left.map((v) => -v);
  const take = decodeFloatTake(encodeFloatTake(left, right, 8000));
  assert.ok(isFloatTake(encodeFloatTake(left, null, 8000)));
  sameSamples(Array.from(take.left), Array.from(left));
  sameSamples(Array.from(take.right), Array.from(right));
  assert.deepEqual(Array.from(left, roundSample), [0, 1, -2, 8192, -32768, 32767, 0]);
});

test('the dither keeps digital silence and a range gets the noise of the same frames', () => {
  assert.ok(ditherChannel(new Float32Array(500), 9, 1, 77).every((v) => v === 0));
  const whole = sharedInput(1600, 0.0003, 31);
  const all = ditherChannel(whole, 5, 1, 0), range = ditherChannel(whole.subarray(800), 5, 1, 800);
  sameSamples(Array.from(range), Array.from(all.subarray(800)));
});

// the chain case of tests/Ample.Engine.Tests/FloatTakeChainTests.cs: a quiet take, +18 dB of volume, a mixer with a second input panned right at -3 dB, the master
const CHAIN_HASH = '9dd958be61a6b60457d2372b696990af2abbd9286277adb1ce6b1ac71edf0669';
test('volume after a quiet take, then mixer and master, give the samples of the server (FloatTakeChainTests)', async () => {
  const { volumeAudio } = await import('../clientside-volume.mjs');
  const { mixAudioBuffers } = await import('../clientside-mix.mjs');
  const quiet = { sampleRate: 44100, channels: [sharedInput(9000, 0.004, 7919)] };
  const other = { sampleRate: 44100, channels: [sharedInput(9000, 0.3, 104729), sharedInput(9000, 0.25, 31)] };
  const params = { enabled: 'on', gain: '18 dB', left_gain: '0 dB', right_gain: '0 dB', left: 'on', right: 'on', mono: 'off' };
  const raised = volumeAudio(quiet, params, 120, 1, true);
  const mix = await mixAudioBuffers([{ audio: raised, index: 0 }, { audio: other, index: 1 }], { gains: '0 -3', pan: 'c r', busGain: '0', floatTakes: true });
  const out = floatMaster(mix.channels, -100, 44100, 0, 0);
  const bytes = Buffer.alloc(out[0].length * out.length * 2);
  for (let i = 0; i < out[0].length; i++) for (let c = 0; c < out.length; c++) bytes.writeInt16LE(out[c][i], (i * out.length + c) * 2);
  assert.equal(createHash('sha256').update(bytes).digest('hex'), CHAIN_HASH);
});
