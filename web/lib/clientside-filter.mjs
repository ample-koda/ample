import { unitNumber } from './unit-values.mjs';
import { pause } from './yield-slice.mjs';
import { barBeats } from './meter.mjs';
import { cutoffAlpha, cutoffCoefficientCenti, pairCenti, highPairCenti, swungCenti } from './one-pole.mjs';
import { floatAll } from './float-all.mjs';
import { applyFilterOnClock, filterOnClock } from './filter-on-clock.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { curveAt } from './clientside-control-curves.mjs';
import { createFilter } from './voice-filters.mjs';
import { curvePerSample, curveValueAt } from './curve-reader.mjs';
import { cos, pow, tan } from './engine-math.mjs';   // EngineMath of the build in every song version (the filter has no math word)

/** How many samples share one drive, gain and vowel when they follow curves in the filter 2.0 (twin of AudioEffects.FilterCurveBlock). */
export const FILTER_CURVE_BLOCK = 32;
const number = (value, fallback, min, max) => {
  const parsed = unitNumber(value, 'Hz', Number.NaN);
  return Math.max(min, Math.min(max, Number.isFinite(parsed) ? parsed : fallback));
};
const cyclesPerBar = { '1/1': 1, '1/2': 2, '1/4': 4, '1/8': 8, '1/16': 16, '1/32': 32, '1/4t': 6, '1/8t': 12, '1/16t': 24 };

/** Applies AMPLE's two-stage low/high-pass filter and bar-aligned cutoff LFO with floating-point state. */
export async function filterAudio(audio, params, tempo, firstBar, signal) {
  if (params.enabled === 'off') return audio;
  const rate = audio.sampleRate, base = number(params.cutoff, 1000, 20, 20000), depth = number(params.lfo_depth, 0, 0, 8);
  // the note value is a part of a whole note in any meter (filter 5): the number per bar is that times the beats of a bar over four
  const cycles = (cyclesPerBar[params.lfo_rate] || 0) * barBeats() / 4, barsamples = Math.floor((barBeats() * 60) * rate / (Number(tempo) || 120)), origin = (Math.max(1, firstBar) - 1) * barsamples;
  const shape = params.lfo_shape || 'sine';
  // the plain wobble of a 16-bit take (1.x filter: lowpass or highpass, a fixed cutoff, a note value for the rate): the integer sweep of the build, which the float code below is -63 dB off
  // (2026-12-23); the float take (ample 3) was exact and keeps its code
  if (!floatAll() && filterOnClock(params)) return applyFilterOnClock(audio, params, null, 0, { samplesPerBar: barsamples, beats: barBeats(), firstBar: Math.max(1, firstBar) });
  // an automated cutoff or resonance (auto/lfo/env, or the points of a control): one value per sample, joined by straight lines as the server (Automation.CurveAt)
  const perSample = (value, lo, hi) => {
    const points = panPoints(value, barsamples, rate, true);
    return points ? curveAt(points, Math.max(1, firstBar), barsamples, audio.channels[0]?.length || 0, (v) => Math.max(lo, Math.min(hi, v))) : null;
  };
  const cutoffs = perSample(params.cutoff, 20, 20000), resonances = perSample(params.resonance, 0, 100);
  // curves step 5: the depth of the wobble, and the drive, gain and vowel of the filter 2.0, follow curves (read as the server's CurveReader)
  const length = audio.channels[0]?.length || 0, curve = (name, lo, hi) => curvePerSample(params[name], barsamples, rate, Math.max(1, firstBar), length, lo, hi);
  const depths = curve('lfo_depth', 0, 8), drives = curve('drive', 0, 100), gains = curve('gain', -24, 24), vowels = curve('vowel', 0, 4);
  if (!['sine', 'triangle', 'saw', 'square'].includes(shape)) throw new Error(`Unsupported filter LFO shape “${shape}”.`);
  const type = params.type || 'lowpass', highpass = type === 'highpass', kind = ['bandpass', 'notch'].includes(type) ? type : '';
  const passes = { 24: 2, 36: 3, 48: 4 }[String(params.slope ?? '12').trim()] || 1, channels = [];
  const automatedResonance = Array.isArray(params.resonance) || /^\s*(auto|lfo|env)\(/.test(String(params.resonance ?? ''));
  const resonance = automatedResonance ? 0 : number(String(params.resonance ?? '').replace('%', ''), 0, 0, 100), q = pow(10, resonance * 0.18 / 20);
  let k = 1 / q;
  // the cutoff of a sample: the written or automated cutoff, lifted by the LFO (the same law for 1.x and 2.0)
  const cutoffAt = (i) => {
    if (!(cycles > 0 && (depth > 0 || depths))) return cutoffs ? cutoffs[i] : base;
    const phase = (((origin + i) / barsamples * cycles) % 1 + 1) % 1;
    const wave = shape === 'triangle' ? phase < 0.5 ? phase * 2 : 2 - phase * 2
      : shape === 'saw' ? phase : shape === 'square' ? phase < 0.5 ? 0 : 1 : 0.5 - 0.5 * cos(2 * Math.PI * phase);
    return Math.max(20, Math.min(20000, (cutoffs ? cutoffs[i] : base) * pow(2, curveValueAt(depths, i, depth) * wave)));
  };
  // float mode (ample 3): the cutoff in hundredths of a hertz as the build reads it, then the Q15 coefficients / 32768 as FilterSweepD and ResonantFilter.ProcessD
  const fl = floatAll(), centiAt = (i) => {
    const centi = Math.max(2000, Math.min(2000000, Math.round((cutoffs ? cutoffs[i] : base) * 100)));
    if (!(cycles > 0 && (depth > 0 || depths))) return centi;
    const phase = (((origin + i) / barsamples * cycles) % 1 + 1) % 1;
    const wave = shape === 'triangle' ? phase < 0.5 ? phase * 2 : 2 - phase * 2
      : shape === 'saw' ? phase : shape === 'square' ? phase < 0.5 ? 0 : 1 : 0.5 - 0.5 * cos(2 * Math.PI * phase);
    return swungCenti(centi, pow(2, curveValueAt(depths, i, depth) * wave));
  };
  const model = String(params.model ?? '').trim();
  if (model) {
    // the filter 2.0 (ID03): the filters of the voice engine (web/lib/voice-filters.mjs), as Effects.FilterTwo on the server
    const spec = {
      type, model, slope: Number.parseInt(String(params.slope ?? '12'), 10) || 12, resonance,
      drive: number(String(params.drive ?? '').replace('%', ''), 0, 0, 100), gainDb: number(params.gain, 0, -24, 24), vowel: number(params.vowel, 0, 0, 4),
    };
    for (const source of audio.channels) {
      const filter = createFilter(spec, rate), output = new Float32Array(source.length);
      for (let start = 0; start < source.length; start += 65536) {
        signal?.throwIfAborted();
        const end = Math.min(source.length, start + 65536);
        for (let i = start; i < end; i++) {
          if ((drives || gains || vowels) && i % FILTER_CURVE_BLOCK === 0) filter.set(curveValueAt(drives, i, spec.drive), curveValueAt(gains, i, spec.gainDb), curveValueAt(vowels, i, spec.vowel));
          output[i] = filter.process(source[i], cutoffAt(i), resonances ? resonances[i] : resonance);
        }
        await pause();
      }
      channels.push(output);
    }
    return { sampleRate: rate, channels };
  }
  for (const source of audio.channels) {
    let input = source;
    for (let pass = 0; pass < passes; pass++) {
    const src = input, output = new (fl ? Float64Array : Float32Array)(source.length); let first = 0, second = 0, inFirst = 0, inSecond = 0, ic1 = 0, ic2 = 0;
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(source.length, start + 65536);
      for (let i = start; i < end; i++) {
        const centi = fl ? centiAt(i) : 0, cutoff = fl ? centi / 100 : cutoffAt(i);
        if (resonances) k = 1 / pow(10, (fl ? Math.round(resonances[i] * 100) / 100 : resonances[i]) * 0.18 / 20);
        if (resonance > 0 || resonances || kind || passes > 1) {
          // two-pole state-variable filter, the same as the server (resonance 0 keeps the two one-pole stages)
          const g = tan(Math.PI * Math.min(cutoff, rate * 0.45) / rate), a1 = 1 / (1 + g * (g + k)), a2 = g * a1, a3 = g * a2;
          const v3 = src[i] - ic2, v1 = a1 * ic1 + a2 * v3, v2 = ic2 + a2 * ic1 + a3 * v3;
          ic1 = 2 * v1 - ic1; ic2 = 2 * v2 - ic2;
          output[i] = kind === 'bandpass' ? k * v1 : kind === 'notch' ? src[i] - k * v1 : highpass ? src[i] - k * v1 - v2 : v2;
          continue;
        }
        // as on the server (filter version 4): the pair is -3 dB at the cutoff; a low pass is two stages at 1.554 times it, a high pass two one-pole high passes at 0.644 times
        if (fl) {
          // the build's Q15 coefficients, the sums as FilterSweepD (nothing rounded)
          if (highpass) {
            const b = 32768 - cutoffCoefficientCenti(highPairCenti(centi), rate), g = (32768 + b) >> 1;
            const stage = (g * (src[i] - inFirst) + b * first) / 32768; inFirst = src[i]; first = stage;
            const out = (g * (stage - inSecond) + b * second) / 32768; inSecond = stage; second = out;
            output[i] = out;
          } else {
            const coefficient = cutoffCoefficientCenti(pairCenti(centi, rate), rate) / 32768;
            first += coefficient * (src[i] - first);
            second += coefficient * (first - second);
            output[i] = second;
          }
        } else if (highpass) {
          // two one-pole high passes, y = (1 + b) / 2 * (x - x1) + b * y1 with b = 1 - a: exactly 1 at the top, -3 dB together at the cutoff (as the server)
          const b = 1 - cutoffAlpha(Math.max(1, Math.trunc(cutoff * 644 / 1000)), rate), g = (1 + b) / 2;
          const stage = g * (src[i] - inFirst) + b * first; inFirst = src[i]; first = stage;
          const out = g * (stage - inSecond) + b * second; inSecond = stage; second = out;
          output[i] = out;
        } else {
          const coefficient = cutoffAlpha(Math.min(rate / 2 - 1, Math.trunc(cutoff * 1554 / 1000)), rate);
          first += coefficient * (src[i] - first);
          second += coefficient * (first - second);
          output[i] = second;
        }
      }
      await pause();
    }
    input = output;
    }
    channels.push(fl ? Float32Array.from(input) : input);
  }
  return { sampleRate: rate, channels };
}
