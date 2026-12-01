import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { isHiddenTemplate, offeredTemplates } from '../hidden-blocks.mjs';

const dir = new URL('../../../spec/templates/', import.meta.url);
const all = fs.readdirSync(dir).filter((f) => f.endsWith('.json')).map((f) => JSON.parse(fs.readFileSync(new URL(f, dir), 'utf8')));

test('over the real templates the rule hides exactly one block type and every other one stays offered', () => {
  const hidden = all.filter(isHiddenTemplate);
  assert.equal(hidden.length, 1);
  assert.equal(hidden[0].category, 'Instruments');
  assert.equal(offeredTemplates(all).length, all.length - 1);
  assert.ok(!offeredTemplates(all).includes(hidden[0]));
});

test('the rule needs the Instruments category and a text parameter named plugin', () => {
  const param = { name: 'plugin', kind: 'text' };
  assert.equal(isHiddenTemplate({ category: 'Instruments', parameters: [param] }), true);
  assert.equal(isHiddenTemplate({ category: 'Effects', parameters: [param] }), false);
  assert.equal(isHiddenTemplate({ category: 'Instruments', parameters: [{ name: 'voice', kind: 'text' }] }), false);
  assert.equal(isHiddenTemplate({ category: 'Instruments' }), false);
  assert.deepEqual(offeredTemplates(undefined), []);
});
