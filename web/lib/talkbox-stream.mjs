// The live talkbox (twin of TalkBoxStream in StreamingTalkBox.cs): the carrier is the chain, the voice comes in on the second input at the same moment, and
// both run through TalkboxMachine (clientside-talkbox.mjs), the stepper of the browser render, one sample at a time. The level of the voice:
// - level raw: the voice as it is (the same samples as the browser render);
// - level matched with a measured gain (matchGain over the whole take of the modulator, which the live chain has): the same samples as the browser render;
// - level matched without one (a voice that is not a take): an estimate from the voice heard so far (LevelEstimate), an approximation.
// Every buffer is made in the constructor: the worklet (talkbox-worklet.mjs) allocates nothing while it plays. @ample:talkbox
import { TalkboxMachine, talkboxSettings, TALKBOX_TARGET_RMS } from './clientside-talkbox.mjs';
import { exp } from './engine-math.mjs';

/** The gain matchVoice gives the whole voice (TalkBox.MatchGain), or null for a silent voice. `voice` is mono, -1..1. */
export function matchGain(voice, rate) {
  const block = Math.max(1, Math.floor(rate / 50)), means = [];
  for (let from = 0; from < voice.length; from += block) {
    const end = Math.min(voice.length, from + block);
    let sum = 0;
    for (let i = from; i < end; i++) sum += voice[i] * voice[i];
    means.push(sum / (end - from));
  }
  let loudest = 0;
  for (const m of means) if (m > loudest) loudest = m;
  if (loudest <= 1e-12) return null;
  const active = means.filter((m) => m >= loudest * 1e-3).sort((a, b) => a - b);
  return Math.fround(Math.min(1000, TALKBOX_TARGET_RMS / Math.sqrt(active[Math.floor(active.length / 2)])));
}

/** The mono voice of a take ({ channels }) as the talkbox reads it: the average of its channels. */
export function voiceOf(channels) {
  const frames = channels[0]?.length || 0, mono = new Float32Array(frames);
  for (let i = 0; i < frames; i++) { let m = 0; for (const c of channels) m += c[i]; mono[i] = m / channels.length; }
  return mono;
}

const WINDOW = 500;   // blocks of 20 ms: ten seconds
const ONE = new Float64Array(1);   // the sample of LevelEstimate.step

/**
 * A causal estimate of the level matchVoice brings a voice to (twin of StreamingEffects.LevelEstimate): the same rule over the 20 ms blocks heard so far
 * (at most the last ten seconds), moving to a new value over 10 ms. An approximation: it follows the level of the recent past, not of the whole take.
 */
export class LevelEstimate {
  constructor(rate) {
    this.block = Math.max(1, Math.floor(rate / 50));
    this.means = new Float64Array(WINDOW); this.sorted = new Float64Array(WINDOW);
    this.smooth = 1 - exp(-1 / (0.01 * rate));   // the engine's own maths, as LevelEstimate (#2515)
    this.reset();
  }
  reset() { this.count = 0; this.next = 0; this.filled = 0; this.sum = 0; this.target = 1; this.gain = 1; }
  // sets the target (a field, not a return value: a double returned by a call that is not inlined is a new object)
  aim(loudest, average) { if (loudest > 1e-12 && average > 0) this.target = Math.min(1000, TALKBOX_TARGET_RMS / Math.sqrt(average)); else this.target = this.gain; }
  aimAtWindow() {
    let loudest = 0;
    for (let i = 0; i < this.filled; i++) if (this.means[i] > loudest) loudest = this.means[i];
    let n = 0;
    const sorted = this.sorted;
    for (let i = 0; i < this.filled; i++) {
      const m = this.means[i];
      if (m < loudest * 1e-3) continue;
      let j = n++;
      while (j > 0 && sorted[j - 1] > m) { sorted[j] = sorted[j - 1]; j--; }   // an insertion sort in place: no view, no allocation
      sorted[j] = m;
    }
    this.aim(loudest, n === 0 ? 0 : sorted[n >> 1]);
  }
  // one sample of buf, in place (#2744: a number passed to or from a call that V8 does not inline is a box)
  stepAt(buf, i) {
    const v = buf[i];
    this.sum += v * v;
    if (++this.count === this.block) {
      this.means[this.next] = this.sum / this.block;
      this.next = (this.next + 1) % WINDOW;
      this.filled = Math.min(WINDOW, this.filled + 1);
      this.count = 0; this.sum = 0;
      this.aimAtWindow();
    } else if (this.filled === 0 && (this.count & 63) === 0) {
      this.aim(this.sum / this.count, this.sum / this.count);   // the first block, as far as it was heard
    }
    this.gain += (this.target - this.gain) * this.smooth;
    buf[i] = Math.fround(v * this.gain);
  }
  /** One sample in, the sample at the level out (for a caller off the audio thread). */
  step(v) { ONE[0] = v; this.stepAt(ONE, 0); return ONE[0]; }
  /** stepAt() over the first `n` samples of a Float32Array, in place. */
  run(buf, n) { for (let i = 0; i < n; i++) this.stepAt(buf, i); }
}

/** The limit of limitVoice one sample at a time (it looks at no sample ahead). */
class VoiceLimit {
  constructor(rate, ceilingDb, m) { this.ceiling = TALKBOX_TARGET_RMS * m.pow(10, ceilingDb / 20); this.back = 1 - m.exp(-1 / (0.03 * rate)); this.gain = 1; }
  reset() { this.gain = 1; }
  // one sample of buf, in place (#2744: no number into or out of the call)
  stepAt(buf, i) {
    const v = buf[i], a = Math.abs(v), want = a > this.ceiling ? this.ceiling / a : 1;
    this.gain = want < this.gain ? want : this.gain + (want - this.gain) * this.back;
    buf[i] = Math.fround(v * this.gain);
  }
  run(buf, n) { for (let i = 0; i < n; i++) this.stepAt(buf, i); }
}

export class TalkboxStream {
  /**
   * @param {number} rate the sample rate
   * @param {object} params the block's parameter texts
   * @param {number|null|undefined} voiceGain the measured gain of the whole voice (matchGain), null for a silent voice, undefined when it is not known
   */
  constructor(rate, params, voiceGain = undefined) {
    this.rate = rate;
    this.voice = new Float32Array(128);
    this.configure(params, voiceGain);
  }
  configure(params, voiceGain = this.voiceGain) {
    const s = talkboxSettings(params);
    this.s = s; this.voiceGain = voiceGain;
    this.machines = [new TalkboxMachine(this.rate, s), new TalkboxMachine(this.rate, s)];
    this.limit = s.limit ? new VoiceLimit(this.rate, s.ceiling, s.math) : null;
    this.level = s.level === 'raw' || voiceGain !== undefined ? null : new LevelEstimate(this.rate);
    this.gain = s.level === 'raw' ? 1 : voiceGain ?? 1;
  }
  /** Whether every sample is the browser render's (the level is raw or measured). */
  get exact() { return this.level === null; }
  reset() { for (const m of this.machines) m.reset(); this.limit?.reset(); this.level?.reset(); }
  /** Processes `frames` samples: carriers in `inL`/`inR` (inR may be inL), the voice in `voice` (mono), the result into `outL`/`outR`. */
  process(inL, inR, voice, outL, outR, frames) {
    const s = this.s;
    if (s.enabled === 'off') { outL.set(inL.subarray(0, frames)); outR.set(inR.subarray(0, frames)); return; }
    if (this.voice.length < frames) this.voice = new Float32Array(frames);   // only when a block is longer than any before
    const v = this.voice;   // a Float32Array, as the render keeps the voice
    if (voice) for (let i = 0; i < frames; i++) v[i] = voice[i]; else v.fill(0, 0, frames);
    if (this.level) this.level.run(v, frames); else if (this.gain !== 1) { const g = this.gain; for (let i = 0; i < frames; i++) v[i] *= g; }
    if (this.limit) this.limit.run(v, frames);
    const a = this.machines[0], b = this.machines[1];
    if (s.swap) { a.block(inL, v, outL, 0, frames); b.block(inR, v, outR, 0, frames); } else { a.block(v, inL, outL, 0, frames); b.block(v, inR, outR, 0, frames); }
    if (s.gain !== 0) { const factor = a.factor; for (let i = 0; i < frames; i++) { outL[i] *= factor; outR[i] *= factor; } }   // as the render: the sample, then the gain
  }

}
