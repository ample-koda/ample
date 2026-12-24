// The twin of src/Ample.Tracker/Contract/Rational.cs: a positive fraction in lowest terms, with both parts from 1 to 2^31 - 1.
export function rational(numerator, denominator) {
  if (!(numerator >= 1) || !(denominator >= 1)) throw new RangeError('Both parts of a fraction are 1 or more.');
  let a = numerator, b = denominator;
  while (b !== 0) [a, b] = [b, a % b];
  const n = numerator / a, d = denominator / a;
  if (n > 2147483647 || d > 2147483647) throw new RangeError('The parts of a fraction are at most 2^31 - 1.');
  return { numerator: n, denominator: d };
}

export const RationalK = Object.freeze({ One: Object.freeze({ numerator: 1, denominator: 1 }) });
