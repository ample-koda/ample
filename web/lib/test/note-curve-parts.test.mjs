import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { cutCurve, cutCurves } from '../note-curve-parts.mjs';
import { mergedRows } from '../lite-gestures.mjs';
import { sliceNote } from '../lite-roll-model.mjs';
import { format, parse } from '../notes-model.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/note-curve-parts.json', import.meta.url), 'utf8'));
for (const c of cases) test(c.name, () => assert.equal(cutCurve(c.curve, c.from * 1e6, c.length * 1e6), c.out));

test('a note without a curve gets none, and ticks of a clip are turned into beats', () => {
  assert.deepEqual(cutCurves({ pan: 5 }, 0, 480, 480), {});
  assert.deepEqual(cutCurves({ xcurve: 'auto(0:0,2:100)' }, 480, 480, 480), { xcurve: 'auto(0:50,1:100)' });
});

test('a note that is cut in two goes on with its movement', () => {
  const model = parse('1:0:4:60:96;pressurecurve=auto(0:0,4:100)', 1_000_000), [row] = mergedRows(model);
  assert.equal(format(sliceNote(model, row, 1_000_000)), '1:0:1:60:96;pressurecurve=auto(0:0,1:25) 1:1:3:60:96;pressurecurve=auto(0:25,3:100)');
});
