import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { adjustableValues, blockRanges, firstBar, makeTemplate, switchableBlocks, templateId, templateProblems } from '../template-model.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/template-sources/cases.json', import.meta.url), 'utf8'));

for (const c of cases) {
  for (const [ends, end] of [['', '\n'], [' (Windows line ends)', '\r\n']]) {
    test(`${c.name}${ends}`, () => {
      const text = c.text.join(end);
      assert.deepEqual(blockRanges(text), c.blocks);
      assert.deepEqual(adjustableValues(text), c.values);
      assert.deepEqual(switchableBlocks(text), c.switches);
      assert.equal(firstBar(text), c.firstBar);
    });
  }
}

test('a template is checked', () => {
  const t = makeTemplate({ name: 'My chain', source: 'piano keys {\n  humanize {{feel}}\n}', settings: [{ name: 'feel', label: 'Feel', default: '10' }] });
  assert.equal(t.id, 'my-chain');
  assert.deepEqual(templateProblems(t), []);
  assert.ok(templateProblems({ ...t, settings: [] }).some((p) => /no setting/.test(p)));
  assert.ok(templateProblems({ format: 2 }).length > 0);
  assert.equal(makeTemplate({ name: 'w', source: 'volume v {\r\n}' }).source, 'volume v {\n}');
  assert.equal(templateId('  Dust & Iron! '), 'dust-iron');
});
