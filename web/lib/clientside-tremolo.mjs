import { unitNumber } from './unit-values.mjs';
import { pause } from './yield-slice.mjs';
import { gateLevel } from './trance-gate.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { sin } from './engine-math.mjs';   // EngineMath of the build (ExtraTremolo.cs) in every song version (no math word)

/** The shapes of the tremolo LFO (and gate, which follows its step pattern). */
export const TREMOLO_SHAPES = ['sine', 'triangle', 'square', 'saw-up', 'saw-down', 'gate'];

/**
 * One cycle of a synced rate in samples, as TremoloMath.SyncedPeriod: a whole note divided by the number after the slash, times 1.5 for a dotted value (1/8d)
 * or 2/3 for a triplet (1/8t); only the number after the slash counts (3/8 is 1/8). null when not synced.
 */
export function syncedPeriod(sync, wholeNote) {
  const text = String(sync ?? '');
  if (!text || text === 'off' || !text.includes('/')) return null;
  let below = text.slice(text.indexOf('/') + 1);
  const factor = below.endsWith('d') ? 1.5 : below.endsWith('t') ? 2 / 3 : 1;
  if (factor !== 1) below = below.slice(0, -1);
  if (!/^[0-9]+$/.test(below)) return null;
  const division = Number.parseInt(below, 10);
  if (!(division > 0)) return null;
  const period = wholeNote / division;
  return factor === 1 ? period : period * factor;
}

/** The wave at a place in its cycle (0..1), -1..1, as TremoloMath.Wave. */
export function tremoloShape(shape, frac) {
  return shape === 'triangle' ? (4 * Math.abs(frac - 0.5)) - 1 : shape === 'square' ? (frac < 0.5 ? 1 : -1)
    : shape === 'saw-up' ? (2 * frac) - 1 : shape === 'saw-down' ? 1 - (2 * frac) : sin(2 * Math.PI * frac);
}

/** The autopan gains of the left and right side (wave 1 is left), linear or equal-power (the square roots), as TremoloMath.PanGains. */
export function panGainsOf(depth, wave, equalPower) {
  const left = 1 - (depth * (1 - wave) / 2), right = 1 - (depth * (1 + wave) / 2);
  return equalPower ? [Math.sqrt(Math.max(0, left)), Math.sqrt(Math.max(0, right))] : [left, right];
}

/** Applies AMPLE's tremolo/autopan LFO over decoded buffers; automation is not part of this block. */
export async function tremoloAudio(audio, params, tempo, firstBar, signal) {
  if (params.enabled === 'off') return audio;
  const rate = audio.sampleRate, samplesPerBar = Math.floor(rate * (barBeats() * 60) / tempo);
  let hz = Math.max(0.05, Math.min(40, unitNumber(params.rate, 'Hz', 4) || 4));
  // a note value is a part of a whole note (four beats) in any meter, as the server: 1/8 is an eighth note in 3/4 too (tremolo 2 for the gate steps)
  const wholeNote = samplesPerBar * 4 / barBeats(), period = syncedPeriod(params.sync, wholeNote);
  if (period !== null) hz = rate / period;
  const depth = Math.max(0, Math.min(100, Number.parseFloat(params.depth ?? '50') || 0)) / 100, phase = (Number.parseFloat(params.phase) || 0) / 360, pan = params.mode === 'autopan', shape = params.shape || 'sine';
  const equalPower = params.law === 'equal-power', widthNumber = Number.parseFloat(params.width), width = Math.max(0, Math.min(100, Number.isFinite(widthNumber) ? widthNumber : 100)) / 100;
  if (!TREMOLO_SHAPES.includes(shape)) throw new Error(`Unsupported tremolo shape “${shape}”.`);
  const pattern = shape === 'gate' ? String(params.pattern ?? 'x.x.x.x.x.x.x.x.').replace(/^"|"$/g, '') : '';
  const stepLength = period ?? wholeNote / 16, gateRamp = Math.min(Math.floor(rate * 0.002), stepLength / 2);
  // curves on rate (Hz; the phase adds up the rate from the start of the song, so a range builds like the whole), depth (percent), phase (degrees), width (percent)
  const origin0 = (firstBar - 1) * samplesPerBar, n0 = audio.channels[0].length;
  const rateCurve = period !== null ? null : curvePerSample(params.rate, samplesPerBar, rate, 1, origin0 + n0, 0.05, 40);
  const depthCurve = curvePerSample(params.depth, samplesPerBar, rate, firstBar, n0, 0, 100), phaseCurve = curvePerSample(params.phase, samplesPerBar, rate, firstBar, n0, 0, 360);
  let accumulated = 0;
  if (rateCurve) for (let j = 0; j < origin0; j++) accumulated += rateCurve[j] / rate;
  const stereo = audio.channels.length > 1, count = stereo || pan ? 2 : 1, channels = Array.from({ length: count }, () => new Float32Array(audio.channels[0].length)), origin = (firstBar - 1) * samplesPerBar;
  const widthCurve = pan && stereo ? curvePerSample(params.width, samplesPerBar, rate, firstBar, n0, 0, 100) : null;
  for (let start = 0; start < channels[0].length; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(channels[0].length, start + 65536);
    for (let i = start; i < end; i++) {
      const phaseNow = phaseCurve ? phaseCurve[i] / 360 : phase, depthNow = depthCurve ? depthCurve[i] / 100 : depth;
      let t = ((origin + i) * hz / rate) + phaseNow;
      if (rateCurve) { t = accumulated + phaseNow; accumulated += rateCurve[origin + i] / rate; }
      const lfo = shape === 'gate' ? gateLevel(pattern, origin + i, stepLength, gateRamp) : tremoloShape(shape, t - Math.floor(t));
      let left = audio.channels[0][i], right = audio.channels[1]?.[i] ?? left;
      if (pan) {
        const w = widthCurve ? widthCurve[i] / 100 : width;
        if (stereo && w < 1) { const mid = (left + right) / 2, side = (left - right) / 2 * w; left = mid + side; right = mid - side; }
        const [gl, gr] = panGainsOf(depthNow, lfo, equalPower);
        channels[0][i] = left * gl; channels[1][i] = right * gr;
      } else {
        const up = 1 - (depthNow * (1 - lfo) / 2);
        channels[0][i] = left * up;
        if (count === 2) channels[1][i] = right * up;
      }
    }
    await pause();
  }
  return { sampleRate: rate, channels };
}
