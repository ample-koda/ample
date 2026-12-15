// The modal block as a live stream (plan/pulse-live P8; twin of src/Ample.Audio/Streaming/ModalStream.cs): the module steps a block of 16 samples at
// 32 kHz when the resampler needs it (ModalModule of modal-core.mjs, the stepper the browser render runs), the windowed sinc reads a small ring, then
// the low cut and the gain, and each sample is the take's 16-bit value / 32768. Fed the notes of a take it gives the samples of renderModal + toInt16
// bit for bit; live notes (noteOn/noteOff) join at the next module block; knobs of the same model, voices, legato and serial reach the sounding voices.
// @ample:modal
import { ModalModule, moduleLength, lowCutStage, LOW_CUT_Q } from './modal-core.mjs';
import { tableOf, lastTap, HALF_WIDTH, PHASES } from './mutable-resampler.mjs';
import { BLOCK_SIZE } from './modal-voice.mjs';

const RING = 128, MASK = RING - 1;

export class ModalStream {
  /**
   * @param {number} rate the output rate
   * @param {object} knobs knobsOf(...) of the block
   * @param {number|bigint} seed the block's seed
   * @param {number} gain gainFactor(...) of the block
   * @param {Array} notes the notes of a take ({ start, held, pitch, velocity } in frames at `rate`), or [] for live notes only
   * @param {number} length the frames to play (the take's length; Infinity for a live voice)
   */
  constructor(rate, knobs, seed, gain, notes = [], length = Infinity) {
    this.rate = rate;
    this.seed = seed;
    this.notes = notes;
    this.length = length;
    // a live voice has no end: the module runs as long as it is asked (2^31 samples at 32 kHz is 18 hours)
    this.moduleLength = Number.isFinite(length) ? moduleLength(length, rate) : 2 ** 31 - 1;
    this.table = rate === 32000 ? null : tableOf(32000, rate);
    this.position = 0;
    this.left = new Float32Array(RING);
    this.right = new Float32Array(RING);
    this.blockL = new Float32Array(BLOCK_SIZE);
    this.blockR = new Float32Array(BLOCK_SIZE);
    this.io = new Float64Array(2);
    this.apply(knobs, gain, true);
  }

  // the knobs: the same shape retunes the module that plays, another shape makes a new module at the place (the old voices stop)
  apply(knobs, gain, fresh = false) {
    this.knobs = knobs;
    this.gain = gain;
    this.stages = knobs.lowCut > 0 ? LOW_CUT_Q.map((q) => lowCutStage(knobs.lowCut, q, this.rate)) : [];
    if (!fresh && this.module.sameShape(knobs)) { this.module.retune(knobs); return; }
    this.module = new ModalModule(knobs, this.notes, this.rate, this.seed, this.moduleLength);
    this.filter = new Float64Array(16);
    if (!fresh) {
      this.left.fill(0);
      this.right.fill(0);
      this.module.startAt(Math.max(0, Math.floor((this.position * 32000) / this.rate) - 15));
    }
  }

  /** New knobs (and gain) while it plays. */
  settings(knobs, gain) { this.apply(knobs, gain); }

  /** A live note now (struck at the next module block). */
  noteOn(pitch, velocity = 96) { this.module.liveNote(Math.max(0, Math.min(127, pitch)), Math.max(1, Math.min(127, velocity))); }

  /** Lets go of a live note. */
  noteOff(pitch) { this.module.liveNote(Math.max(0, Math.min(127, pitch)), 0); }

  /** Lets go of every live note. */
  allOff() { for (let p = 0; p < 128; p++) if (this.module.playing.includes(-2 - p)) this.module.liveNote(p, 0); }

  // one stage of the low cut on io[channel] (highPass of modal-core.mjs); in place, so no number goes into or out of a call (#2744)
  stage(s, channel) {
    const k = this.stages[s], st = this.filter, o = (s * 2 + channel) * 4, io = this.io, x = io[channel];
    const y = k[0] * x + k[1] * st[o] + k[0] * st[o + 1] - k[2] * st[o + 2] - k[3] * st[o + 3];
    st[o + 1] = st[o]; st[o] = x; st[o + 3] = st[o + 2]; st[o + 2] = y;
    io[channel] = Math.fround(y);
  }

  // io[0] and io[1]: sample n of the left and right rings at the output rate (sampleAt of mutable-resampler.mjs written out for both, the same taps
  // and sums in the same order; a number given back from a call is a box, #2744)
  read(n) {
    const io = this.io, left = this.left, right = this.right;
    if (!this.table) { const inside = n < this.moduleLength; io[0] = inside ? left[n & MASK] : 0; io[1] = inside ? right[n & MASK] : 0; return; }
    const t = this.table, rate = this.rate, length = this.moduleLength, taps = 2 * HALF_WIDTH, position = n * 32000;
    const index = Math.floor(position / rate);
    const fraction = ((position % rate) / rate) * PHASES;
    const phase = Math.trunc(fraction), between = fraction - phase;
    const a = phase * taps, b = Math.min(phase + 1, PHASES) * taps;
    let l = 0, r = 0;
    for (let i = 0; i < taps; i++) {
      const at = index - HALF_WIDTH + 1 + i;
      if (at < 0 || at >= length) continue;
      const w = t[a + i] + ((t[b + i] - t[a + i]) * between);
      l += left[at & MASK] * w;
      r += right[at & MASK] * w;
    }
    io[0] = Math.fround(l); io[1] = Math.fround(r);
  }

  /** The next `frames` samples into `outL` and `outR` (-1..1, each the take's 16-bit value / 32768). */
  render(outL, outR, frames, at = 0) {   // at: the first index of outL and outR written (the worklet's place in its block, no subarray, #2744)
    const m = this.module;
    for (let f = at; f < at + frames; f++, this.position++) {
      const n = this.position;
      if (n >= this.length) { outL[f] = 0; outR[f] = 0; continue; }
      const last = this.table ? lastTap(n, 32000, this.rate) : n;
      while (m.position <= last && !m.done) {
        const start = m.position, count = m.step(this.blockL, this.blockR);
        for (let i = 0; i < count; i++) {
          this.left[(start + i) & MASK] = this.blockL[i];
          this.right[(start + i) & MASK] = this.blockR[i];
        }
      }
      this.read(n);
      for (let s = 0; s < this.stages.length; s++) { this.stage(s, 0); this.stage(s, 1); }
      // roundClip16 of modal-core.mjs written out for both
      const io = this.io, xl = io[0] * this.gain, xr = io[1] * this.gain;
      let rl = Math.trunc(xl), rr = Math.trunc(xr);
      if (Math.abs(xl - rl) >= 0.5) rl += Math.sign(xl);
      if (Math.abs(xr - rr) >= 0.5) rr += Math.sign(xr);
      outL[f] = Math.max(-32768, Math.min(32767, rl)) / 32768;
      outR[f] = Math.max(-32768, Math.min(32767, rr)) / 32768;
    }
  }
}
