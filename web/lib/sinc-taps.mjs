// The taps of a Blackman-windowed sinc that takes sound from one rate to another: the twin of src/Ample.Audio/Engine/SincTaps.cs. With from / to reduced to down / up, output sample i sits at
// phase (i * down) mod up between two input samples, so the place of a sample is a whole number and nothing drifts in a long file. No DOM.
import { cos, sin } from './engine-math.mjs';

const commonOf = (a, b) => { while (b) [a, b] = [b, a % b]; return a; };

/** { up, down, reach, phase(p) } for `crossings` zero crossings on each side and a filter that is 6 dB down at `passband` of the half of the lower rate. */
export function sincTaps(from, to, crossings, passband) {
  const common = commonOf(from, to), up = to / common, down = from / common, cutoff = Math.min(1, to / from) * passband, reach = crossings / cutoff;
  const at = (t) => {
    const u = Math.PI * cutoff * t, w = Math.PI * t / reach, sinc = t === 0 ? 1 : sin(u) / u;
    const window = 0.42 + 0.5 * cos(w) + 0.08 * cos(2 * w);
    return cutoff * sinc * window;
  };
  return {
    up, down, reach,
    /** The input sample of the first tap (from the sample before the output sample), and the taps. */
    phase(p) {
      const fraction = p / up, low = Math.ceil(fraction - reach), high = Math.floor(fraction + reach), taps = new Float64Array(high - low + 1);
      for (let j = low; j <= high; j++) taps[j - low] = at(j - fraction);
      return { first: low, taps };
    },
  };
}
