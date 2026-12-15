// roundingOf is the twin of Rounding.Of (#2625): the preview sends a legacy eq or filter to the build, because its twins count in floats.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { roundingOf } from '../rounding.mjs';

test('a written rounding line wins, a block pinned at 1.0 is legacy, everything else is precise', () => {
  assert.equal(roundingOf({ params: { rounding: 'legacy' }, cls: 'stable', ver: '1.1' }), 'legacy');
  assert.equal(roundingOf({ params: { rounding: '"legacy"' } }), 'legacy');
  assert.equal(roundingOf({ params: { rounding: 'precise' }, cls: 'pinned', ver: '1.0' }), 'precise');
  assert.equal(roundingOf({ params: {}, cls: 'pinned', ver: '1.0' }), 'legacy');
  assert.equal(roundingOf({ params: {}, cls: 'pinned', ver: '1' }), 'legacy');
  assert.equal(roundingOf({ params: {}, cls: 'pinned', ver: '1.1' }), 'precise');
  assert.equal(roundingOf({ params: {}, cls: 'stable', ver: '1.0' }), 'precise');
  assert.equal(roundingOf({ params: { rounding: 'other' } }), 'precise');   // as Rounding.Of: anything but legacy is precise
});

test('the preview asks roundingOf before it plays an eq or a filter in the browser', () => {
  const preview = readFileSync(new URL('../../app/clientside-preview.js', import.meta.url), 'utf8');
  for (const type of ['eq', 'filter']) {
    const branch = preview.slice(preview.indexOf(`if (node.tpl === '${type}') {`));
    assert.match(branch.slice(0, 400), /roundingOf\(node\) === 'legacy'/, type);
  }
});
