// The modal block as a live stream (plan/pulse-live P8; twin of src/Ample.Audio/Streaming/ModalStream.cs): the module steps a block of 16 samples at
// 32 kHz when the resampler needs it (ModalModule of modal-core.mjs, the stepper the browser render runs), the windowed sinc reads a small ring, then
// the low cut and the gain, and each sample is the take's 16-bit value / 32768. Fed the notes of a take it gives the samples of renderModal + toInt16
// bit for bit; live notes (noteOn/noteOff) join at the next module block; knobs of the same model, voices, legato and serial reach the sounding voices.
// @ample:modal
import { ModalModule, moduleLength, lowCutStage, LOW_CUT_Q, roundClip16 } from './modal-core.mjs';
import { tableOf, sampleAt, lastTap } from './mutable-resampler.mjs';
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

  // one stage of the low cut for one sample (highPass of modal-core.mjs)
  stage(s, channel, x) {
    const [b0, b1, a1, a2] = this.stages[s], st = this.filter, o = (s * 2 + channel) * 4;
    const y = b0 * x + b1 * st[o] + b0 * st[o + 1] - a1 * st[o + 2] - a2 * st[o + 3];
    st[o + 1] = st[o]; st[o] = x; st[o + 3] = st[o + 2]; st[o + 2] = y;
    return Math.fround(y);
  }

  read(ring, n) {
    if (!this.table) return n < this.moduleLength ? ring[n & MASK] : 0;
    return sampleAt(this.table, ring, MASK, this.moduleLength, n, 32000, this.rate);
  }

  /** The next `frames` samples into `outL` and `outR` (-1..1, each the take's 16-bit value / 32768). */
  render(outL, outR, frames) {
    const m = this.module;
    for (let f = 0; f < frames; f++, this.position++) {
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
      let l = this.read(this.left, n), r = this.read(this.right, n);
      for (let s = 0; s < this.stages.length; s++) { l = this.stage(s, 0, l); r = this.stage(s, 1, r); }
      outL[f] = roundClip16(l * this.gain) / 32768;
      outR[f] = roundClip16(r * this.gain) / 32768;
    }
  }
}
