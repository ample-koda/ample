// An option of a section in a block that stands on one line: the shared table spec-tests/sections/one-line-block-edits.json, which
// tests/Ample.Language.Tests/SectionsOneLineBlockTests.cs holds the edit of the Studio to as well.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { findSection, setOption } from '../sections.mjs';
import { blockSections } from '../synth-editing.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/sections/one-line-block-edits.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(`an option of a section in a block on one line: ${c.name}`, () => {
    const section = findSection(blockSections(c.lines, c.header), c.path);
    assert.ok(section, 'the section is read');
    assert.deepEqual(setOption(c.lines, section, c.option, c.value, undefined, c.header), c.want);
  });
}

// the case of the review, without a song around it: whether a line is a block is not read from its indent
test('an indented block on one line that is longer than a line goes over several lines whole', async () => {
  const { readSection } = await import('../sections.mjs');
  const line = `    synth b { osc 1 { wave saw; level -6 dB }${' '.repeat(100)}release 200 ms }`;
  const section = readSection([line], 0, line.indexOf('osc 1')).section;
  assert.deepEqual(setOption([line], section, 'level', '-12 dB'), ['    synth b {', '      osc 1 { wave saw; level -12 dB }', '      release 200 ms', '    }']);
});

// a text with a lone brace above the block (a prose value): counting braces from the top says "a block is still open"; the caller's header does not ask
test('a lone brace in a text above does not turn an indented block on one line into a section line', () => {
  const block = `    synth b { osc 1 { wave saw; level -6 dB }${' '.repeat(100)}release 200 ms }`;
  const lines = ['composition "x" { ample 4  tempo 120  master-seed 1 }', 'speech s {', '  text hello { world', '}', block];
  const section = findSection(blockSections(lines, 4), 'osc1');
  assert.deepEqual(setOption(lines, section, 'level', '-12 dB', undefined, 4).slice(4), ['    synth b {', '      osc 1 { wave saw; level -12 dB }', '      release 200 ms', '    }']);
});
