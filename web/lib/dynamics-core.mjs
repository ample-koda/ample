// The dynamics blocks (gate, limiter, de-esser) as streaming cores on shared envelope followers. The offline previews (clientside-gate/limiter/deesser.mjs) and the live
// AudioWorklet (dynamics-worklet.mjs) both run these classes, so the sound you hear while a knob moves is the sound of the render, sample for sample (the pattern of the
// Delay Llama). process(ins, outs, from, to) reads ins[channel][i] and writes outs[channel][i] for i in [from, to); all channels are linked (one detector).
import { cutoffAlpha } from './one-pole.mjs';
import { serverDb } from './server-int.mjs';
import { RePsychoCore } from './mda-repsycho.mjs';
import { gainFromCentiDb } from './fixed-math.mjs';
// EngineMath of the build in every song version (these blocks have no math word); a per-sample one goes through the register (#2744)
import { REGISTER, exp10, exp10Core } from './engine-math.mjs';
import { MdaDeEss, mdaDeEssShort } from './mda-deess.mjs';
import { floatAll, step16 } from './float-all.mjs';

const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
/** A number from a parameter text such as "-50 dB" or "5 ms" (any unit words are ignored). */
export const readNumber = (value, fallback, unitPattern = /db|ms/gi) => {
  const parsed = Number.parseFloat(String(value ?? '').replace(unitPattern, '').trim());
  return Number.isFinite(parsed) ? parsed : fallback;
};

// ---- envelope legacy: version 1.0 of the gate, de-esser and compressor, in the whole numbers of the server (server: Envelopes) ----
const isLegacy = (params) => !floatAll() && String(params.envelope ?? '').replace(/"/g, '') === 'legacy';
/** The server's threshold in whole 16-bit steps: the table gain * 32767 >> 15. */
const wholeThreshold = (linear) => Math.trunc(Math.trunc(linear * 32768) * 32767 / 32768);

// ---- the shared envelope followers ----
/** Peak follower: jumps up to a louder level at once and falls by a fraction of itself per sample (release / 4 samples to fall by e). */
export const followPeak = (envelope, level, releaseSamples) => (level > envelope ? level : envelope - (envelope / Math.max(1, releaseSamples / 4)));
/** Smoothing follower: a one-pole towards the level, with its own time for rising (attack) and falling (release), in samples. */
export const followSmooth = (envelope, level, attackSamples, releaseSamples) => envelope + (level - envelope) / (level > envelope ? attackSamples : releaseSamples);
/** Gain follower: goes down to the wanted gain at once, comes back up by at least 1/32768 or a part of the way to 1 per sample. */
export const followGain = (gain, wanted, releaseSamples) => (wanted < gain ? wanted : Math.min(wanted, gain + Math.max(1 / 32768, (1 - gain) / releaseSamples)));

/** AMPLE linked-channel gate: peak envelope, hold counter and an attack/release ramp of the gain. */
export class GateCore {
  constructor(sampleRate) { this.rate = sampleRate; this.gain = 0; this.envelope = 0; this.open = 0; this.curves = null; this.configure({}); }

  configure(params) {
    const rate = this.rate;
    this.legacy = isLegacy(params);
    this.threshold = exp10(clamp(serverDb(params.threshold, -50), -80, 0) / 20);
    this.attack = Math.max(1, Math.trunc(clamp(readNumber(params.attack, 5), 1, 200) * rate / 1000));
    this.hold = Math.trunc(clamp(readNumber(params.hold, 80), 0, 1000) * rate / 1000);
    this.release = Math.max(1, Math.trunc(clamp(readNumber(params.release, 150), 5, 2000) * rate / 1000));
  }

  /** keys: the channels of a connected key, which then decides instead of the sound itself (KeyInput), or null. */
  process(ins, outs, from, to, keys = null) {
    if (this.legacy) { this.processWhole(ins, outs, from, to, keys); return; }
    let { gain, envelope, open } = this;
    const c = this.curves;
    let { threshold, attack, hold, release } = this;
    const heard = keys ?? ins;
    for (let i = from; i < to; i++) {
      if (c) ({ threshold, attack, hold, release } = this.valuesAt(i, threshold, attack, hold, release));
      let level = 0;
      for (let k = 0; k < heard.length; k++) level = Math.max(level, Math.abs(heard[k][i] ?? 0));
      envelope = followPeak(envelope, level, release);
      if (envelope > threshold) open = hold;
      else if (open > 0) open--;
      const target = open > 0 || envelope > threshold ? 1 : 0;
      gain += target > gain ? Math.max(1 / 32768, (target - gain) / attack) : (target - gain) / release;
      gain = clamp(gain, 0, 1);
      for (let c = 0; c < ins.length; c++) outs[c][i] = ins[c][i] * gain;
    }
    this.gain = gain; this.envelope = envelope; this.open = open;
  }

  /** The values of sample i when threshold (dB), attack, hold and release (ms) follow curves (curves step 8); a value without a curve keeps what it had. */
  valuesAt(i, threshold, attack, hold, release) {
    const c = this.curves, rate = this.rate;
    return {
      threshold: c.threshold ? (REGISTER[0] = clamp(c.threshold[i], -80, 0) / 20, exp10Core(), REGISTER[0]) : threshold,
      attack: c.attack ? Math.max(1, Math.trunc(clamp(c.attack[i], 1, 200) * rate / 1000)) : attack,
      hold: c.hold ? Math.trunc(clamp(c.hold[i], 0, 1000) * rate / 1000) : hold,
      release: c.release ? Math.max(1, Math.trunc(clamp(c.release[i], 5, 2000) * rate / 1000)) : release,
    };
  }

  // legacy: envelope and gain in whole steps with truncating division, so a small step is lost (the envelope stays above a quiet sound, the gate does not close)
  processWhole(ins, outs, from, to, keys = null) {
    const c = this.curves;
    let { attack, hold, release } = this, threshold = wholeThreshold(this.threshold), fall = Math.max(1, Math.trunc(release / 4));
    let envelope = Math.trunc(this.envelope), gain = Math.trunc(this.gain * 32768), { open } = this;
    const heard = keys ?? ins;
    for (let i = from; i < to; i++) {
      if (c) {
        const v = this.valuesAt(i, threshold / 32768, attack, hold, release);
        threshold = wholeThreshold(v.threshold); attack = v.attack; hold = v.hold; release = v.release; fall = Math.max(1, Math.trunc(release / 4));
      }
      let level = 0;
      for (let k = 0; k < heard.length; k++) level = Math.max(level, Math.abs(Math.round((heard[k][i] ?? 0) * 32768)));
      envelope = level > envelope ? level : envelope - Math.trunc(envelope / fall);
      if (envelope > threshold) open = hold;
      else if (open > 0) open--;
      const target = open > 0 || envelope > threshold ? 32768 : 0;
      gain += target > gain ? Math.max(1, Math.trunc((target - gain) / attack)) : Math.trunc((target - gain) / release);
      gain = clamp(gain, 0, 32768);
      for (let c = 0; c < ins.length; c++) outs[c][i] = ins[c][i] * (gain / 32768);
    }
    this.gain = gain / 32768; this.envelope = envelope; this.open = open;
  }
}

// the model mda: a knob turned keeps the filters and the envelope going, as the Pulse twin (TryRetune)
function mdaOf(params, old) {
  const fresh = new MdaDeEss(serverDb(params.threshold, -30), serverDb(params.frequency, 6000),
    serverDb(params.drive, 0));
  if (old) fresh.st.set(old.st);
  return fresh;
}

/** AMPLE de-esser: attenuates the band above `frequency` with a linked detector. */
export class DeesserCore {
  constructor(sampleRate, channels = 2) { this.rate = sampleRate; this.low = new Array(channels).fill(0); this.envelope = 0; this.frame = 0; this.configure({}); }

  configure(params) {
    const rate = this.rate;
    this.mda = String(params.model ?? '').trim() === 'mda' ? mdaOf(params, this.mda) : null;
    const hz = clamp(Number.parseFloat(String(params.frequency ?? '6000').replace('Hz', '')) || 6000, 2000, rate / 2 - 100);
    this.legacy = isLegacy(params);
    this.coefficient = cutoffAlpha(hz, rate);   // as on the server (de-esser version 2)
    this.threshold = exp10(clamp(serverDb(params.threshold, -30), -60, 0) / 20);
    this.ratio = clamp(Number.parseFloat(params.ratio) || 4, 1, 20);
    this.attack = Math.max(1, Math.floor(rate / 2000)); this.release = Math.max(1, Math.floor(rate / 50));
  }

  /** The frequency of the split along a curve (Hz per sample, or null): the coefficient again every 32 samples, as the server's DeEssCurved (curves step 5). */
  setCurve(hzCurve) { this.hzCurve = hzCurve; }

  /** Threshold (dB) and ratio along curves (per sample, or null), in the hundredths of the fixed values, as the server's DeEssCurved. */
  setLevelCurves(thresholdCurve, ratioCurve) { this.thresholdCurve = thresholdCurve; this.ratioCurve = ratioCurve; }

  process(ins, outs, from, to) {
    if (this.mda) {   // the mda De-ess: one mono result in each channel; its blocks of 64 frames are counted from the start of the stream
      const left = ins[0], right = ins.length > 1 ? ins[1] : ins[0];
      this.mda.process(left, right, outs[0], to - from, this.frame, from);
      const o = outs[0];
      for (let i = from; i < to; i++) o[i] = floatAll() ? o[i] : mdaDeEssShort(o[i]) / 32768;   // the 16-bit samples of the build (float-all: as the core gives them)
      for (let c = 1; c < outs.length; c++) { const d = outs[c]; for (let i = from; i < to; i++) d[i] = o[i]; }   // no view per block
      this.frame += to - from;
      return;
    }
    const low = this.low;
    while (low.length < ins.length) low.push(0);
    let envelope = this.envelope;
    for (let i = from; i < to; i++) {
      if (this.hzCurve && i % 32 === 0) this.coefficient = cutoffAlpha(clamp(this.hzCurve[Math.min(i, this.hzCurve.length - 1)], 2000, this.rate / 2 - 100), this.rate);
      if (this.thresholdCurve) { REGISTER[0] = clamp(Math.round(this.thresholdCurve[i] * 100), -6000, 0) / 2000; exp10Core(); this.threshold = REGISTER[0]; }
      if (this.ratioCurve) this.ratio = clamp(Math.round(this.ratioCurve[i] * 100), 100, 2000) / 100;
      let level = 0;
      for (let c = 0; c < ins.length; c++) {
        low[c] += this.coefficient * (ins[c][i] - low[c]);
        level = Math.max(level, Math.abs(ins[c][i] - low[c]));
      }
      let gain;
      if (this.legacy) {   // the envelope in whole 16-bit steps, as version 1.0
        const units = Math.round(level * 32768), limit = wholeThreshold(this.threshold);
        envelope += Math.trunc((units - envelope) / (units > envelope ? this.attack : this.release));
        gain = envelope > limit && envelope > 0 ? Math.trunc((limit + Math.trunc((envelope - limit) / this.ratio)) * 32768 / envelope) / 32768 : 1;
      } else {
        envelope = followSmooth(envelope, level, this.attack, this.release);
        gain = envelope > this.threshold ? (this.threshold + (envelope - this.threshold) / this.ratio) / envelope : 1;
      }
      for (let c = 0; c < ins.length; c++) outs[c][i] = low[c] + (ins[c][i] - low[c]) * gain;
    }
    this.envelope = envelope;
  }
}

/** The server's Q15 gain of a dB value (FixedAudio's table, -60..+12, in whole hundredths as GainFromCentiDb; for whole dB it is GainFromDb). */
export const gainQ15 = (db) => gainFromCentiDb(Math.round(Math.max(-60, Math.min(12, db)) * 100));

/**
 * AMPLE linked-channel look-ahead limiter, the gain path in the whole numbers of the server (Effects.cs Limit: ceiling, release and look-ahead in whole units, the wanted gain by integer
 * division, the gain released in whole 1/32768 steps, the mean over the window cut off): the integer division of the release is what made the float version recover about 20 % faster, -29 dB from the render. The sound comes out `latency` samples after it went in: the gain is the
 * running mean of the lowest wanted gain over the look-ahead window. A change of the look-ahead starts the window afresh.
 */
export class LimiterCore {
  constructor(sampleRate, channels = 2) { this.rate = sampleRate; this.channels = channels; this.params = null; this.configure({}); }

  configure(params) {
    const rate = this.rate;
    const ceilingDb = clamp(serverDb(params.ceiling, -1), -24, 0);
    this.ceiling = Math.floor(gainQ15(ceilingDb) * 32767 / 32768) / 32768;   // the ceiling in whole 16-bit steps, as a fraction of full scale
    this.release = Math.max(1, Math.trunc(clamp(serverDb(params.release, 100), 10, 1000) * rate / 1000));
    const look = Math.max(1, Math.trunc(clamp(serverDb(params.lookahead, 5), 1, 20) * rate / 1000));
    if (look !== this.look) this.reset(look);
  }

  reset(look) {
    this.look = look; this.capacity = look + 2;
    this.queueIndex = new Int32Array(this.capacity); this.queueValue = new Float64Array(this.capacity); this.floorRing = new Float64Array(look + 1);
    this.delay = Array.from({ length: this.channels }, () => new Float64Array(look));
    this.head = 0; this.tail = 0; this.previous = 32768; this.floorSum = 0; this.index = 0;
  }

  /** Samples between a sound going in and coming out. */
  get latency() { return this.look; }

  process(ins, outs, from, to, keys = null) {
    const { look, capacity, queueIndex, queueValue, floorRing } = this, ceilingPcm = this.ceiling * 32768;
    while (this.delay.length < ins.length) this.delay.push(new Float64Array(look));
    let { head, tail, previous, floorSum } = this, i = this.index;
    const heard = keys ?? ins;
    for (let n = from; n < to; n++, i++) {
      let level = 0;
      for (let k = 0; k < heard.length; k++) level = Math.max(level, Math.abs(step16((heard[k][n] ?? 0) * 32768)));
      const wanted = level > ceilingPcm ? (floatAll() ? ceilingPcm * 32768 / level : Math.floor(ceilingPcm * 32768 / level)) : 32768;
      previous = wanted < previous ? wanted : Math.min(wanted, previous + Math.max(1, floatAll() ? (32768 - previous) / this.release : Math.floor((32768 - previous) / this.release)));
      while (tail > head) {
        if (queueValue[(tail - 1) % capacity] < previous) break;
        tail--;
      }
      const slot = tail % capacity;
      queueIndex[slot] = i; queueValue[slot] = previous; tail++;
      while (head < tail && queueIndex[head % capacity] < i - look) head++;
      const floor = queueValue[head % capacity];
      floorSum += floor;
      const ring = i % floorRing.length, old = i >= look ? floorRing[(i - look) % floorRing.length] : 0;
      if (i >= look) floorSum -= old;
      const gain = (floatAll() ? floorSum / look : Math.floor(floorSum / look)) / 32768, slotIn = i % look;
      for (let c = 0; c < ins.length; c++) {
        const delayed = this.delay[c][slotIn];   // the sample that went in `look` samples ago (silence while the window fills)
        outs[c][n] = i >= look ? delayed * gain : 0;
        this.delay[c][slotIn] = ins[c][n];
      }
      floorRing[ring] = floor;
    }
    this.head = head; this.tail = tail; this.previous = previous; this.floorSum = floorSum; this.index = i;
  }
}

/**
 * AMPLE linked-channel compressor with an optional sidechain key. The detector reads the key when there is one (high-passed above `keyFilter` Hz, as on the server, compressor
 * version 6) and the program itself otherwise; the gain applies to the program. process(ins, outs, from, to, keys): keys is an array of channels or null.
 */
export class CompressorCore {
  constructor(sampleRate) { this.rate = sampleRate; this.keyRate = sampleRate; this.envelope = 0; this.low = []; this.configure({}); }

  configure(params) {
    const rate = this.rate;
    this.threshold = exp10(clamp(serverDb(params.threshold, -18), -60, 0) / 20);
    this.ratio = clamp(readNumber(params.ratio, 4, /db|ms|hz/gi), 1, 20);
    this.attack = Math.max(1, Math.trunc(clamp(readNumber(params.attack, 10, /db|ms|hz/gi), 1, 500) * rate / 1000));
    this.release = Math.max(1, Math.trunc(clamp(readNumber(params.release, 120, /db|ms|hz/gi), 5, 2000) * rate / 1000));
    this.makeup = exp10(clamp(serverDb(params.makeup, 0), 0, 12) / 20);
    this.legacy = String(params.envelope ?? '').replace(/"/g, '') === 'legacy';   // compressor 1.0 (server: Envelopes)
    this.keyHz = clamp(readNumber(params.keyFilter, 0, /db|ms|hz/gi), 0, 8000);
    this.alpha = cutoffAlpha(this.keyHz, this.keyRate);
    this.curves = null;   // { ratio, attack (ms), release (ms), makeup (dB) } per sample, set by the offline preview for a curve on them
  }

  /** The sample rate of the key when it differs from the program (the filter then follows the key's own rate, as the offline render always did). */
  setKeyRate(rate) { this.keyRate = rate; this.alpha = cutoffAlpha(this.keyHz, rate); }

  /** limits: the threshold of every sample as the server's whole 1/32767 limit (an automated threshold; see thresholdLimits in clientside-compressor.mjs), indexed like the samples. */
  process(ins, outs, from, to, keys = null, limits = null) {
    let envelope = this.envelope;
    const low = this.low, filtered = keys && this.keyHz > 0;
    while (keys && low.length < keys.length) low.push(0);
    for (let i = from; i < to; i++) {
      let level = 0;
      if (keys) {
        for (let c = 0; c < keys.length; c++) {
          const key = keys[c];
          if (i >= key.length) continue;
          let value = key[i];
          if (filtered) { low[c] += this.alpha * (value - low[c]); value = Math.fround(value - Math.fround(low[c])); }   // the offline filter stored float32 samples
          level = Math.max(level, Math.abs(value));
        }
      } else for (const channel of ins) level = Math.max(level, Math.abs(channel[i]));
      // legacy: the server of version 1.0 keeps the envelope in whole 16-bit steps and divides with truncation: a step smaller than the attack or release time in samples is lost, so the
      // envelope stops that far from the level (about -12 dBFS on the way down at a 180 ms release) and the compression is held. Float math here made the live sound 2.3 dB louder.
      const c = this.curves;
      const attackNow = c?.attack ? Math.max(1, Math.trunc(c.attack[i] * this.rate / 1000)) : this.attack;
      const releaseNow = c?.release ? Math.max(1, Math.trunc(c.release[i] * this.rate / 1000)) : this.release;
      const units = step16(level * 32768), step = (units - envelope) / (units > envelope ? attackNow : releaseNow);
      envelope += this.legacy ? Math.trunc(step) : step;   // precise (1.1): nothing is lost
      const heard = floatAll() ? envelope : Math.floor(envelope);
      const limit = limits ? limits[i] : Math.trunc(this.threshold * 32767);
      const ratioNow = c?.ratio ? c.ratio[i] : this.ratio;
      const gain = heard > limit && heard > 0
        ? (floatAll() ? (limit + (heard - limit) / ratioNow) / heard : Math.trunc((limit + Math.trunc((heard - limit) / ratioNow)) * 32768 / heard) / 32768) : 1;
      const makeupNow = c?.makeup ? (REGISTER[0] = c.makeup[i] / 20, exp10Core(), REGISTER[0]) : this.makeup;
      for (let ch = 0; ch < ins.length; ch++) outs[ch][i] = ins[ch][i] * gain * makeupNow;
    }
    this.envelope = envelope;
  }
}

/** Builds the core of a block type, or null. */
export function dynamicsCore(kind, sampleRate, channels = 2) {
  if (kind === 'gate') return new GateCore(sampleRate);
  if (kind === 'deesser') return new DeesserCore(sampleRate, channels);
  if (kind === 'limiter') return new LimiterCore(sampleRate, channels);
  if (kind === 'compressor') return new CompressorCore(sampleRate);
  if (kind === 'repsycho') return new RePsychoCore();   // the pitch block with method repsycho (mda RePsycho!)
  return null;
}
