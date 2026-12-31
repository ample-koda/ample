// The limiter 2.0 in the browser (twin of Effects.LimiterWithSections and LimiterTwo.Process, plan instrument-depth M13): gain in, a soft clip, a peak or true-peak level
// (of a filtered key when there is one), a reduction with a soft knee, hold and release (four curves or automatic), a look-ahead window with a ramp, parallel mix.
// The ceiling holds at every setting. Deterministic. @ample:limiter-two
import { pause } from './yield-slice.mjs';
import { exp, exp10, log, sin, tanh } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)
import { serverDb } from './server-int.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { readLimiter, sectionsOfText, refuseRange } from './effect-sections.mjs';
import { mixLane } from './clientside-delay-two.mjs';
import { truePeakLevels } from './true-peak.mjs';
import { truePeakTaps } from './sound-words.mjs';
import { reductionControl } from './clientside-compressor-two.mjs';

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const hundredths = (text, fallback) => Math.round(serverDb(text, fallback / 100) * 100);
const dbOf = (level) => (level <= 1e-6 ? -120 : 8.685889638065036 * log(level));

/** The reduction in dB for a level that is overDb above the ceiling (twin of LimiterTwo.Reduction). */
export function limiterReduction(overDb, kneeDb) {
  if (2 * overDb < -kneeDb) return 0;
  if (kneeDb > 0 && 2 * Math.abs(overDb) <= kneeDb) { const inside = overDb + kneeDb / 2; return inside * inside / (2 * kneeDb); }
  return Math.max(0, overDb);
}

/** Rounds the peaks at the ceiling (twin of LimiterTwo.Clip); x and ceiling in the same unit. */
export function limiterClip(x, ceiling, sine) {
  if (!sine) return ceiling * tanh(x / ceiling);
  const a = Math.abs(x), half = ceiling / 2;
  if (a <= half) return x;
  const t = (a - half) / ceiling, y = t >= Math.PI / 4 ? ceiling : half + half * sin(2 * t);
  return x < 0 ? -y : y;
}

class Smoothing {
  constructor(rate) { this.rate = rate; this.last = NaN; this.coefficient = 1; }
  at(ms) {
    if (ms !== this.last) { this.last = ms; this.coefficient = ms <= 0 ? 1 : 1 - exp(-1000 / (ms * this.rate)); }
    return this.coefficient;
  }
}

function detectorOf(from, n, length) {
  return Array.from({ length: n }, (_, c) => {
    const own = from[c] ?? from[0], out = new Float64Array(length);
    for (let i = 0; i < length; i++) {
      let v = i < own.length ? own[i] : 0;
      if (n === 1 && from.length > 1 && i < from[1].length && Math.abs(from[1][i]) > Math.abs(v)) v = from[1][i];
      out[i] = v;
    }
    return out;
  });
}

function released(s, level, n, length, ceiling, releaseMs, rate) {
  const result = Array.from({ length: n }, () => new Float64Array(length));
  const state = new Float64Array(n), slow = new Float64Array(n), hold = new Int32Array(n), slowTime = Array.from({ length: n }, () => new Smoothing(rate));
  const fast = new Smoothing(rate), smooth = new Smoothing(rate), ceilingDb = dbOf(ceiling), holdFrames = Math.round(s.holdMs * rate / 1000);
  for (let i = 0; i < length; i++) {
    let top = 0;
    for (let c = 0; c < n; c++) top = Math.max(top, level[c][i]);
    for (let c = 0; c < n; c++) {
      const mixed = (1 - s.link) * level[c][i] + s.link * top, wanted = limiterReduction(dbOf(mixed) - ceilingDb, s.kneeDb);
      if (wanted >= state[c]) { state[c] = wanted; hold[c] = holdFrames; }
      else if (hold[c] > 0) hold[c]--;
      else {
        const ms = s.autoRelease ? releaseMs * (0.2 + 0.8 * clamp(slow[c] / 6, 0, 1)) : releaseMs;
        if (s.curve === 'linear') state[c] = Math.max(wanted, state[c] - 10 * 1000 / (Math.max(ms, 1e-3) * rate));
        else if (s.curve === 'fast') state[c] += fast.at(ms / 8) * (wanted - state[c]);
        else if (s.curve === 'slow') {
          let gain = exp10(-state[c] / 20);
          gain += (1 - gain) / Math.max(1, ms * rate / 1000);
          state[c] = Math.max(wanted, gain >= 1 ? 0 : -dbOf(gain));
        } else state[c] += smooth.at(ms / 3) * (wanted - state[c]);
        if (state[c] < wanted) state[c] = wanted;
      }
      if (s.autoRelease) slow[c] += slowTime[c].at(4 * releaseMs) * (state[c] - slow[c]);
      result[c][i] = state[c];
    }
  }
  return result;
}

function gainOf(reduction, window, ramp) {
  const length = reduction.length, total = length + window, need = new Float64Array(total), floor = new Float64Array(total);
  for (let i = 0; i < total; i++) need[i] = i < length ? exp10(-reduction[i] / 20) : 1;
  const queue = new Int32Array(total);
  let head = 0, tail = 0;
  for (let i = 0; i < total; i++) {
    while (tail > head && need[queue[tail - 1]] >= need[i]) tail--;
    queue[tail++] = i;
    while (queue[head] < i - window) head++;
    floor[i] = need[queue[head]];
  }
  const prefix = new Float64Array(total + 1);
  for (let i = 0; i < total; i++) prefix[i + 1] = prefix[i] + floor[i];
  const gain = new Float64Array(length);
  for (let k = 0; k < length; k++) gain[k] = (prefix[k + window + 1] - prefix[k + window - ramp + 1]) / ramp;
  return gain;
}

/**
 * The limiter of a block with sections. options: { specs (the "sections" of the limiter template), sections, beatsPerBar }. keyAudio is the sound of the key input or null.
 * Returns { sampleRate, channels, reduction }.
 */
export async function limiterWithSections(audio, params, keyAudio, signal, tempo, firstBar, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0].length, beatsPerBar = options.beatsPerBar || 4;
  const samplesPerBar = Math.floor(beatsPerBar * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000));
  const sections = options.sections ?? sectionsOfText(params.$sections), s = readLimiter('limiter', sections, options.specs);
  refuseRange(options.name ?? 'limiter', 'ceiling', params.ceiling, -24, 0, 'dB');
  for (const [key, min, max] of [['release', 1, 4000], ['lookahead', 0, 100]]) refuseRange(options.name ?? 'limiter', key, params[key], min, max, '(version 2.0)');
  const ceilingUnits = Math.floor(32767 * exp10(clamp(hundredths(params.ceiling ?? '-1 dB', -100) / 100, -24, 0) / 20)), ceiling = ceilingUnits / 32768;
  const releaseMs = clamp(hundredths(params.release ?? '100 ms', 10000) / 100, 1, 4000), lookaheadMs = clamp(hundredths(params.lookahead ?? '5 ms', 500) / 100, 0, 100);
  const gainText = s.gain, gainCurve = curvePerSample(gainText, samplesPerBar, rate, firstBar, length, -12, 36), gainFixed = clamp(hundredths(gainText, 0) / 100, -12, 36);
  const gainAt = gainCurve ? (i) => gainCurve[Math.min(i, gainCurve.length - 1)] : () => gainFixed;
  const mix = mixLane(s.mix, samplesPerBar, rate, firstBar, length, 10000);
  const n = audio.channels.length > 1 ? 2 : 1, input = audio.channels.slice(0, n);
  const window = Math.round(lookaheadMs * rate / 1000), ramp = clamp(Math.round(s.attackMs * rate / 1000), 1, Math.max(1, window));
  // the detector runs on past the end over silence by the look-ahead (and the half filter the true peak reads ahead), as the live twin does (LimiterTwo.Process)
  const taps = truePeakTaps(params), total = length + (s.listen ? 0 : window + (s.truePeak ? taps / 2 : 0));
  const sound = input.map((channel) => {
    const out = new Float64Array(total);
    for (let i = 0; i < length; i++) {
      let v = channel[i] * exp10(gainAt(i) / 20);
      if (s.clipAmount > 0) v = (1 - s.clipAmount) * v + s.clipAmount * limiterClip(v, ceiling, s.clipShape === 'sine');
      out[i] = v;
    }
    return out;
  });
  const source = keyAudio ? detectorOf(keyAudio.channels, n, total) : sound.map((x) => Float64Array.from(x));
  const cut = (hz) => (hz > 0 ? 1 - exp(-2 * Math.PI * Math.min(hz, rate * 0.49) / rate) : 0), lowA = cut(s.keyLowCutHz), highA = cut(s.keyHighCutHz);
  if (lowA > 0 || highA > 0) {
    for (let c = 0; c < n; c++) {
      let hp1 = 0, hp2 = 0, lp1 = 0, lp2 = 0;
      const x = source[c];
      for (let i = 0; i < total; i++) {
        let v = x[i];
        if (lowA > 0) { hp1 += lowA * (v - hp1); v -= hp1; hp2 += lowA * (v - hp2); v -= hp2; }
        if (highA > 0) { lp1 += highA * (v - lp1); v = lp1; lp2 += highA * (v - lp2); v = lp2; }
        x[i] = v;
      }
    }
  }
  const toFloat = (x) => x.map((channel) => Float32Array.from(channel, (v) => clamp(v, -1, 1)));
  const meter = new Float64Array(length);
  if (s.listen) return { sampleRate: rate, channels: toFloat(source), reduction: reductionControl(meter, rate) };
  const level = source.map((x) => (s.truePeak ? truePeakLevels(x, s.oversample, taps) : x.map(Math.abs)));
  const state = released(s, level, n, total, ceiling, releaseMs, rate);
  const applied = new Float64Array(length).fill(1), out = [];
  for (let c = 0; c < n; c++) {
    signal?.throwIfAborted();
    const gain = gainOf(state[c], window, ramp), channel = new Float64Array(length);
    for (let i = 0; i < length; i++) { channel[i] = sound[c][i] * gain[i]; if (gain[i] < applied[i]) applied[i] = gain[i]; }
    out.push(channel);
    await pause();
  }
  for (let i = 0; i < length; i++) meter[i] = applied[i] >= 1 ? 0 : -dbOf(applied[i]);
  for (let i = 0; i < length; i++) {
    const m = mix(i), back = s.autoGain ? exp10(-gainAt(i) / 20) : 1;
    for (let c = 0; c < n; c++) out[c][i] = input[c][i] * (1 - m) + out[c][i] * back * m;
  }
  return { sampleRate: rate, channels: toFloat(out), reduction: reductionControl(meter, rate) };
}
