// How the page reads tracker music with its samples (web/lib/tracker-host/reader.mjs): what is not there, what cannot be decoded, and what is read again.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { TrackerReader } from '../tracker-host/reader.mjs';
import { corpus } from './tracker-songs.mjs';

const FIXTURES = new URL('../../../spec-tests/tracker-block/fixtures/', import.meta.url);
const bytesOf = (path) => new Uint8Array(readFileSync(fileURLToPath(new URL(path, FIXTURES))));
const tiny = new TextDecoder().decode(bytesOf('tiny.ampletracker'));

// a project with the tiny song; files: what stands at a path instead (null: nothing)
function project(files = {}) {
  const asked = [];
  const reader = new TrackerReader(async (path) => {
    asked.push(path);
    if (path in files) return files[path];
    if (!path.startsWith('trackers/')) return null;
    try { return bytesOf(path.replace(/^trackers\//, '')); } catch { return null; }
  });
  return { reader, asked };
}

test('F-09 a text with all its samples is read, and each file is asked for once', async () => {
  const { reader, asked } = project();
  const load = await reader.block({ file: 'trackers/tiny.ampletracker', name: 't' });
  assert.equal(load.message, null);
  assert.deepEqual(load.missing, []);
  for (const name of ['pluck', 'saw', 'tick']) assert.equal(asked.filter((p) => p === `trackers/samples/${name}.wav`).length, 1, name);
});

test('F-09 a sample that is gone, with a loop and a hash, is named and the rest is read', async () => {
  const text = tiny.replace('file "samples/saw.wav"', `file "samples/saw.wav" sha256=${'a'.repeat(64)}`);
  assert.notEqual(text, tiny);
  const { reader } = project({ 'trackers/samples/saw.wav': null });
  const load = await reader.text(text, { folder: 'trackers' });
  assert.equal(load.message, null);
  assert.ok(load.module);
  assert.deepEqual(load.missing.map((m) => [m.code, m.name]), [['AMP5811', 'samples/saw.wav']]);
});

test('F-09 a FLAC sample that nobody decoded is said to be one, and a WAV put there later is used', async () => {
  const { reader } = project({ 'trackers/samples/tick.wav': bytesOf('samples/tick.flac') });
  const load = await reader.text(tiny, { folder: 'trackers' });
  assert.ok(load.module);
  assert.deepEqual(load.missing.map((m) => m.code), ['AMP5816']);
  reader.put('trackers/samples/tick.wav', bytesOf('samples/tick.wav'));
  assert.deepEqual((await reader.text(tiny, { folder: 'trackers' })).missing, []);
});

test('I-01 a module that was read says which program made it', async () => {
  const { bytesOf } = await import('./tracker-fixtures.mjs');
  const load = await new TrackerReader(async () => null).moduleFile(bytesOf('it-214'), 'x/song.it');
  assert.ok(load.module);
  assert.equal(typeof load.sniff.dialect, 'string');
  assert.equal(typeof load.sniff.certain, 'boolean');
});

// a 16-bit mono WAV that holds one value
function wavOf(value, frames = 100) {
  const wav = Buffer.alloc(44 + frames * 2);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVEfmt ', 8); wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22);
  wav.writeUInt32LE(44100, 24); wav.writeUInt32LE(88200, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write('data', 36); wav.writeUInt32LE(frames * 2, 40);
  for (let i = 0; i < frames; i++) wav.writeInt16LE(value, 44 + i * 2);
  return new Uint8Array(wav);
}

const ONE = 'tracker 1\nformat it\nchannel 1 pan 128\nsample 1 "a" file "samples/a.wav" rate 44100\npattern 0 rows 4 {\n  0  1 C-5 01\n}\nsequence 1 { 0 }\n';
for (const { name, steps } of corpus('sample-places.json').cases) {
  // a change on the disk makes the page forget every file; an edit in the page only the files that it wrote
  for (const all of [true, false]) {
    test(`F-02 ${name} (${all ? 'every file' : 'the changed files'} read again)`, async () => {
      const files = new Map(), reader = new TrackerReader(async (path) => files.get(path) ?? null);
      for (const { put = {}, drop = [], hears } of steps) {
        for (const [path, value] of Object.entries(put)) files.set(path, wavOf(value));
        for (const path of drop) files.delete(path);
        if (all) reader.forget(); else for (const path of [...Object.keys(put), ...drop]) reader.forget(path);
        const load = await reader.text(ONE, { folder: 'trackers' });
        assert.equal(load.message, null);
        assert.equal(load.missing.length > 0 ? null : load.module.samples[0].data[50], hears);
      }
    });
  }
}
