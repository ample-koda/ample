import test from 'node:test';
import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import { fileURLToPath } from 'node:url';
import { parseCurve, curveAt, curveMarks, isCurveKey, CURVE_LANES } from '../note-curves.mjs';

const table = JSON.parse(fs.readFileSync(fileURLToPath(new URL('../../../spec-tests/note-curves/cases.json', import.meta.url)), 'utf8'));

test('ID07: the curve texts of the shared table are read the same way', () => {
  for (const c of table.parse) assert.deepEqual(parseCurve(c.text, c.min, c.max), c.points, c.text);
});

test('ID07: a curve is a straight line between points, held before the first and after the last', () => {
  for (const c of table.at) assert.equal(curveAt(parseCurve(c.text, c.min, c.max), c.micro), c.value, `${c.text} at ${c.micro}`);
});

test('ID07: the lanes and the curve marks of an extension text', () => {
  assert.deepEqual(CURVE_LANES.map((l) => l.key), ['pitchcurve', 'xcurve', 'ycurve', 'pressurecurve', 'timbrecurve']);
  assert.ok(isCurveKey('xcurve') && !isCurveKey('x'));
  assert.equal(curveMarks(';pan=5;ycurve=auto(0:1);xcurve=auto(0:2);tie=3'), ';xcurve=auto(0:2);ycurve=auto(0:1)');
});

import { splitAutoPoints } from '../auto-points.mjs';
import { scaleCurve } from '../note-curves.mjs';
test('the point splitter is shared: strict and lenient, and a scaled curve is written back', () => {
  assert.deepEqual(splitAutoPoints('auto(1:0, 2.5:-6dB)', true), [{ position: '1', value: '0' }, { position: '2.5', value: '-6dB' }]);
  assert.equal(splitAutoPoints('auto(1:0, 2:1)', false)[1].position, ' 2');
  assert.equal(splitAutoPoints('auto(:1)', true), null);
  assert.equal(splitAutoPoints('lfo(1:1)', true), null);
  assert.equal(scaleCurve('auto(0:0,0.5:100)', (m) => m * 3), 'auto(0:0,1.5:100)');
});
