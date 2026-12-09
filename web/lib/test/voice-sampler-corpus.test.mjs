// The sampler 2.0 with the marks and curves of a note: the saved table (spec-tests/voice-sampler/cases.json) is what the JavaScript twin renders now,
// and the C# renderer is compared with the same table (NoteExpressionTests).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { CASES, RATE, renderCase } from '../../../tools/gen-voice-sampler-corpus.mjs';

const table = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-sampler/cases.json', import.meta.url), 'utf8'));

test('the saved sampler table is what the twin renders', () => {
  assert.equal(table.cases.length, CASES.length);
  assert.equal(table.rate, RATE);
  for (const c of table.cases) {
    const { left, right } = renderCase(c);
    c.at.forEach((f, k) => {
      assert.equal(left[f], c.left[k], `${c.id} left ${f}`);
      assert.equal(right[f], c.right[k], `${c.id} right ${f}`);
    });
  }
});

test('the marks change the sound against a note without them', () => {
  const [a, gain, curves] = table.cases;
  assert.ok(a.energy > 0 && gain.energy > 0);
  assert.notEqual(curves.energy, gain.energy);
});
