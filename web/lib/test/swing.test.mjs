import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { swingOffset } from '../swing.mjs';

// The shared table of the swing rule; tests/Ample.Language.Tests/SwingTests.cs reads the same file.
const table = JSON.parse(readFileSync(new URL('../../../spec-tests/swing/offsets.json', import.meta.url), 'utf8'));

test('swingOffset gives the delay of every row of the shared table', () => {
  for (const [step, index, hundredths, expected] of table.cases) assert.equal(swingOffset(step, index, hundredths), expected, `${step} ${index} ${hundredths}`);
});
