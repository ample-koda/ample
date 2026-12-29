// The samples outside a module, one limit for all of them (TrackerFilesTests, security finding 209).
import test from 'node:test';
import assert from 'node:assert/strict';
import { limits, trackerText } from '../tracker/index.mjs';
import { TrackerReader } from '../tracker-host/reader.mjs';

const FRAMES = 1000;

function wav() {
  const bytes = new Uint8Array(44 + FRAMES * 2), v = new DataView(bytes.buffer), word = (at, s) => [...s].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  word(0, 'RIFF'); v.setUint32(4, bytes.length - 8, true); word(8, 'WAVEfmt '); v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, 1, true);
  v.setUint32(24, 44100, true); v.setUint32(28, 88200, true); v.setUint16(32, 2, true); v.setUint16(34, 16, true); word(36, 'data'); v.setUint32(40, FRAMES * 2, true);
  for (let i = 0; i < FRAMES; i++) v.setInt16(44 + i * 2, 1000, true);
  return bytes;
}

const song = (samples) => `tracker 1\nformat mptm\nchannel 1 pan 128\n${Array.from({ length: samples }, (_, i) => `sample ${i + 1} "s" external "C:/x/a.wav"\n`).join('')}`
  + 'pattern 0 rows 4 {\n  0 1 C-5 01 .. ...\n}\nsequence 1 { 0 } speed 6\n';
const read = (samples, most) => new TrackerReader(async (path) => (path === 'outside/a.wav' ? wav() : null), most).text(song(samples), { samples: 'outside' });

test('samples that name one file outside the module share its sound', async () => {
  assert.ok(trackerText.looksLike(song(1)));
  const { module, missing } = await read(30, limits.default);
  assert.equal(missing.length, 0);
  assert.equal(module.samples.length, 30);
  assert.ok(module.samples.every((s) => s.frames === FRAMES && s.data === module.samples[0].data));
});

test('samples outside the module count for its limit together', async () => {
  const { module, missing } = await read(30, limits.of({ maxSampleBytes: 5 * FRAMES * 2 }));
  assert.equal(module.samples.filter((s) => s.frames === FRAMES).length, 5);
  assert.deepEqual(missing.map((m) => m.sample), Array.from({ length: 25 }, (_, i) => i + 6));
  assert.match(missing[0].sentence, /bytes of samples are more than AMPLE reads: at most 10000/);
});
