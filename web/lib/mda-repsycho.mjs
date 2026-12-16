// The mda RePsycho! (Paul Kellett, MIT; elk-audio/mda-vst2), the method repsycho of the pitch block: twin of MdaRePsycho.cs, step for step in 32-bit
// floats (Math.fround after every float operation of the original, doubles where it works in doubles), so the samples are those of the build and of
// the compiled original. The value a chunk fades in from is cleared at the start of every 64 frames of the take, as the original's host blocks do.
// Nothing is allocated in process(). @ample:pitch
import { exp10 } from './deterministic-math.mjs';
import { serverDb } from './server-int.mjs';

import { floatAll } from './float-all.mjs';
const f = Math.fround;
/** The host block of the original. */
export const MDA_REPSYCHO_BLOCK = 64;
/** The longest chunk in samples (the original's buffer). */
export const MDA_REPSYCHO_SIZE = 22050;
const SIZE = MDA_REPSYCHO_SIZE;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const X = 0, X2 = 1, XX = 2, XX2 = 3, GAIN = 4;

/** The knobs of the original (0..1) for AMPLE's values, as MdaRePsycho.Knobs. */
export function repsychoKnobs(semitones, decayPercent, thresholdDb, holdMs, mixPercent) {
  const s = clamp(semitones, -24, 0), whole = Math.ceil(s);
  return {
    p3: whole >= 0 ? 1 : f((whole + 24 + 0.5) / 24),
    p6: f(1 + (s - whole)),
    p2: f(clamp(decayPercent, -50, 50) / 100 + 0.5),
    p1: f((clamp(thresholdDb, -30, 0) + 30) / 30),
    p5: f(clamp((holdMs * 44.1 - 441) / 11025, 0, 1)),
    p4: f(clamp(mixPercent, 0, 100) / 100),
  };
}

export class MdaRePsycho {
  constructor(semitones, decayPercent, thresholdDb, holdMs, mixPercent, highQuality) {
    const k = repsychoKnobs(semitones, decayPercent, thresholdDb, holdMs, mixPercent);
    this.high = Boolean(highQuality);
    this.hold = 441 + Math.trunc(0.5 * SIZE * k.p5);
    this.threshold = f(exp10(1.5 * k.p1 - 1.5));
    const e = k.p2 - 0.5, e5 = e * e * e * e * e;
    this.envelope = k.p2 > 0.5 ? f(1 + 0.003 * e5) : f(1 + 0.025 * e5);
    const t = f(((Math.trunc(k.p3 * 24) - 24) + (k.p6 - 1)) / 24);
    this.tune = f(exp10(0.60206 * t));
    this.wet = f(0.5 * Math.sqrt(k.p4));
    this.dry = f(Math.sqrt(1 - k.p4));
    if (this.high) this.wet = f(this.wet * 2);
    // +1: with tune 0 the original reads one float past its buffer (times 0); here that float is always 0
    this.buffer = new Float32Array(SIZE + 1); this.buffer2 = new Float32Array(SIZE + 1);
    this.st = new Float32Array(5);
    this.time = SIZE + 1;
  }

  /** Takes the state of another (a knob was turned): the recorded chunk, its place, the gain and the crossfade values go on. */
  continueFrom(old) { this.buffer.set(old.buffer); this.buffer2.set(old.buffer2); this.st.set(old.st); this.time = old.time; }

  reset() { this.buffer.fill(0); this.buffer2.fill(0); this.st.fill(0); this.time = SIZE + 1; }

  /** Runs `count` frames from index `from`; takeFrame is the frame of the take of index `from`. Right may be left (a mono sound). */
  process(left, right, outL, outR, count, takeFrame, from = 0) {
    const st = this.st, b1 = this.buffer, b2 = this.buffer2, tune = this.tune, thr = this.threshold, hold = this.hold, env = this.envelope;
    const wet = this.wet, dry = this.dry, high = this.high;
    let time = this.time;
    for (let i = from; i < from + count; i++) {
      if ((takeFrame + i - from) % MDA_REPSYCHO_BLOCK === 0) { st[X] = 0; st[X2] = 0; }   // the locals of processReplacing start at 0 per host block
      const a = left[i], b = right[i];
      if (f(a + b) > thr && time > hold) { st[GAIN] = 1; time = 0; }
      const ti = time;
      if (ti < SIZE) {
        if (high) {
          b1[ti] = a; b2[ti] = b;
          if (ti < 80) {
            if (ti === 0) { st[XX] = st[X]; st[XX2] = st[X2]; }
            const at = Math.trunc(f(ti * tune));
            st[X] = f(st[XX] * (1 - 0.0125 * ti) + b1[at] * 0.0125 * ti);
            st[X2] = f(st[XX2] * (1 - 0.0125 * ti) + b2[at] * 0.0125 * ti);
          } else {
            let it1 = f(ti * tune);
            const of1 = Math.trunc(it1), of2 = of1 + 1;
            it1 = f(it1 - of1);
            const it2 = f(1 - it1);
            st[X] = f(f(it2 * b1[of1]) + f(it1 * b1[of2]));
            st[X2] = f(f(it2 * b2[of1]) + f(it1 * b2[of2]));
          }
        } else {
          b1[ti] = f(a + b);
          if (ti < 80) {
            if (ti === 0) st[XX] = st[X];
            st[X] = f(st[XX] * (1 - 0.0125 * ti) + b1[Math.trunc(f(ti * tune))] * 0.0125 * ti);
          } else {
            st[X] = b1[Math.trunc(f(ti * tune))];
          }
        }
        time = ti + 1;
        st[GAIN] = f(st[GAIN] * env);
      } else {
        st[GAIN] = 0;
      }
      const g = st[GAIN];
      outL[i] = f(f(a * dry) + f(f(st[X] * g) * wet));
      outR[i] = f(f(b * dry) + f(f((high ? st[X2] : st[X]) * g) * wet));
    }
    this.time = time;
  }
}

/** The effect for the values of a pitch block with method repsycho, read as the server reads them (MdaRePsycho.Of). */
export function repsychoOf(params) {
  const v = (name, fallback) => serverDb(params[name], fallback);
  return new MdaRePsycho(v('semitones', 0), v('decay', 0), v('threshold', -12), v('hold', 100), v('mix', 100), String(params.quality ?? 'high').trim() !== 'low');
}

/** A float result as a 16-bit sample, as MdaRePsycho.ToShort: times 32768, rounded half away from zero, held to the 16-bit range. */
export function repsychoShort(y) {
  const v = y * 32768, r = Math.sign(v) * Math.floor(Math.abs(v) + 0.5);
  return clamp(r, -32768, 32767);
}

/** The live core (the dynamics worklet runs it as kind repsycho): the build's 16-bit samples, the 64-frame blocks counted from the start of the stream. */
export class RePsychoCore {
  constructor() { this.frame = 0; this.spare = new Float32Array(128); this.core = null; }

  configure(params) {
    const fresh = repsychoOf(params);
    if (this.core) fresh.continueFrom(this.core);
    this.core = fresh;
  }

  process(ins, outs, from, to) {
    const n = to - from;
    if (outs.length < 2 && this.spare.length < to) this.spare = new Float32Array(to);   // only when a longer block comes than before
    const left = ins[0], right = ins.length > 1 ? ins[1] : ins[0], outL = outs[0], outR = outs.length > 1 ? outs[1] : this.spare;
    this.core.process(left, right, outL, outR, n, this.frame, from);
    for (let i = from; i < to; i++) { outL[i] = repsychoShort(outL[i]) / 32768; outR[i] = repsychoShort(outR[i]) / 32768; }
    this.frame += n;
  }
}

/** The pitch block with method repsycho on decoded channels (the offline preview): the build's samples, one result channel per input channel. */
export function repsychoChannels(channels, params) {
  const effect = repsychoOf(params), n = channels[0]?.length ?? 0;
  const outL = new Float32Array(n), outR = new Float32Array(n);
  effect.process(channels[0], channels[1] ?? channels[0], outL, outR, n, 0);
  if (floatAll()) return channels.length > 1 ? [outL, outR] : [outL];   // ample 3: RenderFloat, nothing rounded or clamped
  for (let i = 0; i < n; i++) { outL[i] = repsychoShort(outL[i]) / 32768; outR[i] = repsychoShort(outR[i]) / 32768; }
  return channels.length > 1 ? [outL, outR] : [outL];
}
