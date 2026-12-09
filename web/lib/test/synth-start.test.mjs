import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { noteStart } from '../clientside-synth2.mjs';

// The table of spec-tests/synth-start/cases.json: the C# test SynthStartTests reads the same one
const table = JSON.parse(readFileSync(new URL('../../../spec-tests/synth-start/cases.json', import.meta.url), 'utf8'));

for (const c of table.cases) {
  test(`synth note start: ${c.name}`, () => {
    assert.equal(noteStart(c.note, { ...c.take, nearest: c.nearest, offset: c.offset, exactSamplesPerBar: c.exact }), c.start);
  });
}
