// The gate 2.0 in the browser (twin of Effects.GateWithSections and GateTwo.Process, plan instrument-depth M13): a peak or rms level (of a filtered key when there is one) opens
// the gate at the threshold and closes it below the threshold minus the hysteresis; closed, an expander curve (ratio, knee, range) turns the sound down; attack and release move
// the reduction at a fixed number of dB per ms; hold; a look-ahead that opens early without delay; parallel mix. Deterministic. @ample:gate-two
import { pause } from './yield-slice.mjs';
import { exp, exp10, log } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)
import { serverDb } from './server-int.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { readGate, sectionsOfText, refuseRange } from './effect-sections.mjs';
import { mixLane } from './clientside-delay-two.mjs';
import { reductionControl } from './clientside-compressor-two.mjs';

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const hundredths = (text, fallback) => Math.round(serverDb(text, fallback / 100) * 100);
const dbOf = (level) => (level <= 1e-6 ? -120 : 8.685889638065036 * log(level));
export const GATE_CLOSED_DB = 80;

/** The reduction in dB of a closed gate for a level (twin of GateTwo.Reduction). */
export function gateReduction(levelDb, thresholdDb, ratio, kneeDb, rangeDb) {
  const under = thresholdDb - levelDb, slope = Math.max(1, ratio) - 1;
  let reduction;
  if (2 * under < -kneeDb) reduction = 0;
  else if (kneeDb > 0 && 2 * Math.abs(under) <= kneeDb) { const inside = under + kneeDb / 2; reduction = slope * inside * inside / (2 * kneeDb); }
  else reduction = slope * under;
  return clamp(reduction, 0, Math.max(0, rangeDb));
}

/** The gain for a reduction in dB: 80 dB or more is silence (twin of GateTwo.Gain). */
export const gateGain = (reductionDb) => (reductionDb <= 0 ? 1 : reductionDb >= GATE_CLOSED_DB ? 0 : exp10(-reductionDb / 20));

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

// the smallest reduction in the window [i, i + ahead]
function earliest(reduction, ahead) {
  const length = reduction.length, result = new Float64Array(length), queue = new Int32Array(length);
  let head = 0, tail = 0, next = 0;
  for (let i = 0; i < length; i++) {
    const last = Math.min(length - 1, i + ahead);
    for (; next <= last; next++) {
      while (tail > head && reduction[queue[tail - 1]] >= reduction[next]) tail--;
      queue[tail++] = next;
    }
    while (queue[head] < i) head++;
    result[i] = reduction[queue[head]];
  }
  return result;
}

function reductions(s, source, n, length, attackMs, holdMs, releaseMs, threshold, rate) {
  const result = Array.from({ length: n }, () => new Float64Array(length));
  const level = new Float64Array(n), power = new Float64Array(n), peak = new Float64Array(n), hold = new Int32Array(n), open = new Array(n).fill(false);
  const range = clamp(s.rangeDb, 0, GATE_CLOSED_DB), state = new Float64Array(n).fill(range), rms = s.mode === 'rms';
  const window = exp(-1000 / (Math.max(1, s.windowMs) * rate)), holdFrames = Math.round(holdMs * rate / 1000);
  const openStep = attackMs <= 0 ? Infinity : range * 1000 / (attackMs * rate), closeStep = range * 1000 / (Math.max(releaseMs, 1e-3) * rate);
  for (let i = 0; i < length; i++) {
    let maxDb = -120;
    for (let c = 0; c < n; c++) {
      const x = source[c][i];
      if (rms) { power[c] = window * power[c] + (1 - window) * x * x; level[c] = dbOf(Math.sqrt(power[c])); }
      else { peak[c] = Math.max(Math.abs(x), peak[c] * window); level[c] = dbOf(peak[c]); }
      maxDb = Math.max(maxDb, level[c]);
    }
    const t = threshold(i);
    for (let c = 0; c < n; c++) {
      const db = (1 - s.link) * level[c] + s.link * maxDb;
      if (db > (open[c] ? t - s.hysteresisDb : t)) { open[c] = true; hold[c] = holdFrames; }
      else if (open[c] && hold[c] > 0) hold[c]--;
      else open[c] = false;
      const target = open[c] ? 0 : gateReduction(db, t, s.ratio, s.kneeDb, range);
      state[c] = target < state[c] ? Math.max(target, state[c] - openStep) : Math.min(target, state[c] + closeStep);
      result[c][i] = state[c];
    }
  }
  return result;
}

/**
 * The gate of a block with sections. options: { specs (the "sections" of the gate template), sections, beatsPerBar }. keyAudio is the sound of the key input or null.
 * Returns { sampleRate, channels, reduction }.
 */
export async function gateWithSections(audio, params, keyAudio, signal, tempo, firstBar, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0].length, beatsPerBar = options.beatsPerBar || 4;
  const samplesPerBar = Math.floor(beatsPerBar * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000));
  const sections = options.sections ?? sectionsOfText(params.$sections), s = readGate(options.name ?? 'gate', sections, options.specs);
  for (const [key, min, max] of [['threshold', -80, 0], ['attack', 0, 200], ['hold', 0, 4000], ['release', 1, 4000]]) refuseRange(options.name ?? 'gate', key, params[key], min, max, '(version 2.0)');
  const attackMs = clamp(hundredths(params.attack ?? '5 ms', 500) / 100, 0, 200), holdMs = clamp(hundredths(params.hold ?? '80 ms', 8000) / 100, 0, 4000);
  const releaseMs = clamp(hundredths(params.release ?? '150 ms', 15000) / 100, 1, 4000);
  const thresholdText = params.threshold ?? '-50 dB', curve = curvePerSample(thresholdText, samplesPerBar, rate, firstBar, length, -80, 0);
  const fixed = clamp(hundredths(thresholdText, -5000) / 100, -80, 0), threshold = curve ? (i) => curve[Math.min(i, curve.length - 1)] : () => fixed;
  const mix = mixLane(s.mix, samplesPerBar, rate, firstBar, length, 10000);
  const n = audio.channels.length > 1 ? 2 : 1, input = audio.channels.slice(0, n);
  // the detector runs on past the end by the look-ahead over silence, as the live twin does (GateTwo.Process)
  const ahead = s.listen ? 0 : Math.round(s.lookaheadMs * rate / 1000), total = length + ahead;
  const source = detectorOf(keyAudio ? keyAudio.channels : input, n, total);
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
  const reduction = reductions(s, source, n, total, attackMs, holdMs, releaseMs, threshold, rate);
  const final = ahead > 0 ? reduction.map((r) => earliest(r, ahead)) : reduction;
  const out = Array.from({ length: n }, () => new Float64Array(length));
  for (let i = 0; i < length; i++) {
    if ((i & 0xffff) === 0) { signal?.throwIfAborted(); await pause(); }
    const m = mix(i);
    let applied = 0;
    for (let c = 0; c < n; c++) {
      out[c][i] = input[c][i] * (1 - m) + input[c][i] * gateGain(final[c][i]) * m;
      applied = Math.max(applied, final[c][i]);
    }
    meter[i] = applied;
  }
  return { sampleRate: rate, channels: toFloat(out), reduction: reductionControl(meter, rate) };
}
