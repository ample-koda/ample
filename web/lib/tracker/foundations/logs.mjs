// The twin of src/Ample.Tracker/Foundations/Logs.cs: the same names, the same order of work, the same bits.
import { exp2 } from '../../deterministic-math.mjs';

// The logarithm that DeterministicMath does not have, with additions, multiplications and divisions only.

// The logarithm to base 2 of a number above 0, right to about 15 digits; whole powers of 2 are exact. Halving and doubling end for every other
// number too: 0 gives minus infinity, infinity gives infinity, and a number below 0 or none at all gives NaN.
export function logsLog2(value) {
  if (!(value > 0)) return value === 0 ? -Infinity : NaN;
  if (value === Infinity) return value;
  let whole = 0, x = value;
  while (x >= 1.5) {
    x /= 2;
    whole += 1;
  }
  while (x < 0.75) {
    x *= 2;
    whole -= 1;
  }
  let z = (x - 1) / (x + 1), square = z * z, power = z, sum = 0;
  for (let k = 1; k < 60; k += 2) {
    sum += power / k;
    power *= square;
  }

  return whole + sum * 2 * 1.4426950408889634;
}

// value to the power of a number.
export function logsPow(value, power) { return exp2(logsLog2(value) * power); }
