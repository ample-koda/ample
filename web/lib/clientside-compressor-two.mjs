// The compressor 2.0 in the browser (twin of Effects.CompressorWithSections and CompressorTwo.Process, plan instrument-depth M13): a gain curve with a knee and the types
// clean, smooth, vintage and soft, a peak or rms detector with stereo link or mid-side, attack, hold and release (or an automatic release), look-ahead, key filters,
// listen, auto gain and a parallel mix. Deterministic. @ample:compressor-two
import { pause } from './yield-slice.mjs';
import { exp, exp10, log } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)
import { serverDb } from './server-int.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { readCompressor, sectionsOfText, refuseRange, roundHalfEven } from './effect-sections.mjs';
import { AmpleError } from './voice-synth-patch.mjs';
import { mixLane } from './clientside-delay-two.mjs';
import { NECTAR, nectarGains } from './clientside-compressor-nectar.mjs';

/** What mode nectar does not use (twin of AudioEffects.NectarUnused): a whole section or section.option. */
export const NECTAR_UNUSED = ['curve.type', 'curve.range', 'detector', 'time'];
/** What mode nectar does take, named in its error (twin of AudioEffects.NectarWorks). */
export const NECTAR_WORKS = 'threshold, ratio, attack, release, makeup, knee (or curve { knee }), key and output { mix auto-gain } work';

const VINTAGE_LIMIT_DB = 24;
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const hundredths = (text, fallback) => Math.round(serverDb(text, fallback / 100) * 100);
const dbOf = (level) => (level <= 1e-6 ? -120 : 8.685889638065036 * log(level));

/** The change of level in dB that the curve gives a level (twin of CompressorTwo.Curve). */
export function compressorCurve(levelDb, thresholdDb, ratio, kneeDb, vintage, rangeDb) {
  const over = levelDb - thresholdDb, slope = 1 / ratio - 1;
  let gain;
  if (2 * over < -kneeDb) gain = 0;
  else if (kneeDb > 0 && 2 * Math.abs(over) <= kneeDb) { const inside = over + kneeDb / 2; gain = slope * inside * inside / (2 * kneeDb); }
  else gain = slope * over;
  if (vintage && gain < 0) gain = -VINTAGE_LIMIT_DB * (1 - exp(gain / VINTAGE_LIMIT_DB));
  if (rangeDb > 0) gain = clamp(gain, -rangeDb, rangeDb);
  return clamp(gain, -120, 60);
}

const midSide = (x) => [x[0].map((v, i) => (v + x[1][i]) / 2), x[0].map((v, i) => (v - x[1][i]) / 2)];
const leftRight = (x) => [x[0].map((v, i) => v + x[1][i]), x[0].map((v, i) => v - x[1][i])];

class Smoothing {
  constructor(rate) { this.rate = rate; this.last = NaN; this.coefficient = 1; }
  at(ms) {
    if (ms !== this.last) { this.last = ms; this.coefficient = ms <= 0 ? 1 : 1 - exp(-1000 / (ms * this.rate)); }
    return this.coefficient;
  }
}

// the sound the detector hears, as n channels (the louder of two key channels for a mono input), in the domain the gain works in
function detector(from, n, length, ms) {
  const x = Array.from({ length: n }, (_, c) => {
    const own = from[c] ?? from[0], out = new Float64Array(length);
    for (let i = 0; i < length; i++) {
      let v = i < own.length ? own[i] : 0;
      if (n === 1 && from.length > 1 && i < from[1].length && Math.abs(from[1][i]) > Math.abs(v)) v = from[1][i];
      out[i] = v;
    }
    return out;
  });
  return ms ? midSide(x) : x;
}

function reductions(s, source, n, length, lanes, rate) {
  const result = Array.from({ length: n }, () => new Float64Array(length));
  if (s.mode === 'nectar') {
    // mode nectar: the measured law, stereo linked, one reduction for every channel (as CompressorTwo.Reduction)
    const kneeDb = s.kneeWritten ? s.kneeDb : NECTAR.kneeDb;
    const gains = nectarGains(source.map((x) => (i) => x[i] * 32768), length, lanes.threshold, lanes.ratio, lanes.attack, lanes.release, kneeDb, rate);
    const db = new Float64Array(length);
    for (let i = 0; i < length; i++) db[i] = gains[i] >= 1 ? 0 : -20 * log(gains[i]) / log(10);
    return result.map(() => db);
  }
  const level = new Float64Array(n), power = new Float64Array(n), state = new Float64Array(n), slow = new Float64Array(n), hold = new Int32Array(n);
  const smoothings = () => Array.from({ length: n }, () => new Smoothing(rate));
  const attackTime = smoothings(), releaseTime = smoothings(), slowTime = smoothings();
  const rms = s.mode === 'rms', vintage = s.type === 'vintage', auto = s.autoRelease, knee = s.kneeDb;
  const window = exp(-1000 / (Math.max(1, s.windowMs) * rate)), holdFrames = Math.round(s.holdMs * rate / 1000);
  for (let i = 0; i < length; i++) {
    let maxDb = -120;
    for (let c = 0; c < n; c++) {
      const x = source[c][i];
      if (rms) { power[c] = window * power[c] + (1 - window) * x * x; level[c] = dbOf(Math.sqrt(power[c])); } else level[c] = dbOf(Math.abs(x));
      maxDb = Math.max(maxDb, level[c]);
    }
    const threshold = lanes.threshold(i), ratio = lanes.ratio(i), attack = lanes.attack(i), release = lanes.release(i);
    for (let c = 0; c < n; c++) {
      const db = (1 - s.link) * level[c] + s.link * maxDb, wanted = -compressorCurve(db, threshold, ratio, knee, vintage, s.rangeDb);
      if (Math.abs(wanted) > Math.abs(state[c]) && wanted * state[c] >= 0) { state[c] += attackTime[c].at(attack) * (wanted - state[c]); hold[c] = holdFrames; }
      else if (hold[c] > 0) hold[c]--;
      else {
        const ms = auto ? release * (0.2 + 0.8 * clamp(slow[c] / 6, 0, 1)) : release;
        state[c] += releaseTime[c].at(ms) * (wanted - state[c]);
      }
      if (auto) slow[c] += slowTime[c].at(4 * release) * (Math.max(state[c], 0) - slow[c]);
      result[c][i] = state[c];
    }
  }
  return result;
}

/**
 * The compressor of a block with sections. options: { specs (the "sections" of the compressor template), sections (read sections, else params.$sections as text), beatsPerBar }.
 * keyAudio is the sound of the key input or null. Returns { sampleRate, channels }.
 */
export async function compressorWithSections(audio, params, keyAudio, signal, tempo, firstBar, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0].length, beatsPerBar = options.beatsPerBar || 4;
  const samplesPerBar = Math.floor(beatsPerBar * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000));
  const sections = options.sections ?? sectionsOfText(params.$sections), s = readCompressor('compressor', sections, options.specs);
  // mode nectar: the measured law in place of the detector and the smoothing; the options it does not use are refused (as the server's CompressorWithSections)
  const nectar = String(params.mode ?? '').replace(/"/g, '').trim() === 'nectar';
  if (nectar) {
    const block = options.name ?? 'compressor';
    for (const section of sections) {
      for (const p of section.params) {
        if (NECTAR_UNUSED.includes(section.kind) || NECTAR_UNUSED.includes(`${section.kind}.${p.name}`)) {
          throw new AmpleError(`${block}: mode nectar does not use ${section.kind} ${p.name} (its detector and timing are measured): leave it out; ${NECTAR_WORKS}`);
        }
      }
    }
    refuseRange(block, 'ratio', params.ratio, 1, 30, '(mode nectar)');
    s.mode = 'nectar';
  }
  const limits = [['ratio', 0.4, 30], ['attack', 0, 500], ['release', 1, 4000], ['makeup', -30, 30]];
  for (const [key, min, max] of limits) refuseRange(options.name ?? 'compressor', key, params[key], min, max, '(version 2.0)');
  const lane = (name, min, max, fallback) => {
    const text = String(params[name] ?? ''), curve = curvePerSample(text, samplesPerBar, rate, firstBar, length, min, max);
    const fixed = clamp(hundredths(text, fallback) / 100, min, max);
    return curve ? (i) => curve[Math.min(i, curve.length - 1)] : () => fixed;
  };
  const threshold = lane('threshold', -60, 0, -1800);
  const lanes = {
    threshold, ratio: lane('ratio', 0.4, 30, 400), attack: lane('attack', 0, 500, 1000), release: lane('release', 1, 4000, 12000),
    makeup: lane('makeup', -30, 30, 0), mix: mixLane(s.mix, samplesPerBar, rate, firstBar, length, 10000),
  };
  const n = audio.channels.length > 1 ? 2 : 1, input = audio.channels.slice(0, n), ms = s.midSide && n === 2;
  let lowCut = s.keyLowCutHz;
  if (keyAudio) lowCut = Math.max(lowCut, hundredths(params.keyFilter ?? '0', 0) / 100);
  // the detector runs on past the end by the look-ahead over silence, as the live twin does (CompressorTwo.Process)
  const ahead = s.listen ? 0 : Math.round(s.lookaheadMs * rate / 1000), total = length + ahead;
  const source = detector(keyAudio ? keyAudio.channels : input, n, total, ms);
  const cut = (hz) => (hz > 0 ? 1 - exp(-2 * Math.PI * Math.min(hz, rate * 0.49) / rate) : 0), lowA = cut(lowCut), highA = cut(s.keyHighCutHz);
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
  if (s.listen) return { sampleRate: rate, channels: toFloat(ms ? leftRight(source) : source), reduction: reductionControl(meter, rate) };
  const worked = ms ? midSide(input) : input, reduction = reductions(s, source, n, total, lanes, rate);
  let out = Array.from({ length: n }, () => new Float64Array(length));
  for (let start = 0; start < length; start += 32768) {
    signal?.throwIfAborted();
    const end = Math.min(length, start + 32768);
    for (let i = start; i < end; i++) {
      let makeup = lanes.makeup(i);
      if (s.autoGain) makeup += -lanes.threshold(i) * (1 - 1 / lanes.ratio(i));
      const makeupGain = exp10(makeup / 20), at = i + ahead;
      let applied = reduction[0][at];
      for (let c = 1; c < n; c++) applied = Math.max(applied, reduction[c][at]);
      meter[i] = applied;
      for (let c = 0; c < n; c++) out[c][i] = worked[c][i] * exp10(-reduction[c][at] / 20) * makeupGain;
    }
    await pause();
  }
  if (ms) out = leftRight(out);
  for (let i = 0; i < length; i++) {
    const mix = lanes.mix(i);
    if (mix >= 1) continue;
    for (let c = 0; c < n; c++) out[c][i] = input[c][i] * (1 - mix) + out[c][i] * mix;
  }
  return { sampleRate: rate, channels: toFloat(out), reduction: reductionControl(meter, rate) };
}

/** The reduction output (control<dB>, 1000 values per second): the largest reduction of each millisecond in thousandths of a dB, as Effects.ReductionOutput of the build. */
export function reductionControl(meter, rate) {
  const count = Math.floor(meter.length * 1000 / rate) + 1, values = new Int32Array(count), seen = new Uint8Array(count);
  for (let i = 0; i < meter.length; i++) {
    const k = Math.floor(i * 1000 / rate), thousandths = roundHalfEven(clamp(meter[i], -120, 120) * 1000);
    if (!seen[k] || thousandths > values[k]) { values[k] = thousandths; seen[k] = 1; }
  }
  return values;
}
