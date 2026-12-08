// The master seed of a vector song, read from its composition line (twin of the engine's seed of the song).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { songMasterSeed } from '../dsp-song-render.mjs';

test('the master seed of the composition line is read', () => {
  assert.equal(songMasterSeed('composition "vec" { ample 1  tempo 120  master-seed 31337 }'), 31337n);
  assert.equal(songMasterSeed('composition "vec" { ample 1  tempo 120 }'), 0n);
});
