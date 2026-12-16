// The fixed speed of a stretch block in the browser (overlapping grains, whole numbers as the engine): shared by the preview worker and the
// conformance render. Node-safe.

import { floatAll } from './float-all.mjs';

/** One channel (16-bit values) at a speed in percent (25..400): float samples of the same length. Float mode (ample 3): float input, hundredths of a percent, nothing rounded. */
export function stretchChannel(input, speed, rate) {
  if (floatAll()) {
    const clamped = Math.max(2500, Math.min(40000, Math.round(speed * 100)));
    if (clamped === 10000) return Float32Array.from(input);
    const x = Float64Array.from(input, (v) => v * 32768);
    const grain = Math.max(64, Math.trunc(rate / 20)), hop = Math.trunc(grain / 2), hopIn = Math.trunc(hop * Math.trunc(clamped * 65536 / 10000) / 65536);
    const window = new Int32Array(grain), output = new Float64Array(x.length);
    for (let i = 0; i < grain; i++) window[i] = Math.trunc(32768 * Math.min(i, grain - i) * 2 / grain);
    for (let count = 0, out = 0; out < output.length; count++, out += hop) {
      const source = count * hopIn;
      if (source >= x.length) break;
      for (let i = 0; i < grain && out + i < output.length; i++) if (source + i < x.length) output[out + i] += x[source + i] * window[i] / 32768;
    }
    return Float32Array.from(output, (v) => v / 32768);
  }
  const percent = Math.max(25, Math.min(400, Math.round(speed)));
  if (percent === 100) return Float32Array.from(input, (sample) => sample / 32768);
  const grain = Math.max(64, Math.trunc(rate / 20)), hop = Math.trunc(grain / 2), speedQ16 = Math.trunc(percent * 65536 / 100);
  const hopIn = Math.trunc(hop * speedQ16 / 65536), window = new Int32Array(grain), output = new Int32Array(input.length);
  for (let i = 0; i < grain; i++) window[i] = Math.trunc(32768 * Math.min(i, grain - i) * 2 / grain);
  for (let count = 0, out = 0; out < output.length; count++, out += hop) {
    const source = count * hopIn;
    if (source >= input.length) break;
    for (let i = 0; i < grain && out + i < output.length; i++) if (source + i < input.length) output[out + i] += (input[source + i] * window[i]) >> 15;
  }
  return Float32Array.from(output, (sample) => Math.max(-32768, Math.min(32767, sample)) / 32768);
}
