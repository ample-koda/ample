// The float end of the instruments that sum whole numbers at the 16-bit scale (twin of InstrumentOut.cs): in ample 3 the sum is written as float samples,
// the sum divided by 32768, with no limiter, no clip and no rounding to 16 bits.

/** One float sample of a sum at the 16-bit scale: (float)(sum * gain / 32768 / 32768) with a Q15 gain, else (float)(sum / 32768). InstrumentOut.Gained. */
export const instrumentSum = (sum, gain = 0) => (gain ? Math.fround(sum * gain / 32768 / 32768) : Math.fround(sum / 32768));

/** A sum as a Float32Array (InstrumentOut.ToFloat): `sums` may be longer than `length`. */
export function sumsToFloat(sums, length = sums.length, gain = 0) {
  const out = new Float32Array(length);
  for (let i = 0; i < length; i++) out[i] = instrumentSum(sums[i], gain);
  return out;
}

/** A sum of doubles at the 16-bit scale as floats (InstrumentOut.ToFloat(double[])): (float)(sum / 32768). */
export function doublesToFloat(sums, length = sums.length) {
  const out = new Float32Array(length);
  for (let i = 0; i < length; i++) out[i] = Math.fround(sums[i] / 32768);
  return out;
}
