import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { shardFileName, splitVectors, readVectors, writeVectors, oversizedShard } from '../dsp-vectors-store.mjs';

const sample = { cases: { 'a~x': { n: 1 }, 'a~y': { n: 2 }, b: { n: 3 } }, sources: { 'drums:beat': { n: 4 } }, engineOnly: {},
  oddContext: { 'odd-x:a': { n: 5 } }, signal: { s: 1 }, generator: 'g', engineHash: 'h' };

test('shard file names are filename-safe and different blocks never share one', () => {
  assert.equal(shardFileName('synth'), 'synth.json');
  assert.equal(shardFileName('a b/c'), 'a_x20b_x2fc.json');
  assert.notEqual(shardFileName('😀'), shardFileName('ὠ0'));
  assert.equal(shardFileName('😀'), '_u01f600.json');
  assert.notEqual(shardFileName('Ab'), shardFileName('ab'));
  assert.equal(splitVectors({ cases: { 'a b': {}, 'a_x20b': {} } }).shards.length, 2);
});

test('write then read gives the same vectors, and writing twice gives the same bytes', () => {
  const dir = mkdtempSync(join(tmpdir(), 'vec-store-')) + '/';
  try {
    writeVectors(sample, dir);
    assert.deepEqual(readVectors(dir), sample);
    const first = readFileSync(dir + 'a.json', 'utf8'); writeVectors(readVectors(dir), dir);
    assert.equal(readFileSync(dir + 'a.json', 'utf8'), first);
    assert.equal(oversizedShard(dir), null);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('a shard over the limit fails and names the shard', () => {
  assert.throws(() => splitVectors(sample, 10), /shard a\.json/);
  const dir = mkdtempSync(join(tmpdir(), 'vec-store-')) + '/';
  try {
    writeVectors(sample, dir);
    writeFileSync(dir + 'b.json', 'x'.repeat(100));
    assert.match(oversizedShard(dir, 50), /shard \w+\.json/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});
