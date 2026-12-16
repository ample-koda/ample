import test from 'node:test';
import assert from 'node:assert/strict';
import { encodeRecording, normalizeBoth, toInt24 } from '../recorder-model.mjs';
import { decodeFloatTake, isFloatTake } from '../float-take.mjs';
import { sameSamples } from './sample-compare.mjs';

const left = Float32Array.from([0, 0.5, -0.25, 1.5, 1e-7]);
const right = Float32Array.from([0.1, -0.5, 0.25, -1.5, 0]);

test('a float recording keeps every sample, also above full scale', () => {
  const wav = encodeRecording(left, right, 48000, 'float');
  assert.ok(isFloatTake(wav));
  const back = decodeFloatTake(wav);
  sameSamples(Array.from(back.left), Array.from(left));
  sameSamples(Array.from(back.right), Array.from(right));
});

test('a 24-bit recording has real low bytes and clips at full scale', () => {
  const wav = encodeRecording(left, null, 44100, ' 24'.trim());
  assert.equal(wav.length, 44 + left.length * 3);
  assert.equal(new DataView(wav.buffer).getUint16(34, true), 24);
  assert.notEqual(wav[44 + 3 * 4], 0);   // 1e-7 * 2^23 rounds to 1: the low byte is set
  assert.equal(toInt24(1.5), 8388607);
  assert.equal(toInt24(-1.5), -8388608);
});

test('a 16-bit stereo recording interleaves two channels', () => {
  const wav = encodeRecording(left, right, 44100, '16');
  const view = new DataView(wav.buffer);
  assert.equal(view.getUint16(22, true), 2);
  assert.equal(view.getInt16(44 + 4, true), 16384);
  assert.equal(view.getInt16(46 + 4, true), -16384);
});

test('normalizing both channels keeps their balance', () => {
  const [l, r] = normalizeBoth(Float32Array.from([0.2]), Float32Array.from([0.1]), 0.9);
  assert.ok(Math.abs(l[0] - 0.9) < 1e-6);
  assert.ok(Math.abs(r[0] - 0.45) < 1e-6);
});
