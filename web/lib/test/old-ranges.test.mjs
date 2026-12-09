import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { OLD_RANGES, cutOldRange, oldRangeParams } from '../old-ranges.mjs';

// The cut of the 1.x ranges in an ample 1 song; tests/Ample.Language.Tests/OldRangesTests.cs reads the same rows.
const table = JSON.parse(readFileSync(new URL('../../../spec-tests/old-ranges/cuts.json', import.meta.url), 'utf8'));

test('an ample 1 song cuts a 1.x value to its range, as the migration writes it', () => {
  for (const [type, name, value, expected] of table.cases) {
    const [, min, max] = OLD_RANGES[type].find(([n]) => n === name);
    assert.equal(cutOldRange(value, min, max), expected, `${type} ${name} ${value}`);
  }
});

test('the cut is made only in an ample 1 song, without sections and when the block is on', () => {
  const params = { ratio: '30' };
  assert.deepEqual(oldRangeParams('compressor', params, { version: 1 }), { ratio: '20' });
  assert.equal(oldRangeParams('compressor', params, { version: 2 }), params);   // ample 2: the build refuses it (AMP5351)
  assert.equal(oldRangeParams('compressor', params, { version: 1, sections: true }), params);
  assert.equal(oldRangeParams('compressor', { ...params, enabled: 'off' }, { version: 1 }).ratio, '30');
  assert.equal(oldRangeParams('delay', { time: '9000' }, { version: 1 }).time, '9000');
});
