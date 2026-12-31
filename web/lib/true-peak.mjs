// The true-peak level of a sound (twin of TruePeak.Levels): the highest value between the samples, found with a windowed-sinc interpolator of 32 taps (16 for
// the legacy word of a limiter) on a copy played 2, 4 or 8 times as fast. One function for every block that needs it: the limiter 2.0 and the master. Deterministic.
import { cos, sin } from './engine-math.mjs';   // EngineMath of the build (TruePeak.cs) in every song version
/** The length of the filter in ample 3 (true-peak-filter ample-legacy-v0.3.2), and from ample 4 on and in the master. */
export const SHORT_TAPS = 16, LONG_TAPS = 32;

function kernels(factor, taps) {
  const half = taps / 2, before = half - 1;
  const result = new Array(factor);
  for (let p = 1; p < factor; p++) {
    const h = new Float64Array(taps), offset = p / factor;
    let total = 0;
    for (let m = 0; m < taps; m++) {
      const t = (m - before) - offset;
      const sinc = Math.abs(t) < 1e-12 ? 1 : sin(Math.PI * t) / (Math.PI * t);
      const window = Math.abs(t) >= half ? 0 : 0.5 + 0.5 * cos(Math.PI * t / half);
      h[m] = sinc * window; total += h[m];
    }
    for (let m = 0; m < taps; m++) h[m] /= total;
    result[p] = h;
  }
  return result;
}

/** For every sample the largest absolute value of the sample and of the interpolated points in the half sample before and after it. factor is 2, 4 or 8. */
export function truePeakLevels(x, factor, taps = LONG_TAPS) {
  if (![2, 4, 8].includes(factor)) throw new RangeError('the factor is 2, 4 or 8');
  const length = x.length, level = new Float64Array(length), h = kernels(factor, taps), before = taps / 2 - 1;
  for (let i = 0; i < length; i++) level[i] = Math.abs(x[i]);
  for (let i = 0; i + 1 < length; i++) {
    for (let p = 1; p < factor; p++) {
      const k = h[p];
      let sum = 0;
      for (let m = 0; m < taps; m++) { const at = i - before + m; if (at >= 0 && at < length) sum += x[at] * k[m]; }
      const v = Math.abs(sum);
      if (v > level[i]) level[i] = v;
      if (v > level[i + 1]) level[i + 1] = v;
    }
  }
  return level;
}

/**
 * The true peak of every frame of a take and of `after` frames of silence behind it, the louder channel of each (twin of FloatMaster.TruePeaks): what the ceiling of a master with
 * true-peak on is held against.
 */
export function truePeaksOfFrames(channels, after) {
  const length = channels[0].length, total = length + after, result = new Float64Array(total);
  for (const channel of channels) {
    const padded = new Float64Array(total + LONG_TAPS / 2);
    padded.set(channel);
    const level = truePeakLevels(padded, 4);
    for (let i = 0; i < total; i++) if (level[i] > result[i]) result[i] = level[i];
  }
  return result;
}
