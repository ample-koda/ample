import { pause } from './yield-slice.mjs';
import { floatAll } from './float-all.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { peqWithSections } from './clientside-peq-two.mjs';
import { cos, pow, sin } from './engine-math.mjs';   // EngineMath of the build (ExtraPeq.cs) in every song version (no math word)
const number = (value, fallback, min, max) => {
  const parsed = Number.parseFloat(String(value ?? '').replace(/dBFS|dB|Hz/gi, '').trim());
  return Math.max(min, Math.min(max, Number.isFinite(parsed) ? parsed : fallback));
};

/** The normalised biquad of one band (RBJ cookbook), the twin of PeqRenderer.Coefficients in Ample.Core. */
export function peqCoefficients(type, hz, gainDb, q, rate) {
  const w0 = 2 * Math.PI * Math.max(20, Math.min(rate * 0.45, hz)) / rate, cw = cos(w0), sw = sin(w0), alpha = sw / (2 * Math.max(0.1, q)), a = pow(10, gainDb / 40);
  let b0, b1, b2, a0, a1, a2;
  if (type === 'lowcut') { b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = b0; a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha; }
  else if (type === 'highcut') { b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = b0; a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha; }
  else if (type === 'notch') { b0 = 1; b1 = -2 * cw; b2 = 1; a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha; }
  else if (type === 'lowshelf' || type === 'highshelf') {
    const beta = 2 * Math.sqrt(a) * alpha;
    if (type === 'lowshelf') { b0 = a * ((a + 1) - (a - 1) * cw + beta); b1 = 2 * a * ((a - 1) - (a + 1) * cw); b2 = a * ((a + 1) - (a - 1) * cw - beta); a0 = (a + 1) + (a - 1) * cw + beta; a1 = -2 * ((a - 1) + (a + 1) * cw); a2 = (a + 1) + (a - 1) * cw - beta; }
    else { b0 = a * ((a + 1) + (a - 1) * cw + beta); b1 = -2 * a * ((a - 1) + (a + 1) * cw); b2 = a * ((a + 1) + (a - 1) * cw - beta); a0 = (a + 1) - (a - 1) * cw + beta; a1 = 2 * ((a - 1) - (a + 1) * cw); a2 = (a + 1) - (a - 1) * cw - beta; }
  } else { b0 = 1 + alpha * a; b1 = -2 * cw; b2 = 1 - alpha * a; a0 = 1 + alpha / a; a1 = -2 * cw; a2 = 1 - alpha / a; }
  return [b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0];
}

/** The six bands in order (null for one that does nothing: a band switched off, or any type but notch, lowcut and highcut at a gain of 0 dB). */
export function peqBandList(params, rate) {
  const defaults = [80, 250, 800, 2500, 6000, 12000];
  return Array.from({ length: 6 }, (_, index) => {
    const n = index + 1;
    if (String(params[`band${n}_enabled`] ?? 'on').trim() === 'off') return null;
    const type = params[`band${n}_type`] || (n === 1 ? 'lowshelf' : n === 6 ? 'highshelf' : 'peak'), gain = number(params[`band${n}_gain`], 0, -24, 24);
    if (!['notch', 'lowcut', 'highcut'].includes(type) && gain === 0) return null;
    return peqCoefficients(type, number(params[`band${n}_hz`], defaults[index], 20, 20000), gain, number(params[`band${n}_q`], 1, 0.1, 18), rate);
  });
}

/** The bands that change the sound, in order. */
export const activePeqBands = (params, rate) => peqBandList(params, rate).filter(Boolean);

/** How many samples share one set of coefficients when a frequency or a gain follows a curve (twin of PeqRenderer.CurveBlock). */
export const PEQ_CURVE_BLOCK = 32;
const isCurve = (text) => /^\s*"?\s*(auto|lfo|env)\(/.test(String(text ?? ''));

// the curve path (twin of PeqRenderer.RunCurved): every band's coefficients again every PEQ_CURVE_BLOCK samples, the state of each biquad kept
async function peqCurved(audio, params, signal, timing) {
  const rate = audio.sampleRate, length = audio.channels[0]?.length ?? 0, defaults = [80, 250, 800, 2500, 6000, 12000];
  const samplesPerBar = Math.round(rate * 60 / (Number(timing.tempo) || 120) * (Number(timing.beatsPerBar) || 4)), firstBar = Number(timing.firstBar) || 1;
  const bands = [];
  for (let n = 1; n <= 6; n++) {
    if (String(params[`band${n}_enabled`] ?? 'on').trim() === 'off') continue;
    const type = params[`band${n}_type`] || (n === 1 ? 'lowshelf' : n === 6 ? 'highshelf' : 'peak');
    const hz = curvePerSample(params[`band${n}_hz`], samplesPerBar, rate, firstBar, length, 20, 20000);
    const gain = curvePerSample(params[`band${n}_gain`], samplesPerBar, rate, firstBar, length, -24, 24);
    const fixedGain = number(params[`band${n}_gain`], 0, -24, 24);
    if (!['notch', 'lowcut', 'highcut'].includes(type) && !gain && fixedGain === 0) continue;
    const qCurve = curvePerSample(params[`band${n}_q`], samplesPerBar, rate, firstBar, length, 0.1, 18);
    bands.push({ type, q: number(params[`band${n}_q`], 1, 0.1, 18), qCurve, hz, fixedHz: number(params[`band${n}_hz`], defaults[n - 1], 20, 20000), gain, fixedGain });
  }
  const at = (curve, i, value) => (curve ? curve[Math.min(i, curve.length - 1)] : value);
  const channels = [];
  for (const source of audio.channels) {
    const y = (floatAll() ? Float64Array : Float32Array).from(source);   // float mode: double state as PeqRenderer.RunD
    for (const band of bands) {
      let x1 = 0, x2 = 0, y1 = 0, y2 = 0, b0 = 0, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
      for (let start = 0; start < y.length; start += 65536) {
        signal?.throwIfAborted();
        const end = Math.min(y.length, start + 65536);
        for (let i = start; i < end; i++) {
          if (i % PEQ_CURVE_BLOCK === 0) {
            const hz = Math.max(20, Math.min(20000, at(band.hz, i, band.fixedHz))), gain = Math.max(-24, Math.min(24, at(band.gain, i, band.fixedGain)));
            const q = Math.max(0.1, Math.min(18, at(band.qCurve, i, band.q)));
            [b0, b1, b2, a1, a2] = peqCoefficients(band.type, hz, gain, q, rate);
          }
          const input = y[i], o = b0 * input + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
          x2 = x1; x1 = input; y2 = y1; y1 = o; y[i] = o;
        }
        await pause();
      }
    }
    channels.push(floatAll() ? Float32Array.from(y) : y);
  }
  return { sampleRate: rate, channels };
}

/**
 * Applies the parametric EQ with floating-point state (the server rounds to 16 bit only at the end). With `timing` ({ tempo, beatsPerBar, firstBar }) a frequency
 * or a gain written as a curve (auto, lfo, env) follows it (curves step 5).
 */
export async function peqAudio(audio, params, signal, timing = null, options = {}) {
  if (params.enabled === 'off') return audio;
  if (params.$sections !== undefined || options.sections) return peqWithSections(audio, params, signal, timing, options);
  const curved = Array.from({ length: 6 }, (_, i) => [params[`band${i + 1}_hz`], params[`band${i + 1}_gain`], params[`band${i + 1}_q`]]).flat().some(isCurve);
  if (timing && curved) return peqCurved(audio, params, signal, timing);
  const rate = audio.sampleRate, bands = activePeqBands(params, rate);
  if (!bands.length) return audio;
  const channels = [];
  for (const source of audio.channels) {
    const y = (floatAll() ? Float64Array : Float32Array).from(source);   // float mode: double state as PeqRenderer.RunD
    for (const [b0, b1, b2, a1, a2] of bands) {
      let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
      for (let start = 0; start < y.length; start += 65536) {
        signal?.throwIfAborted();
        const end = Math.min(y.length, start + 65536);
        for (let i = start; i < end; i++) {
          const input = y[i], o = b0 * input + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
          x2 = x1; x1 = input; y2 = y1; y1 = o; y[i] = o;
        }
        await pause();
      }
    }
    channels.push(floatAll() ? Float32Array.from(y) : y);
  }
  return { sampleRate: rate, channels };
}
