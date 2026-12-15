// The true-peak level of a sound (twin of TruePeak.Levels): the highest value between the samples, found with a windowed-sinc interpolator of 16 taps on a copy
// played 2, 4 or 8 times as fast. One function for every block that needs it (the limiter 2.0 now). Deterministic.
import { cos, sin } from './engine-math.mjs';   // EngineMath of the build (TruePeak.cs) in every song version
const TAPS = 16, BEFORE = 7;

function kernels(factor) {
  const result = new Array(factor);
  for (let p = 1; p < factor; p++) {
    const h = new Float64Array(TAPS), offset = p / factor;
    let total = 0;
    for (let m = 0; m < TAPS; m++) {
      const t = (m - BEFORE) - offset;
      const sinc = Math.abs(t) < 1e-12 ? 1 : sin(Math.PI * t) / (Math.PI * t);
      const window = Math.abs(t) >= 8 ? 0 : 0.5 + 0.5 * cos(Math.PI * t / 8);
      h[m] = sinc * window; total += h[m];
    }
    for (let m = 0; m < TAPS; m++) h[m] /= total;
    result[p] = h;
  }
  return result;
}

/** For every sample the largest absolute value of the sample and of the interpolated points in the half sample before and after it. factor is 2, 4 or 8. */
export function truePeakLevels(x, factor) {
  if (![2, 4, 8].includes(factor)) throw new RangeError('the factor is 2, 4 or 8');
  const length = x.length, level = new Float64Array(length), h = kernels(factor);
  for (let i = 0; i < length; i++) level[i] = Math.abs(x[i]);
  for (let i = 0; i + 1 < length; i++) {
    for (let p = 1; p < factor; p++) {
      const k = h[p];
      let sum = 0;
      for (let m = 0; m < TAPS; m++) { const at = i - BEFORE + m; if (at >= 0 && at < length) sum += x[at] * k[m]; }
      const v = Math.abs(sum);
      if (v > level[i]) level[i] = v;
      if (v > level[i + 1]) level[i + 1] = v;
    }
  }
  return level;
}
