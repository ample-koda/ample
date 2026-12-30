import test from 'node:test';
import assert from 'node:assert/strict';
import { onePartIn } from '../nectar-parts.mjs';

test('the parts take turns where they do not fit together', () => {
  const rows = [
    // width, height, touch, one part at a time
    [390, 700, true, true], [740, 753, true, true], [792, 920, true, true], [1024, 507, true, true], [1180, 560, true, true], [1366, 760, true, false],
    [1440, 640, false, false], [1100, 507, false, false], [900, 1080, false, false], [900, 700, false, true], [0, 0, false, false],
  ];
  for (const [width, height, touch, one] of rows) assert.equal(onePartIn({ width, height, touch }), one, `${width} by ${height}, touch ${touch}`);
});
