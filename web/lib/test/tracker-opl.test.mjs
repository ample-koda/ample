// KP-14 the FM chip is to the last bit the one of OpenMPT: spec-tests/tracker/opl.json holds writes and the hash of what that chip made of them
// (tools/tracker-oracle/run.mjs fm --write). The twin is tests/Ample.Tracker.Tests/OplChipTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { foundations } from '../tracker/index.mjs';
import { corpusJson } from './tracker-fixtures.mjs';

test('KP-14 the chip of OpenMPT', async (t) => {
  const { songs } = corpusJson('opl.json');
  assert.equal(songs.length, 24);
  for (const { name, sha256, writes } of songs) {
    await t.test(name, () => {
      const chip = new foundations.Opl3Chip(foundations.Opl3Chip.nativeRate), hash = createHash('sha256');
      for (let i = 0; i < writes.length; i += 2) {
        if (writes[i] >= 0) {
          chip.write(writes[i], writes[i + 1]);
          continue;
        }
        const sound = new Float32Array(writes[i + 1] * 2);
        chip.render(sound, null, writes[i + 1]);
        hash.update(new Uint8Array(Int16Array.from(sound, (x) => x * 32768).buffer));
      }
      assert.equal(hash.digest('hex'), sha256);
    });
  }
});
