// Twin of src/Ample.Audio/Mutable/MutableResampler.cs: takes a module that runs at its own rate (Plaits 48 kHz) to the take's rate with a
// windowed sinc (Blackman, 32 taps, cutoff at 0.95 of the lower Nyquist) read from a table of 1024 phases, linear between phases. Doubles in the
// same order as the C# code and the deterministic sine and cosine, so the same bits.
import { sin, cos } from './deterministic-math.mjs';

export const HALF_WIDTH = 16;
export const PHASES = 1024;
const tablesByRates = new Map();

function table(sourceRate, rate) {
  const key = `${sourceRate}:${rate}`;
  const known = tablesByRates.get(key);
  if (known) return known;
  const cutoff = 0.95 * Math.min(1.0, rate / sourceRate), taps = 2 * HALF_WIDTH;
  const t = new Float64Array((PHASES + 1) * taps);
  for (let phase = 0; phase <= PHASES; phase++) {
    const fraction = phase / PHASES;
    let sum = 0;
    for (let i = 0; i < taps; i++) {
      const x = i - (HALF_WIDTH - 1) - fraction;
      const sinc = x === 0 ? 1.0 : sin(Math.PI * cutoff * x) / (Math.PI * cutoff * x);
      const w = (x + HALF_WIDTH) / (2.0 * HALF_WIDTH);
      const window = 0.42 - (0.5 * cos(2 * Math.PI * w)) + (0.08 * cos(4 * Math.PI * w));
      const tap = sinc * window;
      t[phase * taps + i] = tap;
      sum += tap;
    }
    for (let i = 0; i < taps; i++) t[phase * taps + i] /= sum;
  }
  tablesByRates.set(key, t);
  return t;
}

/** The number of source samples needed for `length` samples at `rate` (with the look-ahead). */
export const sourceLength = (length, sourceRate, rate) => Math.floor((length * sourceRate) / rate) + HALF_WIDTH + 2;

/** Fills `output` (at `rate`) from `input` at `sourceRate`; samples outside the input are 0. At the same rate the input is copied. */
export function resample(input, sourceRate, output, rate) {
  if (sourceRate === rate) {
    output.set(input.subarray(0, Math.min(input.length, output.length)));
    return;
  }
  const t = table(sourceRate, rate), taps = 2 * HALF_WIDTH;
  for (let n = 0; n < output.length; n++) {
    const position = n * sourceRate;
    const index = Math.floor(position / rate);
    const fraction = ((position % rate) / rate) * PHASES;
    const phase = Math.trunc(fraction), between = fraction - phase;
    const a = phase * taps, b = Math.min(phase + 1, PHASES) * taps;
    let sum = 0;
    for (let i = 0; i < taps; i++) {
      const at = index - HALF_WIDTH + 1 + i;
      if (at < 0 || at >= input.length) continue;
      sum += input[at] * (t[a + i] + ((t[b + i] - t[a + i]) * between));
    }
    output[n] = sum;
  }
}

/** The kernel table from `sourceRate` to `rate` (made once, shared), for sampleAt. */
export const tableOf = (sourceRate, rate) => table(sourceRate, rate);

/** The last input sample that output sample `n` reads (its last tap). */
export const lastTap = (n, sourceRate, rate) => Math.floor((n * sourceRate) / rate) + HALF_WIDTH;

/**
 * Output sample `n` of resample(), read from a ring of the input (the live twins; MutableResampler.SampleAt): the same taps and the same sum in the
 * same order, so the same bits. The ring holds input sample i at i & mask; samples at or past `inputLength` count as 0.
 */
export function sampleAt(t, ring, mask, inputLength, n, sourceRate, rate) {
  const taps = 2 * HALF_WIDTH;
  const position = n * sourceRate;
  const index = Math.floor(position / rate);
  const fraction = ((position % rate) / rate) * PHASES;
  const phase = Math.trunc(fraction), between = fraction - phase;
  const a = phase * taps, b = Math.min(phase + 1, PHASES) * taps;
  let sum = 0;
  for (let i = 0; i < taps; i++) {
    const at = index - HALF_WIDTH + 1 + i;
    if (at < 0 || at >= inputLength) continue;
    sum += ring[at & mask] * (t[a + i] + ((t[b + i] - t[a + i]) * between));
  }
  return Math.fround(sum);
}

/** The kernel of `resample` for a pair of rates (shared, made once). */
export const resampleTable = table;

/**
 * Output sample n of `resample`, for an input that is a ring read as it grows: the same sum in the same order. ring/mask hold the input by index & mask,
 * length is the length of the whole input. Allocation free.
 */
export function resampleOne(t, sourceRate, rate, n, ring, mask, length) {
  const taps = 2 * HALF_WIDTH, position = n * sourceRate;
  const index = Math.floor(position / rate);
  const fraction = ((position % rate) / rate) * PHASES;
  const phase = Math.trunc(fraction), between = fraction - phase;
  const a = phase * taps, b = Math.min(phase + 1, PHASES) * taps;
  let sum = 0;
  for (let i = 0; i < taps; i++) {
    const at = index - HALF_WIDTH + 1 + i;
    if (at < 0 || at >= length) continue;
    sum += ring[at & mask] * (t[a + i] + ((t[b + i] - t[a + i]) * between));
  }
  return Math.fround(sum);
}
