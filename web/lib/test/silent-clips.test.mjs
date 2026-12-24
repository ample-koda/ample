import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { silentClips } from '../silent-clips.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/silent-clips.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(`the silent clips: ${c.name}`, () => {
    const diagnostics = c.messages.map((message) => ({ code: 'L015', message }));
    assert.deepEqual(Object.fromEntries(silentClips({ diagnostics })), c.clips);
  });
}

test('another warning with the same words, and a song without diagnostics, say nothing about clips', () => {
  assert.equal(silentClips({ diagnostics: [{ code: 'L007', message: cases[0].messages[0] }] }).size, 0);
  assert.equal(silentClips(null).size, 0);
});
