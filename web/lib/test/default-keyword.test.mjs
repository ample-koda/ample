import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { blockSectionsAsRead } from '../synth-editing.mjs';

// the shared corpus of the keyword default and the quotes of ample 2 (spec-tests/statements/default-cases.json, also read by DefaultKeywordTests in C#)
const cases = JSON.parse(readFileSync(new URL('../../../spec-tests/statements/default-cases.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(c.id, () => {
    const read = blockSectionsAsRead(c.song, c.header).map((s) => [s.path, Object.fromEntries(s.params.map((p) => [p.name, p.value]))]);
    assert.deepEqual(read, c.sections);
  });
}
