import test from 'node:test';
import assert from 'node:assert/strict';
import { encodeRecording } from '../recorder-model.mjs';
import { readWavFloat } from '../float-wav.mjs';
import { sameSamples } from './sample-compare.mjs';

const left = Float32Array.from([0, 0.5, -0.25, 0.123456]), right = Float32Array.from([0.1, -0.5, 0.25, -0.75]);

test('a float file is read as it was written', () => {
  const read = readWavFloat(encodeRecording(left, right, 48000, 'float'));
  assert.equal(read.bits, 33);
  sameSamples(Array.from(read.left), Array.from(left));
  sameSamples(Array.from(read.right), Array.from(right));
});

test('a 24-bit file keeps the 24-bit steps and a 16-bit file is read at its own scale', () => {
  const read24 = readWavFloat(encodeRecording(left, null, 44100, '24'));
  assert.equal(read24.bits, 24);
  assert.equal(read24.right, null);
  assert.ok(Math.abs(read24.left[3] - 0.123456) <= 0.5 / 8388608 + 1e-9);
  const read16 = readWavFloat(encodeRecording(left, null, 44100, '16'));
  assert.equal(read16.bits, 16);
  assert.equal(read16.left[1], 0.5);
});

test('a file that is not a WAV gives null', () => assert.equal(readWavFloat(new Uint8Array(64)), null));

test('a truncated extensible header gives null and does not throw', () => {
  const bytes = new Uint8Array(44);
  const view = new DataView(bytes.buffer);
  bytes.set([...'RIFF'].map((c) => c.charCodeAt(0)), 0); bytes.set([...'WAVE'].map((c) => c.charCodeAt(0)), 8); bytes.set([...'fmt '].map((c) => c.charCodeAt(0)), 12);
  view.setInt32(16, 40, true);   // the chunk claims 40 bytes, the file holds 24 of them
  view.setUint16(20, 0xfffe, true); view.setUint16(22, 2, true); view.setInt32(24, 48000, true); view.setUint16(34, 32, true);
  assert.equal(readWavFloat(bytes), null);
});
