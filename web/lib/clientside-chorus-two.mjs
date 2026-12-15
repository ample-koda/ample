// The chorus 2.0 in the browser (twin of Effects.ChorusWithSections and ChorusTwo.Process, plan instrument-depth M13): up to eight copies read from a delay line at a time
// that an oscillator on the song clock moves, spread between left and right, with feedback and cuts. Deterministic; the random shape hashes the cycle number. @ample:chorus-two
import { pause } from './yield-slice.mjs';
import { serverDb } from './server-int.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { StereoEnsembleStage } from './stereo-ensemble-core.mjs';
import { readChorus, sectionsOfText, refuseRange } from './effect-sections.mjs';
import { mixLane } from './clientside-delay-two.mjs';
import { cos, exp, sin } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const hundredths = (text, fallback) => Math.round(serverDb(text, fallback / 100) * 100);

function hash(cycle, voice, channel) {
  let h = (Math.imul(cycle >>> 0, 0x9E3779B1) ^ Math.imul((voice * 131 + channel * 7919 + 1) >>> 0, 0x85EBCA6B)) >>> 0;
  h ^= h >>> 16; h = Math.imul(h, 0x7FEB352D) >>> 0;
  h ^= h >>> 15; h = Math.imul(h, 0x846CA68B) >>> 0;
  h ^= h >>> 16;
  return (h >>> 0) / 4294967295 * 2 - 1;
}

/** The value -1..1 of the movement at a phase in cycles (twin of ChorusTwo.Wave). */
export function chorusWave(shape, cycles, voice, channel) {
  const t = cycles - Math.floor(cycles);
  switch (shape) {
    case 'sine': return sin(2 * Math.PI * t);
    case 'saw': return 2 * t - 1;
    case 'square': return t < 0.5 ? 1 : -1;
    case 'random': {
      const k = Math.floor(cycles), a = hash(k, voice, channel), b = hash(k + 1, voice, channel);
      return a + (b - a) * (0.5 - 0.5 * cos(Math.PI * t));
    }
    default: return t < 0.5 ? 4 * t - 1 : 3 - 4 * t;
  }
}

/**
 * The chorus of a block with sections. options: { specs (the "sections" of the chorus template), sections (read sections, else params.$sections as text), beatsPerBar }.
 * Returns { sampleRate, channels }: always stereo, as the 1.x chorus gives a mono sound two sides.
 */
export async function chorusWithSections(audio, params, signal, tempo, firstBar, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0].length, beatsPerBar = options.beatsPerBar || 4;
  const samplesPerBar = Math.floor(beatsPerBar * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000)), bpm = rate * 60 * beatsPerBar / samplesPerBar;
  const sections = options.sections ?? sectionsOfText(params.$sections), s = readChorus('chorus', sections, options.specs, bpm);
  if (s.model === 'stereo-ensemble') return ensembleAudio(audio, s.ensembleDepth, s.ensembleLevel, signal);
  const input = [audio.channels[0], audio.channels[1] ?? audio.channels[0]], n = s.count;
  refuseRange(options.name ?? 'chorus', 'depth', params.depth, 0, 30, '(version 2.0)');
  const depthCurve = curvePerSample(String(params.depth ?? ''), samplesPerBar, rate, firstBar, length, 0, 30);
  const periodCurve = curvePerSample(String(params.period ?? ''), samplesPerBar, rate, firstBar, length, 100, 10000);
  const fixedDepth = clamp(hundredths(params.depth ?? '5 ms', 500) / 100, 0, 30), fixedPeriod = clamp(hundredths(params.period ?? '1500 ms', 150000) / 100, 100, 10000);
  const depthAt = depthCurve ? (i) => depthCurve[Math.min(i, depthCurve.length - 1)] : () => fixedDepth;
  const periodAt = periodCurve ? (i) => periodCurve[Math.min(i, periodCurve.length - 1)] : () => fixedPeriod, moves = !!periodCurve && s.rateHz === 0;
  const mixAt = mixLane(params.mix ?? '50', samplesPerBar, rate, firstBar, length, 5000), songStart = (firstBar - 1) * samplesPerBar;
  const ring = Math.ceil((s.delayMs + 30) * rate / 1000) + 4, line = [new Float64Array(ring), new Float64Array(ring)];
  const weight = [new Float64Array(n), new Float64Array(n)], sum = [0, 0];
  for (let v = 0; v < n; v++) {
    const pos = n === 1 ? 0 : -1 + 2 * v / (n - 1);
    weight[0][v] = 1 - s.spread * (pos + 1) / 2; weight[1][v] = 1 - s.spread * (1 - pos) / 2;
    sum[0] += weight[0][v]; sum[1] += weight[1][v];
  }
  const cut = (hz) => (hz > 0 ? 1 - exp(-2 * Math.PI * Math.min(hz, rate * 0.49) / rate) : 0), lowCut = cut(s.lowCutHz), highCut = cut(s.highCutHz);
  const lowState = [0, 0], highState = [0, 0], out = [new Float32Array(length), new Float32Array(length)];
  let added = 0;
  for (let start = 0; start < length; start += 16384) {
    signal?.throwIfAborted();
    const end = Math.min(length, start + 16384);
    for (let i = start; i < end; i++) {
      const depth = depthAt(i) * rate / 1000;
      let baseCycles;
      if (moves) { baseCycles = added; added += 1 / Math.max(2, Math.floor(periodAt(i) * rate / 1000)); }
      else baseCycles = (songStart + i) / rate * (s.rateHz > 0 ? s.rateHz : 1000 / periodAt(i));
      const mix = mixAt(i);
      for (let c = 0; c < 2; c++) {
        let wet = 0;
        for (let v = 0; v < n; v++) {
          const cycles = baseCycles + v / n + (c === 1 ? s.phaseDeg / 360 : 0), time = Math.max(2, s.delayMs * rate / 1000 + depth * chorusWave(s.shape, cycles, v, c)), at = i - time;
          let tap = 0;
          if (at >= 0) { const whole = Math.floor(at), part = at - whole, a = line[c][whole % ring]; tap = part === 0 ? a : a + (line[c][(whole + 1) % ring] - a) * part; }
          wet += tap * weight[c][v];
        }
        wet /= sum[c];
        if (lowCut > 0) { lowState[c] += lowCut * (wet - lowState[c]); wet -= lowState[c]; }
        if (highCut > 0) { highState[c] += highCut * (wet - highState[c]); wet = highState[c]; }
        line[c][i % ring] = input[c][i] + s.feedback * wet;
        out[c][i] = clamp(input[c][i] * (s.dry ?? 1 - mix) + wet * mix, -1, 1);
      }
    }
    await pause();
  }
  return { sampleRate: rate, channels: out };
}

/** voices { model stereo-ensemble }: the Airwindows StereoEnsemble of the engine sample for sample, stereo, on the 16-bit grid of the build. */
async function ensembleAudio(audio, depth, level, signal) {
  const left = audio.channels[0], right = audio.channels[1] ?? left, length = left.length;
  const stage = new StereoEnsembleStage(audio.sampleRate, { depth, level }), out = [new Float32Array(length), new Float32Array(length)];
  for (let start = 0; start < length; start += 16384) {
    signal?.throwIfAborted();
    stage.process([left, right], out, start, Math.min(length, start + 16384));
  }
  return { sampleRate: audio.sampleRate, channels: out };
}

/** The values the live StereoEnsemble plays (ensemble-worklet.mjs): { depth, level } of a chorus with voices { model stereo-ensemble }, or null. */
export function liveEnsemble(sections, specs) {
  const s = readChorus('chorus', sections, specs, 120);
  return s.model === 'stereo-ensemble' ? { depth: s.ensembleDepth, level: s.ensembleLevel } : null;
}
