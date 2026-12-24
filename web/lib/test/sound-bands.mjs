// The energy of a sound that repeats, per band. Every line of the whole loop counts, so the place where a recording begins does not matter, and two rates give the same
// number for the same music. (Lines at a few frequencies in windows of a fixed number of frames do neither: the same take begun elsewhere then differs by up to 3.8 dB.)
import { PLATFORM } from '../sample-math.mjs';
import { fft } from '../voice-oscillators.mjs';

/** The level in dB from low to high Hz of one time round the loop: the DFT of its whole length, by the chirp of Bluestein. */
export function bandLevels(loop, rate, bands) {
  const n = loop.length;
  let size = 1;
  while (size < 2 * n) size *= 2;
  const a = new Float64Array(size), b = new Float64Array(size), c = new Float64Array(size), d = new Float64Array(size);
  for (let i = 0; i < n; i++) {
    const turn = Math.PI * ((i * i) % (2 * n)) / n;
    c[i] = Math.cos(turn);
    d[i] = Math.sin(turn);
    a[i] = loop[i] * c[i];
    b[i] = -loop[i] * d[i];
    if (i > 0) { c[size - i] = c[i]; d[size - i] = d[i]; }
  }
  fft(a, b, false, PLATFORM);
  fft(c, d, false, PLATFORM);
  for (let i = 0; i < size; i++) [a[i], b[i]] = [a[i] * c[i] - b[i] * d[i], a[i] * d[i] + b[i] * c[i]];
  fft(a, b, true, PLATFORM);
  return bands.map(([low, high]) => {
    let sum = 0;
    for (let k = Math.ceil(low * n / rate); k < high * n / rate; k++) sum += a[k] * a[k] + b[k] * b[k];
    return 10 * Math.log10(Math.max(1e-12, 2 * sum / n / n));
  });
}
