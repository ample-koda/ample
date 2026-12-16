// The tuning measurement of the pitched blocks: the fundamental of the steady part of a note by YIN (difference function, cumulative mean
// normalisation, absolute threshold, parabolic interpolation) over frames, in cents against equal temperament A = 440 Hz. The same algorithm as
// tests/Ample.Engine.Tests/PitchMeter.cs; the search covers 1/3 to 6 times the expected frequency, so a lock on a harmonic shows as hundreds of cents.
const THRESHOLD = 0.15;

export const hzOf = (pitch) => 440 * 2 ** ((pitch - 69) / 12);
export const centsOf = (hz, expected) => 1200 * Math.log2(hz / expected);

function yin(x, at, window, tauMin, tauMax, rate) {
  const cmnd = new Float64Array(tauMax + 1);
  let running = 0;
  cmnd[0] = 1;
  for (let tau = 1; tau <= tauMax; tau++) {
    let d = 0;
    for (let j = 0; j < window; j++) { const diff = x[at + j] - x[at + j + tau]; d += diff * diff; }
    running += d;
    cmnd[tau] = running > 0 ? (d * tau) / running : 1;
  }
  let best = -1;
  for (let tau = tauMin; tau < tauMax; tau++) {
    if (cmnd[tau] >= THRESHOLD) continue;
    while (tau + 1 < tauMax && cmnd[tau + 1] < cmnd[tau]) tau++;
    best = tau;
    break;
  }
  if (best < 0) { best = tauMin; for (let tau = tauMin; tau < tauMax; tau++) if (cmnd[tau] < cmnd[best]) best = tau; }
  let refined = best;
  if (best > 1 && best < tauMax) {
    const a = cmnd[best - 1], b = cmnd[best], c = cmnd[best + 1], denominator = a - 2 * b + c;
    if (Math.abs(denominator) > 1e-12) refined = best + (0.5 * (a - c)) / denominator;
  }
  return { hz: rate / refined, clarity: Math.min(1, Math.max(0, 1 - cmnd[best])) };
}

const median = (values) => {
  const s = [...values].sort((a, b) => a - b);
  return s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2;
};

function fft(re, im) {
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) { [re[i], re[j]] = [re[j], re[i]]; [im[i], im[j]] = [im[j], im[i]]; }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const angle = (-2 * Math.PI) / len, wr = Math.cos(angle), wi = Math.sin(angle);
    for (let i = 0; i < n; i += len) {
      let cr = 1, ci = 0;
      for (let j = 0; j < len / 2; j++) {
        const u = i + j, v = i + j + len / 2, xr = re[v] * cr - im[v] * ci, xi = re[v] * ci + im[v] * cr;
        re[v] = re[u] - xr; im[v] = im[u] - xi; re[u] += xr; im[u] += xi;
        [cr, ci] = [cr * wr - ci * wi, cr * wi + ci * wr];
      }
    }
  }
}

/**
 * The fallback for a tone with no clear period (breath, reverb, inharmonic bells): the strongest harmonic comb (sum of the log magnitudes at 1 to 4 times a
 * frequency) of the Hann-windowed spectrum of the whole part, between 1/3 and 6 times the expected frequency, refined by a parabola. It counts only when that
 * peak stands 8 times over the median of the band (noise reaches about 3.5). The spread is NaN: there are no frames.
 */
function spectral(samples, rate, start, end, expectedHz, clarity) {
  const count = end - start, none = { cents: NaN, spread: 0, clarity, pitched: false };
  if (count < rate / 4) return none;
  let size = 1;
  while (size < count * 2) size <<= 1;
  const re = new Float64Array(size), im = new Float64Array(size);
  for (let i = 0; i < count; i++) re[i] = samples[start + i] * (0.5 - 0.5 * Math.cos((2 * Math.PI * (i + 0.5)) / count));
  fft(re, im);
  const mag = new Float64Array(size / 2);
  for (let k = 0; k < mag.length; k++) mag[k] = Math.hypot(re[k], im[k]);
  const binHz = rate / size, lo = Math.max(2, Math.floor(expectedHz / 3 / binHz)), hi = Math.min(mag.length / 4 - 1, Math.floor((expectedHz * 6) / binHz));
  let best = lo, bestScore = -Infinity;
  for (let k = lo; k <= hi; k++) {
    let score = 0;
    for (let h = 1; h <= 4; h++) score += Math.log(mag[k * h] + 1e-9);
    if (score > bestScore) { bestScore = score; best = k; }
  }
  const band = Array.from(mag.subarray(lo, hi + 1)).sort((x, y) => x - y);
  if (mag[best] / Math.max(band[band.length >> 1], 1e-12) < 8) return none;
  const a = Math.log(mag[best - 1] + 1e-9), b = Math.log(mag[best] + 1e-9), c = Math.log(mag[best + 1] + 1e-9), denominator = a - 2 * b + c;
  const refined = best + (Math.abs(denominator) > 1e-12 ? (0.5 * (a - c)) / denominator : 0);
  return { cents: centsOf(refined * binHz, expectedHz), spread: NaN, clarity, pitched: true };
}

/** { cents, spread, clarity, pitched } of the samples between two times against the expected frequency; cents is NaN when there is no pitch. */
export function measure(samples, rate, fromSeconds, toSeconds, expectedHz) {
  const period = Math.round(rate / expectedHz), tauMin = Math.max(2, Math.floor(period / 6)), tauMax = period * 3;
  const window = Math.min(4096, Math.max(1024, period * 4)), hop = Math.max(window >> 1, 512);
  const start = Math.floor(fromSeconds * rate), end = Math.min(samples.length, Math.floor(toSeconds * rate));
  const cents = [], clarity = [];
  for (let at = start; at + window + tauMax < end; at += hop) {
    const r = yin(samples, at, window, tauMin, tauMax, rate);
    clarity.push(r.clarity);
    if (r.clarity >= 0.6) cents.push(centsOf(r.hz, expectedHz));
  }
  if (clarity.length === 0) return { cents: NaN, spread: 0, clarity: 0, pitched: false };
  const c = median(clarity);
  if (cents.length * 2 < clarity.length) return spectral(samples, rate, start, end, expectedHz, c);
  return { cents: median(cents), spread: Math.max(...cents) - Math.min(...cents), clarity: c, pitched: true };
}
