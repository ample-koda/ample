// EngineMath.Log2, Log10, Atan2 and Cbrt give these bits in the build (tests/Ample.Math.Tests/EngineMathTests.cs holds the same table).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { log2, log10, atan2, cbrt } from '../engine-math.mjs';

const bits = (v) => { const b = new Float64Array([v]); return new BigUint64Array(b.buffer)[0].toString(16).padStart(16, '0').toUpperCase(); };
const table = [
  ['Log2', 0.001, 0, 'C023EE7B471B3A95'],
  ['Log10', 0.001, 0, 'C008000000000000'],
  ['Cbrt', 0.001, 0, '3FB9999999999999'],
  ['Log2', 0.37, 0, 'BFF6F350602FF033'],
  ['Log10', 0.37, 0, 'BFDBA2953C667E00'],
  ['Cbrt', 0.37, 0, '3FE6F914D1BAB00C'],
  ['Log2', 1.5, 0, '3FE2B803473F7AD0'],
  ['Log10', 1.5, 0, '3FC68A288B60B7FB'],
  ['Cbrt', 1.5, 0, '3FF250BFE1B082F5'],
  ['Log2', 3, 0, '3FF95C01A39FBD68'],
  ['Log10', 3, 0, '3FDE8927964FD5FD'],
  ['Cbrt', 3, 0, '3FF7137449123EF6'],
  ['Log2', 7.25, 0, '4006DD2523D54CB6'],
  ['Log10', 7.25, 0, '3FEB87E392374DD6'],
  ['Cbrt', 7.25, 0, '3FFEF78E2C12C61B'],
  ['Log2', 440, 0, '4021900E6160002D'],
  ['Log10', 440, 0, '400525CA84504137'],
  ['Cbrt', 440, 0, '401E6C7256F9B405'],
  ['Log2', 12345.678, 0, '402B2EF5B86E63D0'],
  ['Log10', 12345.678, 0, '40105DB618083A9E'],
  ['Cbrt', 12345.678, 0, '40371CAEC6430A06'],
  ['Atan2', 0.3, 0.7, '3FD9E9BF3D20DC71'],
  ['Atan2', -2.5, 1.1, 'BFF280295E5F3C21'],
  ['Atan2', 1, -4, '40072C43F4B1650A'],
  ['Atan2', -0.2, -0.9, 'C0076225D32ABDBC'],
];

test('log2, log10, atan2 and cbrt give the bits of the build', () => {
  for (const [f, a, b, expected] of table) {
    const value = f === 'Log2' ? log2(a) : f === 'Log10' ? log10(a) : f === 'Cbrt' ? cbrt(a) : atan2(a, b);
    assert.equal(bits(value), expected, `${f}(${a}, ${b})`);
  }
});
