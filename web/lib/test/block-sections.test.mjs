// #1815: the editor's reader of the web finds the same sections of a block as the song parser when other text shares their lines (spec-tests/block-sections).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { blockSections } from '../synth-editing.mjs';

const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/block-sections/cases.json', import.meta.url), 'utf8'));
const head = ['composition "x" { ample 1  tempo 100  master-seed 1 }', '', 'synth lead {'];

for (const c of corpus.cases) {
  test(`block sections: ${c.id}`, () => {
    const lines = [...head, ...c.body, '}', ''], header = 2;
    assert.deepEqual(blockSections(lines, header).map((s) => [s.path, s.line - header, s.closeLine - header]), c.sections);
  });
}
