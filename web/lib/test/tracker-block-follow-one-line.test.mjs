// The lists of a tracker block that stands on one line, after a command: the table that TrackerBlockFollow.Patches is held to as well
// (tests/Ample.Engine.Tests/TrackerBlockFollowOneLineTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { followPatches } from '../tracker-host/block-follow.mjs';
import { patched } from '../tracker-host/tracker-document.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker-block/follow-one-line.json', import.meta.url), 'utf8'));
const same = (n) => n, unknown = () => undefined;
const byTable = (table = {}) => (n) => (n in table ? table[n] : n);

for (const c of cases) {
  test(`a tracker block on one line follows: ${c.name}`, () => {
    const numbers = {
      channel: byTable(c.channel),
      plugin: byTable(c.plugin),
      instrument: same,
      sequence: same,
      moves: true,
      name: { channel: unknown, instrument: unknown, sequence: unknown },
    };
    const text = c.before + c.block + c.after, patches = followPatches(text, c.before.split('\n').length - 1, numbers);
    assert.ok(patches.length > 0, 'something changes');
    patches.forEach((p, i) => assert.ok(i === 0 || p.start >= patches[i - 1].start + patches[i - 1].length, 'the changes are sorted and apart'));
    // the whole text: what stands before and behind the block is as it was, byte for byte
    assert.equal(patched(text, patches), c.before + c.want + c.after);
  });
}
