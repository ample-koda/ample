import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { readSection, setOption, shapeOf, findSection, sectionStart } from '../sections.mjs';
import { withQuoteRule } from '../quotes.mjs';

// The shared corpus of the sections (plan instrument-depth D1); tests/Ample.Language.Tests/SectionsTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/sections/cases.json', import.meta.url), 'utf8'));
const column = (lines) => lines[0].length - lines[0].trimStart().length;
const meaning = (t) => ({ path: t.path, params: t.params.map(([n, v]) => [n, v]), sections: t.sections.map(meaning) });

// the texts of the corpus are pieces of a song, read by the rule of ample 4 (SectionsTests.cs reads them outside a parse, which is the same)
test('every text of the corpus reads to the same tree and problems', () => withQuoteRule(4, () => {
  for (const c of corpus.cases) {
    const r = readSection(c.lines, 0, column(c.lines));
    assert.deepEqual(shapeOf(r.section), c.tree, c.id);
    assert.equal(r.endLine, c.endLine, c.id);
    assert.deepEqual(r.problems.map((p) => p.id), c.problems, c.id);
  }
}));

test('one line, several lines and a mixed layout read the same', () => {
  const groups = Map.groupBy(corpus.cases.filter((c) => c.same), (c) => c.same);
  for (const [, cases] of groups) for (const c of cases) assert.deepEqual(meaning(c.tree), meaning(cases[0].tree), c.id);
});

test('the one edit function writes what the corpus says and keeps the style', () => withQuoteRule(4, () => {
  for (const e of corpus.edits) {
    // the sections of the corpus stand in a block, as in a song: whether a line is a block of its own is read from the lines above it
    const lines = ['synth s {', ...e.lines, '}'], r = readSection(lines, 1, column(e.lines));
    assert.deepEqual(setOption(lines, findSection([r.section], e.path), e.name, e.value, e.maxLine ?? 140).slice(1, -1), e.expected, e.id);
  }
}));

test('a line starts a section only with a kind and a brace', () => {
  assert.equal(sectionStart('osc 1 { wave saw }'), 'osc');
  assert.equal(sectionStart('voice kick {'), 'voice');
  assert.equal(sectionStart('unison {'), 'unison');
  assert.equal(sectionStart('pattern kick:x...'), null);
  assert.equal(sectionStart('notes a.notes |> b'), null);
});

test('the readers in the browser that walk the lines of a song take a section for a section, never for a block or a parameter', async () => {
  const { codeSubject } = await import('../koda-context.mjs');
  const { linksIn } = await import('../source-links.js');
  const { addedBlocks } = await import('../koda-draft.mjs');
  const { blockRanges } = await import('../template-model.mjs');
  const { scanBlocks } = await import('../drop-targets.mjs');
  const song = [
    'composition "x" { ample 1  tempo 100  master-seed 1 }', '',
    'drum-voice kit {', '  voice kick { preset 808-kick  decay 900ms }', '  voice snare {', '    tone 200', '', '    # noise', '    noise-decay 180ms', '  }',
    '  voice hat { preset 808-hat', '    decay 40ms }', '  level 3', '}', '',
    'master out {', '  from kit.audio -> audio', '}',
  ];
  const text = song.join('\n');
  for (const line of [5, 8, 11]) {
    const from = song.slice(0, line).join('\n').length + 1;
    assert.equal(codeSubject(text, from, from + 2).block?.name, 'kit', `line ${line + 1}`);
  }
  assert.deepEqual(linksIn(song[4], ['kit', 'snare', 'out'], []), []);
  assert.deepEqual(addedBlocks(song.map((l) => '+' + l).join('\n')).map((b) => b.name), ['kit', 'out']);
  assert.deepEqual(blockRanges(text).map((r) => [r.name, r.start, r.end]), [['kit', 2, 13], ['out', 15, 17]]);
  assert.deepEqual(scanBlocks(text).blocks.find((b) => b.name === 'kit').params.map((p) => p.name), ['level']);
});
