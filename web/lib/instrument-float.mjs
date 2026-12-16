// The float output stage of the instruments whose core computes in float or double (twin of InstrumentFloat.cs).

/** One output sample as a float: (float)(x * gain / 32768.0). */
export const instrumentFloatSample = (x, gain) => Math.fround((x * gain) / 32768);

/** The audio output of an instrument as Float32Array channels; `right` may be null for the same as the left. */
export function instrumentFloatOut(left, right, gain) {
  const scale = (channel) => Float32Array.from(channel, (x) => instrumentFloatSample(x, gain));
  const l = scale(left);
  return [l, right ? scale(right) : l];
}

/** The synth 1.x output: the integer sum of the voices divided by 32768, without the clip to 16 bits. */
export const synthFloatSample = (sum) => Math.fround(sum / 32768);
