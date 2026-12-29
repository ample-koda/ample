// The filter wobble on the clock of a song with later tempos or meters (OD-11): the cutoff lifted by a tempo-synced oscillator whose cycle counts the quarter notes that went by
// (Effects.cs: QuartersAt(i) / BeatsPerBar x cycles), then the two one-pole stages of FilterSweep (16 bit, with 16 extra bits of state) or FilterSweepD (float, in doubles).
// Only the 1.x filter with a wobble: lowpass or highpass, no resonance, 12 dB slope, a fixed cutoff, no curve. Node-safe.
import { floatAll } from './float-all.mjs';
import { hundredths } from './fixed-math.mjs';
import { cutoffCoefficientCenti, highPairCenti, pairCenti, swungCenti } from './one-pole.mjs';
import { cos, pow } from './engine-math.mjs';
import { spanOf } from './render-clock.mjs';

const CYCLES = { '1/1': 1, '1/2': 2, '1/4': 4, '1/8': 8, '1/16': 16, '1/32': 32, '1/4t': 6, '1/8t': 12, '1/16t': 24 };
const FINE = 16;
const KNOWN = new Set(['enabled', 'type', 'cutoff', 'lfo_rate', 'lfo_depth', 'lfo_shape']);
const word = (value, fallback) => { const text = String(value ?? '').trim().replace(/^"|"$/g, '').trim(); return text === '' ? fallback : text; };

/** Whether the wobble of this filter plays on the clock: only the words above, a note value for lfo_rate and a depth above 0, no curve. */
export function filterOnClock(params) {
  for (const [name, value] of Object.entries(params ?? {})) if (!KNOWN.has(name) || typeof value !== 'string' || value.includes('(')) return false;
  if (!['lowpass', 'highpass'].includes(word(params?.type, 'lowpass'))) return false;
  if (!['sine', 'triangle', 'saw', 'square'].includes(word(params?.lfo_shape, 'sine'))) return false;
  return CYCLES[word(params?.lfo_rate, 'off')] > 0 && Math.max(0, Math.min(800, hundredths(word(params?.lfo_depth, '0'), 0))) > 0;
}

const ONE = 1 << FINE, rounded = (state) => Math.floor((state + ONE / 2) / ONE);

/** The filter applied to a sound that starts where the block does (bars: the bars of the block); null when it is not the plain wobble. */
export function applyFilterOnClock(audio, params, clock, bars, oneBar = null) {
  if (!filterOnClock(params)) return null;
  if (word(params.enabled, 'on') === 'off') return audio;
  const rate = audio.sampleRate, frames = audio.channels[0].length, float = floatAll(), high = word(params.type, 'lowpass') === 'highpass';
  // oneBar: { samplesPerBar, beats, firstBar }, the block of a song of one tempo: its cycle counts the bars, as the build does there (no clock)
  const beats = oneBar ? oneBar.beats : spanOf(clock, bars).beats, lfoCycles = CYCLES[word(params.lfo_rate, 'off')] * beats / 4,
    depth = Math.max(0, Math.min(800, hundredths(word(params.lfo_depth, '0'), 0))) / 100;
  const shape = word(params.lfo_shape, 'sine'), base = Math.max(2000, Math.min(2000000, hundredths(word(params.cutoff, '1000 Hz'), 100000)));
  // the coefficient of each frame (it only changes when the cutoff does)
  const coefficients = new Int32Array(frames);
  let last = -1, a = 0;
  for (let i = 0; i < frames; i++) {
    const cycle = (oneBar ? (((oneBar.firstBar - 1) * oneBar.samplesPerBar) + i) / oneBar.samplesPerBar * lfoCycles : clock.quartersAt(i) / beats * lfoCycles) % 1.0;
    const wave = shape === 'triangle' ? (cycle < 0.5 ? cycle * 2 : 2 - (cycle * 2)) : shape === 'saw' ? cycle : shape === 'square' ? (cycle < 0.5 ? 0 : 1) : 0.5 - (0.5 * cos(2 * Math.PI * cycle));
    const centi = swungCenti(base, pow(2, depth * wave));
    if (centi !== last) { last = centi; a = cutoffCoefficientCenti(high ? highPairCenti(centi) : pairCenti(centi, rate), rate); }
    coefficients[i] = a;
  }
  const channels = audio.channels.map((source) => {
    const out = new Float32Array(frames);
    if (float) {
      const x = Float64Array.from(source, (v) => v * 32768), stage = (input, step) => {
        const y = new Float64Array(frames);
        let first = 0, inPrev = 0;
        for (let i = 0; i < frames; i++) { const v = step(input[i], i, first, inPrev); first = v.state; inPrev = v.prev; y[i] = v.out; }
        return y;
      };
      let done;
      if (high) {
        const hp = (input) => {
          const y = new Float64Array(frames);
          let pi = 0, po = 0;
          for (let i = 0; i < frames; i++) {
            const b = 32768 - coefficients[i], g = (32768 + b) >> 1, o = ((g * (input[i] - pi)) + (b * po)) / 32768.0;
            pi = input[i]; po = o; y[i] = o;
          }
          return y;
        };
        done = hp(hp(x));
      } else {
        const lp = (input) => {
          const y = new Float64Array(frames);
          let state = 0;
          for (let i = 0; i < frames; i++) { state += (coefficients[i] / 32768.0) * (input[i] - state); y[i] = state; }
          return y;
        };
        done = lp(lp(x));
      }
      void stage;
      for (let i = 0; i < frames; i++) out[i] = Math.fround(done[i] / 32768);
      return out;
    }
    let first = 0, second = 0, inFirst = 0, inSecond = 0;
    const step = (x, a, prevIn, prevOut) => { const b = 32768 - a, g = (32768 + b) >> 1, y = Math.floor(((g * ((x - prevIn) * 65536)) + (b * prevOut)) / 32768); return y; };
    for (let i = 0; i < frames; i++) {
      const x = Math.round(source[i] * 32768), a2 = coefficients[i];
      let y;
      if (high) {
        const y1 = step(x, a2, inFirst, first); inFirst = x; first = y1;
        const stageOut = rounded(y1), y2 = step(stageOut, a2, inSecond, second); inSecond = stageOut; second = y2;
        y = rounded(y2);
      } else {
        first += Math.floor((a2 * ((x * 65536) - first)) / 32768);
        second += Math.floor((a2 * ((rounded(first) * 65536) - second)) / 32768);
        y = rounded(second);
      }
      out[i] = Math.max(-32768, Math.min(32767, y)) / 32768;
    }
    return out;
  });
  return { sampleRate: rate, channels };
}
