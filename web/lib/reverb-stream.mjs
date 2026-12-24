// The room of the server, one sample at a time: the core that both the offline render (clientside-reverb.mjs) and the live AudioWorklet (reverb-worklet.mjs) run, so the preview
// you hear while a knob moves is the same sound as the render, sample for sample (the pattern of the Delay Llama). The input loses its lows (160 Hz), eight damped combs ring in
// parallel and four all-passes smooth the tail; the dry sound stays and mix sets the level of the room. Integer arithmetic like the server (Effects.cs Reverb).
// precise (the default) carries 16 extra bits as the server does; rounding legacy is version 1.0, in whole 16-bit steps (every value stays below 2^53, so it is exact).
import { cutoffCoefficient } from './one-pole.mjs';
import { floatAll } from './float-all.mjs';

// The comb and all-pass lengths of the classic Freeverb (samples at 44.1 kHz); the right channel is a little longer.
const COMBS = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], ALLPASSES = [556, 441, 341, 225], SPREAD = 23, DAMPING = 9830;
const MAX_SIZE_FACTOR = (60 + 100) / 110;
/** How many samples a comb keeps one length when the size follows a curve, and fades to the next in (twin of AudioEffects.RoomFade). */
export const ROOM_FADE = 512;
// the length of a comb for a size in hundredths of a percent, whole samples (twin of AudioEffects.CombLength)
const combLength = (base, rate, size) => Math.max(1, Math.floor(base * rate * (6000 + size) / (44100 * 11000)));

const clamp = (input, minimum, maximum) => Math.max(minimum, Math.min(maximum, input));
const value = (input, fallback) => { const parsed = Number.parseFloat(input); return Number.isFinite(parsed) ? parsed : fallback; };
// the server keeps the decimals of a value to hundredths
const hundredths = (input) => Math.round(input * 100) / 100;
const inputPcm = (input) => Math.round(clamp(input * (input < 0 ? 32768 : 32767), -32768, 32767));

/** One channel of the room. channel 1 (the right) has slightly longer lines. */
export class ReverbStream {
  constructor(sampleRate, channel = 0) {
    this.rate = sampleRate; this.spread = channel === 1 ? SPREAD : 0; this.in = 0; this.out = 0;
    this.low = cutoffCoefficient(160, sampleRate); this.state = 0; this.unit = 65536;
    // the rings are allocated for the largest room, so size can change while it runs (the line is just read shorter or longer)
    this.combs = COMBS.map(() => ({ ring: null, length: 1, at: 0, store: 0 }));
    COMBS.forEach((base, k) => { this.combs[k].ring = new Float64Array(Math.ceil((base + this.spread) * sampleRate * MAX_SIZE_FACTOR / 44100) + 2); });
    this.allpasses = ALLPASSES.map((base) => { const length = Math.max(1, Math.trunc((base + this.spread) * sampleRate / 44100)); return { ring: new Float64Array(length), length, at: 0 }; });
    this.configure({});
  }

  /** Takes size (1..100), decay (0..95) and mix (0..100) from the block's parameters (text or numbers). */
  configure(params) {
    const unit = String(params.rounding ?? '').replace(/"/g, '') === 'legacy' ? 1 : 65536;
    if (unit !== this.unit) { this.unit = unit; this.reset(); }
    const size = hundredths(clamp(value(params.size, 50), 1, 100)), decay = hundredths(clamp(value(params.decay, 60), 0, 95));
    this.mix = hundredths(clamp(value(params.mix, 25), 0, 100));
    this.feedback = 22938 + Math.trunc(9175 * decay / 95);
    const g = this.feedback / 32768;
    this.gain = Math.round(32768 * Math.sqrt(0.5 * (1 - (g * g)) / COMBS.length));
    COMBS.forEach((base, k) => {
      const comb = this.combs[k], length = Math.max(1, Math.trunc((base + this.spread) * this.rate * (60 + size) / (44100 * 110)));
      if (length !== comb.length) { comb.length = length; if (comb.at >= length) comb.at = 0; }
    });
  }

  /**
   * Forgets the sound that was in the room (rings, damping and the low-cut), as a room that was never fed:
   * a bypassed live reverb calls it when it stops computing, so waking it up does not play old sound.
   */
  reset() {
    this.state = 0;
    for (const comb of this.combs) { comb.ring.fill(0); comb.at = 0; comb.store = 0; }
    for (const allpass of this.allpasses) { allpass.ring.fill(0); allpass.at = 0; }
  }

  /**
   * Curves step 9: the room follows a size and/or a decay curve (percent per sample, or null for the configured value), as AudioEffects.ReverbCurved, sample for sample:
   * the decay sets the feedback every sample, the size the length of each comb at the start of every ROOM_FADE samples, and a comb whose length changed fades from its old
   * tap to the new one. Call it once before the first processCurved; it starts the room empty.
   */
  useCurves(sizes, decays, params) {
    this.reset();
    const decay = Math.round(clamp(value(params.decay, 60), 0, 95) * 100), size = Math.round(clamp(value(params.size, 50), 1, 100) * 100);
    this.curved = { sizes, decays, fixedSize: size, fixedDecay: decay, lastDecay: -1, write: 0, fade: 0, taps: COMBS.map(() => 0), next: COMBS.map(() => 0), i: 0 };
  }

  /** One sample in (-1..1), one sample out, on the curves of useCurves. */
  processCurved(input) {
    const c = this.curved, i = c.i++;
    const at = (curve, fallback, min, max) => (curve ? Math.max(min, Math.min(max, Math.round(curve[Math.min(i, curve.length - 1)] * 100))) : fallback);
    const size = at(c.sizes, c.fixedSize, 100, 10000), decay = at(c.decays, c.fixedDecay, 0, 9500);
    if (decay !== c.lastDecay) {
      c.lastDecay = decay;
      this.feedback = 22938 + Math.floor(9175 * decay / 9500);
      const g = this.feedback / 32768;
      this.gain = Math.round(32768 * Math.sqrt(0.5 * (1 - (g * g)) / COMBS.length));
    }
    if (i % ROOM_FADE === 0) {
      COMBS.forEach((base, k) => { const length = combLength(base + this.spread, this.rate, size); c.taps[k] = i === 0 ? length : c.next[k]; c.next[k] = length; });
      c.fade = 0;
    }
    if (floatAll()) return this.curvedFloat(input, c, i);
    const pcm = inputPcm(input), raised = pcm * this.unit;
    this.state += Math.floor(this.low * (raised - this.state) / 32768);
    const feed = Math.floor((raised - this.state) * this.gain / 32768);
    let wet = 0;
    this.combs.forEach((comb, k) => {
      const ring = comb.ring, n = ring.length;
      let delayed = ring[(c.write - c.taps[k] + n) % n];
      if (c.next[k] !== c.taps[k]) delayed += Math.floor((ring[(c.write - c.next[k] + n) % n] - delayed) * c.fade / ROOM_FADE);
      comb.store = Math.floor(((delayed * (32768 - DAMPING)) + (comb.store * DAMPING)) / 32768);
      ring[c.write % n] = feed + Math.floor(comb.store * this.feedback / 32768);
      wet += delayed;
    });
    c.write++; c.fade++;
    for (const allpass of this.allpasses) {
      const delayed = allpass.ring[allpass.at], current = wet;
      wet = delayed - current;
      allpass.ring[allpass.at] = current + Math.floor(delayed / 2);
      allpass.at = allpass.at + 1 === allpass.length ? 0 : allpass.at + 1;
    }
    if (this.unit > 1) wet = Math.floor((wet + this.unit / 2) / this.unit);
    const sample = clamp(pcm + Math.trunc(wet * this.mix / 100), -32768, 32767);
    return sample < 0 ? sample / 32768 : sample / 32767;
  }

  // ample 3 (ReverbCurvedD): doubles of the 16-bit scale, the Q15 numbers divided by 32768, nothing rounded or clamped
  curvedFloat(input, c, i) {
    const x = input * 32768, damping = DAMPING / 32768, feedback = this.feedback / 32768;
    this.state += (this.low / 32768) * (x - this.state);
    const feed = (x - this.state) * (this.gain / 32768);
    let wet = 0;
    this.combs.forEach((comb, k) => {
      const ring = comb.ring, n = ring.length;
      let delayed = ring[(c.write - c.taps[k] + n) % n];
      if (c.next[k] !== c.taps[k]) delayed += (ring[(c.write - c.next[k] + n) % n] - delayed) * c.fade / ROOM_FADE;
      comb.store = delayed * (1 - damping) + comb.store * damping;
      ring[c.write % n] = feed + comb.store * feedback;
      wet += delayed;
    });
    c.write++; c.fade++;
    for (const allpass of this.allpasses) {
      const delayed = allpass.ring[allpass.at], current = wet;
      wet = delayed - current;
      allpass.ring[allpass.at] = current + delayed * 0.5;
      allpass.at = allpass.at + 1 === allpass.length ? 0 : allpass.at + 1;
    }
    return (x + wet * Math.round(this.mix * 100) / 10000) / 32768;
  }

  /** One sample in (-1..1), one sample out. */
  process(input) { this.in = input; this.run(); return this.out; }

  // ample 3 (ReverbD): the same combs and all-passes in doubles of the 16-bit scale; from this.in to this.out, as run() (a number in and one out were 32 bytes a sample)
  plainFloat() {
    const x = this.in * 32768, damping = DAMPING / 32768, feedback = this.feedback / 32768;
    this.state += (this.low / 32768) * (x - this.state);
    const feed = (x - this.state) * (this.gain / 32768);
    let wet = 0;
    for (const comb of this.combs) {
      const delayed = comb.ring[comb.at];
      comb.store = delayed * (1 - damping) + comb.store * damping;
      comb.ring[comb.at] = feed + comb.store * feedback;
      wet += delayed;
      comb.at = comb.at + 1 === comb.length ? 0 : comb.at + 1;
    }
    for (const allpass of this.allpasses) {
      const delayed = allpass.ring[allpass.at], current = wet;
      wet = delayed - current;
      allpass.ring[allpass.at] = current + delayed * 0.5;
      allpass.at = allpass.at + 1 === allpass.length ? 0 : allpass.at + 1;
    }
    this.out = (x + wet * Math.round(this.mix * 100) / 10000) / 32768;
  }

  /** process() with the sample in this.in and the result in this.out: the worklet's per-sample call passes and returns no number, so none is boxed (#2744). */
  run() {
    if (floatAll()) { this.plainFloat(); return; }
    const pcm = inputPcm(this.in);
    const raised = pcm * this.unit;
    this.state += Math.floor(this.low * (raised - this.state) / 32768);
    const feed = Math.floor((raised - this.state) * this.gain / 32768);
    let wet = 0;
    for (const comb of this.combs) {
      const delayed = comb.ring[comb.at];
      comb.store = Math.floor(((delayed * (32768 - DAMPING)) + (comb.store * DAMPING)) / 32768);
      comb.ring[comb.at] = feed + Math.floor(comb.store * this.feedback / 32768);
      wet += delayed;
      comb.at = comb.at + 1 === comb.length ? 0 : comb.at + 1;
    }
    for (const allpass of this.allpasses) {
      const delayed = allpass.ring[allpass.at], current = wet;
      wet = delayed - current;
      allpass.ring[allpass.at] = current + Math.floor(delayed / 2);
      allpass.at = allpass.at + 1 === allpass.length ? 0 : allpass.at + 1;
    }
    if (this.unit > 1) wet = Math.floor((wet + this.unit / 2) / this.unit);
    const sample = clamp(pcm + Math.trunc(wet * this.mix / 100), -32768, 32767);
    this.out = sample < 0 ? sample / 32768 : sample / 32767;
  }
}
