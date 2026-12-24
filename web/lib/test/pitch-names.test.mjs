import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { pitchTip, shownPitch, writtenPitch } from '../pitch-names.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/pitch-names.json', import.meta.url), 'utf8'));
for (const c of cases) {
  test(`the names of ${c.pitch}`, () => {
    assert.equal(writtenPitch(c.pitch), c.written);
    assert.equal(shownPitch(c.pitch, 'c4'), c.c4);
    assert.equal(shownPitch(c.pitch, 'c5'), c.c5);
    assert.equal(shownPitch(c.pitch), c.c4);   // nobody chose
    assert.equal(pitchTip(c.pitch, 'c5'), c.tip);
    assert.equal(pitchTip(c.pitch, 'c4'), c.written);
  });
}
