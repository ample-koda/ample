import { pause } from './yield-slice.mjs';
import { cutoffAlpha } from './one-pole.mjs';
import { serverDb } from './server-int.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { eqWithSections } from './clientside-eq-two.mjs';
import { exp10 } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)

/** The parameters of the eq that may be curves (curves step 5, twin of AudioEffects.EqCurves). */
export const EQ_CURVES = ['low', 'mid', 'high', 'low_hz', 'high_hz'];
/** How many samples share one pair of corners on the curve path (twin of AudioEffects.EqCurveBlock). */
export const EQ_CURVE_BLOCK = 32;
const isCurve = (text) => /^\s*"?\s*(auto|lfo|env)\(/.test(String(text ?? ''));

/**
 * Splits the signal into AMPLE's two low-pass-derived bands and applies float dB gains. A gain or a corner written as a curve (auto, lfo, env) follows it when
 * `timing` ({ tempo, beatsPerBar, firstBar }) is given: the gains every sample, the corners every EQ_CURVE_BLOCK samples (as the server's EqCurved).
 */
export async function eqAudio(audio, params, signal, timing = null, options = {}) {
  if (params.enabled === 'off') return audio;
  if (params.$sections !== undefined || options.sections) return eqWithSections(audio, params, signal, timing, options);
  const rate = audio.sampleRate;
  // the bands keep their decimals, as on the server
  const band = (value) => exp10(Math.max(-12, Math.min(12, serverDb(value, 0))) / 20);
  const corner = (text, fallback, min, max) => Math.max(min, Math.min(max, serverDb(text, fallback)));   // decimals kept, as the server does
  if (timing && EQ_CURVES.some((name) => isCurve(params[name]))) return eqCurved(audio, params, signal, timing);
  const lowGain = band(params.low), midGain = band(params.mid), highGain = band(params.high);
  // corners written the wrong way round are put in order, as the server does (eq 3)
  const [lowHz, highHz] = [corner(params.low_hz, 250, 40, 2000), corner(params.high_hz, 3000, 1000, 12000)].sort((x, y) => x - y);
  const coeff = (hz) => cutoffAlpha(hz, rate);   // the -3 dB point where it is asked, as on the server (eq version 2)
  const lowAlpha = coeff(lowHz), highAlpha = coeff(highHz), channels = [];
  for (const source of audio.channels) {
    const output = new Float32Array(source.length); let low = 0, highEdge = 0;
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(source.length, start + 65536);
      for (let i = start; i < end; i++) {
        low += lowAlpha * (source[i] - low);
        highEdge += highAlpha * (source[i] - highEdge);
        output[i] = low * lowGain + (highEdge - low) * midGain + (source[i] - highEdge) * highGain;
      }
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: rate, channels };
}

// the curve path (twin of AudioEffects.EqCurved): a curve per parameter, read in hundredths as the server reads it
async function eqCurved(audio, params, signal, timing) {
  const rate = audio.sampleRate, length = audio.channels[0]?.length ?? 0;
  const samplesPerBar = Math.round(rate * 60 / (Number(timing.tempo) || 120) * (Number(timing.beatsPerBar) || 4));
  const firstBar = Number(timing.firstBar) || 1;
  const curveOf = (name, min, max) => curvePerSample(params[name], samplesPerBar, rate, firstBar, length, min, max);
  const curves = { low: curveOf('low', -12, 12), mid: curveOf('mid', -12, 12), high: curveOf('high', -12, 12), lowHz: curveOf('low_hz', 40, 2000), highHz: curveOf('high_hz', 1000, 12000) };
  const fixed = {
    low: Math.max(-12, Math.min(12, serverDb(params.low, 0))), mid: Math.max(-12, Math.min(12, serverDb(params.mid, 0))), high: Math.max(-12, Math.min(12, serverDb(params.high, 0))),
    lowHz: serverDb(params.low_hz, 250), highHz: serverDb(params.high_hz, 3000),
  };
  const at = (curve, i, value) => (curve ? curve[Math.min(i, curve.length - 1)] : value);
  const gain = (db) => exp10(Math.max(-12, Math.min(12, db)) / 20);
  const channels = [];
  for (const source of audio.channels) {
    const output = new Float32Array(source.length);
    let low = 0, highEdge = 0, lowAlpha = 0, highAlpha = 0;
    for (let start = 0; start < source.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(source.length, start + 65536);
      for (let i = start; i < end; i++) {
        if (i % EQ_CURVE_BLOCK === 0) {
          const corners = [Math.max(40, Math.min(2000, at(curves.lowHz, i, fixed.lowHz))), Math.max(1000, Math.min(12000, at(curves.highHz, i, fixed.highHz)))].sort((x, y) => x - y);
          lowAlpha = cutoffAlpha(corners[0], rate);
          highAlpha = cutoffAlpha(corners[1], rate);
        }
        low += lowAlpha * (source[i] - low);
        highEdge += highAlpha * (source[i] - highEdge);
        const g = (curve, value) => gain(at(curve, i, value));
        output[i] = low * g(curves.low, fixed.low) + (highEdge - low) * g(curves.mid, fixed.mid) + (source[i] - highEdge) * g(curves.high, fixed.high);
      }
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: rate, channels };
}
