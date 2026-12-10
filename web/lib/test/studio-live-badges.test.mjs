// The live badges of the studio window find the parameter of a row by its label; an automated row says "Label (automated)" (panels/helpers.js).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

test('the label of an automated row is read without its (automated) mark', () => {
  const source = readFileSync(new URL('../../app/studio/modal.js', import.meta.url), 'utf8');
  const found = /textContent \|\| ''\)\.replace\((\/.*?\/[a-z]*), ''\)/.exec(source);
  assert.ok(found, 'the label reader was not found in modal.js');
  const mark = new Function(`return ${found[1]};`)();
  assert.equal('Threshold (automated)'.replace(mark, '').trim(), 'Threshold');
  assert.equal('Threshold'.replace(mark, '').trim(), 'Threshold');
  assert.equal('Gains'.replace(mark, '').trim(), 'Gains');
});
