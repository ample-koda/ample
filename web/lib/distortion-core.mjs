// The distortion block as a streaming core, shared by the offline preview (clientside-distortion.mjs) and the live AudioWorklet (distortion-worklet.mjs),
// so the sound you hear while a knob moves is the sound of the render. It follows Effects.Distortion of the server: drive in stages of at most 12 dB,
// four shaped points on the line from the last sample to this one and their mean (version 2, less aliasing fizz), a one-pole tone low pass, the level,
// then dry*(1-mix) + wet*mix. Local-preview chunk 2.1b: the Web Audio WaveShaper graph could not do the four-point mean and its oversampler shifted the wet path.
// ample 3 (oversample 4x): the shaping runs at four times the rate between two 97-tap low passes (DistortionOversampler.cs, the same taps), and the output and
// the dry sound are OVERSAMPLE_LATENCY frames late; the offline render feeds that many zeros after the end and drops as many at the start.
import { cutoffAlpha } from './one-pole.mjs';
import { floatAll } from './float-all.mjs';
// EngineMath of the build in every song version (the distortion has no math word), through the register in the worklet's paths (#2744)
import { REGISTER, exp10Core } from './engine-math.mjs';
import { gainFromCentiDb } from './fixed-math.mjs';

/** The drive gain of hundredths of a dB: in float mode the C# gain (DistortionD.GainOf: the Q15 of each 12 dB stage / 32768), else exp10Core. */
function driveGain(centi, dbExact = centi / 100) {
  let gain = 1;
  if (floatAll()) {
    for (let left = centi; left > 0; left -= 1200) gain *= gainFromCentiDb(Math.min(left, 1200)) / 32768;
    return gain;
  }
  for (let left = dbExact; left > 0; left -= 12) { REGISTER[0] = Math.min(left, 12) / 20; exp10Core(); gain *= REGISTER[0]; }
  return gain;
}

/** The oversample word of the shaping of AMPLE 0.2.2 (four points on a line, no filters): ample 1 and 2 songs (DistortionVersions.LegacyOversample). */
export const LEGACY_OVERSAMPLE = 'ample-legacy-v0.2.2';
/** The version from which a distortion without an oversample line shapes at 4x (DistortionVersions.OversampleSince). */
export const OVERSAMPLE_SINCE = 3;

/**
 * Whether a distortion shapes as 0.2.2 did (twin of DistortionVersions.IsLegacyOversample): the oversample word as written (empty when not written) decides,
 * else the version the block is read as (blockVersion of drum-grid.mjs). Never read through a template default (the default is the ample 3 word).
 */
export function legacyOversample(written, blockVersion) {
  const word = String(written ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();
  if (word) return word === LEGACY_OVERSAMPLE;
  if (!Number.isInteger(blockVersion)) throw new Error('legacyOversample: the version of the block is needed');
  return blockVersion < OVERSAMPLE_SINCE;
}

/** The frames the 4x shaping is late (DistortionOversampler.Latency). */
export const OVERSAMPLE_LATENCY = 24;
// the taps of DistortionOversampler.cs in 1/65536: the low pass at 4x (97 taps) and its four phases on the input (times four)
const DOWN = [
  0, 2, 3, 3, 0, -6, -12, -12, -4, 12, 30, 37, 24, -12, -55, -83, -71, -11, 79, 155, 164, 80, -79, -242, -315, -229, 15, 319, 526, 492, 171, -333,
  -783, -911, -561, 198, 1053, 1554, 1319, 260, -1295, -2648, -2969, -1634, 1463, 5783, 10252, 13613, 14852, 13613, 10252, 5783, 1463, -1634, -2969,
  -2648, -1295, 260, 1319, 1554, 1053, 198, -561, -911, -783, -333, 171, 492, 526, 319, 15, -229, -315, -242, -79, 80, 164, 155, 79, -11, -71, -83,
  -55, -12, 24, 37, 30, 12, -4, -12, -12, -6, 0, 3, 3, 2, 0,
].map((v) => v / 65536);
const UP = [
  [1, -2, -17, 94, -286, 658, -1262, 2105, -3131, 4214, -5181, 5852, 59446, 5852, -5181, 4214, -3131, 2105, -1262, 658, -286, 94, -17, -2, 1],
  [6, -25, 48, -46, -43, 320, -914, 1968, -3645, 6216, -10593, 23131, 54453, -6538, 1038, 792, -1332, 1275, -969, 620, -334, 147, -50, 11],
  [12, -47, 118, -221, 318, -316, 59, 682, -2246, 5276, -11876, 41009, 41009, -11876, 5276, -2246, 682, 59, -316, 318, -221, 118, -47, 12],
  [11, -50, 147, -334, 620, -969, 1275, -1332, 792, 1038, -6538, 54453, 23131, -10593, 6216, -3645, 1968, -914, 320, -43, -46, 48, -25, 6],
].map((phase) => phase.map((v) => v / 65536));
export const OVERSAMPLE_TAPS = { down: DOWN, up: UP };
const UP_LENGTH = 25, RING = 100;
const at = (curve, i) => curve[Math.max(0, Math.min(curve.length - 1, i))];

const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
const read = (value, fallback, min, max) => {
  const parsed = Number.parseFloat(String(value ?? '').replace(/dBFS|dB|%|Hz/gi, '').trim());
  return clamp(Number.isFinite(parsed) ? Math.round(parsed * 100) / 100 : fallback, min, max);   // the server keeps hundredths
};

/** The shaped value of one driven sample: hard clip or the soft curve x / (1 + |x|). */
export const shape = (x, hard) => {
  // ample 3 (Effects.DistortionD): the ceiling is 32767 of 32768 and the knee 32768, as the build works at the 16-bit scale
  if (floatAll()) return hard ? clamp(x, -32767 / 32768, 32767 / 32768) : x * (32767 / 32768) / (1 + Math.abs(x));
  return hard ? clamp(x, -1, 1) : x / (1 + Math.abs(x));
};

export class DistortionCore {
  constructor(sampleRate, channels = 2) {
    this.rate = sampleRate; this.previous = new Float64Array(channels); this.low = new Float64Array(channels);
    // the 4x state per channel: the last 25 inputs and the last 100 shaped points, each written twice; the frames seen
    this.inputs = Array.from({ length: channels }, () => new Float64Array(2 * UP_LENGTH));
    this.points = Array.from({ length: channels }, () => new Float64Array(2 * RING));
    this.inputAt = new Int32Array(channels); this.pointAt = new Int32Array(channels); this.frames = new Float64Array(channels);
    this.configure({}, OVERSAMPLE_SINCE);
  }

  /** Reads the parameters of a block of blockVersion (the oversample of a block without the line follows it); a switch between 4x and legacy starts fresh. */
  configure(params, blockVersion) {
    const drive = read(params.drive, 12, 0, 36);
    this.gain = driveGain(floatAll() ? Math.round(drive * 100) : drive * 100, drive); this.hard = params.mode === 'hard';
    this.alpha = cutoffAlpha(read(params.tone, 8000, 500, 16000), this.rate);
    REGISTER[0] = read(params.level, 0, -24, 12) / 20; exp10Core(); this.level = REGISTER[0];
    this.mix = read(params.mix, 100, 0, 100) / 100;
    this.bypass = params.enabled === 'off';
    const oversample = !legacyOversample(params.oversample, blockVersion);
    if (this.oversample !== undefined && oversample !== this.oversample) this.reset();   // as StreamingEffects: no retune across the switch
    this.oversample = oversample;
    this.curves = null;   // { drive (dB), level (dB), tone (Hz), mix (percent) } per sample of the render, set by the offline preview for a curve on them
  }

  /** Reads ins[channel][i] and writes outs[channel][i] for i in [from, to); channels are independent. */
  process(ins, outs, from, to) {
    for (let c = 0; c < ins.length; c++) {
      const x = ins[c], y = outs[c];
      if (this.bypass) { if (y !== x) for (let i = from; i < to; i++) y[i] = x[i]; continue; }
      if (this.oversample) { this.processOversampled(c, x, y, from, to); continue; }
      let previous = this.previous[c], low = this.low[c];
      const { hard, curves } = this;
      let { gain, level, mix, alpha } = this, lastDrive = NaN, lastTone = NaN;
      for (let i = from; i < to; i++) {
        if (curves?.drive) {
          const centi = clamp(Math.round(curves.drive[i] * 100), 0, 3600);
          if (centi !== lastDrive) { lastDrive = centi; gain = driveGain(centi); }
        }
        if (curves?.level) { REGISTER[0] = clamp(Math.round(curves.level[i] * 100), -2400, 1200) / 100 / 20; exp10Core(); level = REGISTER[0]; }
        if (curves?.mix) mix = curves.mix[i] / 100;
        if (curves?.tone) {
          const centi = clamp(Math.round(curves.tone[i] * 100), 50000, 1600000);
          if (centi !== lastTone) { lastTone = centi; alpha = cutoffAlpha(centi / 100, this.rate); }
        }
        const now = x[i];
        let shaped = 0;
        for (let k = 1; k <= 4; k++) shaped += shape((previous + (now - previous) * k / 4) * gain, hard);
        low += alpha * (shaped / 4 - low);
        y[i] = now * (1 - mix) + low * level * mix;
        previous = now;
      }
      this.previous[c] = previous; this.low[c] = low;
    }
  }

  /** Forgets every sample seen (the 4x rings, the last input, the tone low pass). */
  reset() {
    this.previous.fill(0); this.low.fill(0); this.inputAt.fill(0); this.pointAt.fill(0); this.frames.fill(0);
    for (const ring of this.inputs) ring.fill(0);
    for (const ring of this.points) ring.fill(0);
  }

  /** The latency of the core in frames: the 4x shaping is OVERSAMPLE_LATENCY frames late, the legacy shaping is not. */
  get latency() { return this.bypass || !this.oversample ? 0 : OVERSAMPLE_LATENCY; }

  // one channel at 4x: frame n gives the output of frame n - 24 (silence before the first); a curve is read at the frame it belongs to
  processOversampled(c, x, y, from, to) {
    const inputs = this.inputs[c], points = this.points[c], { hard, curves } = this;
    let { gain, level, mix, alpha } = this, low = this.low[c], inputAt = this.inputAt[c], pointAt = this.pointAt[c], n = this.frames[c];
    let lastDrive = NaN, lastTone = NaN;
    for (let i = from; i < to; i++, n++) {
      if (curves?.drive) {
        const centi = clamp(Math.round(at(curves.drive, n - OVERSAMPLE_LATENCY / 2) * 100), 0, 3600);
        if (centi !== lastDrive) { lastDrive = centi; gain = driveGain(centi); }
      }
      inputs[inputAt] = x[i]; inputs[inputAt + UP_LENGTH] = x[i];
      const newest = inputAt + UP_LENGTH, dry = inputs[newest - OVERSAMPLE_LATENCY];
      for (let p = 0; p < 4; p++) {
        const taps = UP[p];
        let sum = 0;
        for (let m = 0; m < taps.length; m++) sum += taps[m] * inputs[newest - m];
        const v = shape(sum * gain, hard);
        points[pointAt + p] = v; points[pointAt + p + RING] = v;
      }
      const centre = pointAt + RING;
      let driven = 0;
      for (let j = 0; j < DOWN.length; j++) driven += DOWN[j] * points[centre - j];
      inputAt = inputAt === UP_LENGTH - 1 ? 0 : inputAt + 1;
      pointAt = pointAt === RING - 4 ? 0 : pointAt + 4;
      if (n < OVERSAMPLE_LATENCY) { y[i] = 0; continue; }
      const o = n - OVERSAMPLE_LATENCY;
      if (curves?.level) { REGISTER[0] = clamp(Math.round(at(curves.level, o) * 100), -2400, 1200) / 100 / 20; exp10Core(); level = REGISTER[0]; }
      if (curves?.mix) mix = at(curves.mix, o) / 100;
      if (curves?.tone) {
        const centi = clamp(Math.round(at(curves.tone, o) * 100), 50000, 1600000);
        if (centi !== lastTone) { lastTone = centi; alpha = cutoffAlpha(centi / 100, this.rate); }
      }
      low += alpha * (driven - low);
      y[i] = dry * (1 - mix) + low * level * mix;
    }
    this.low[c] = low; this.inputAt[c] = inputAt; this.pointAt[c] = pointAt; this.frames[c] = n;
  }
}
