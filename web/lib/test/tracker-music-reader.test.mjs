// How the page reads tracker music with its samples (web/lib/tracker-host/reader.mjs): what is not there, what cannot be decoded, and what is read again.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { TrackerReader } from '../tracker-host/reader.mjs';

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
