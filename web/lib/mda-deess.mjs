// The mda De-ess (Paul Kellett, MIT; elk-audio/mda-vst2), the model mda of the deesser block: twin of MdaDeEss.cs, step for step in 32-bit floats
// (Math.fround after every operation the original does in floats), so the samples are those of the build and of the compiled original.
// The result is mono, as in the original; the state is cleared of tiny values every 64 frames of the take. Nothing is allocated in process(). @ample:deesser
import { exp10 } from './deterministic-math.mjs';

const f = Math.fround;
/** The host block of the original: the state is cleared of tiny values every this many frames of the take. */
export const MDA_DEESS_BLOCK = 64;
const ATTACK = f(0.01), RELEASE = f(0.992);
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

export class MdaDeEss {
  /** thresholdDb -60..0, frequencyHz 1000..12000 (the original's scale), driveDb -20..20. */
  constructor(thresholdDb, frequencyHz, driveDb) {
    const p1 = f((clamp(thresholdDb, -60, 0) + 60) / 60), p2 = f((clamp(frequencyHz, 1000, 12000) - 1000) / 11000), p3 = f((clamp(driveDb, -20, 20) + 20) / 40);
    this.threshold = f(exp10(f(f(3 * p1) - 3)));
    this.filter = f(f(0.05) + f(f(f(0.94) * p2) * p2));
    this.drive = f(exp10(f(f(2 * p3) - 1)));
    this.st = new Float32Array(3);   // f1, f2, env: floats as in the original, and no object per store
  }
  reset() { this.st.fill(0); }
  /** Runs `count` frames from index `from`: left and right in (-1..1; right may be left), the mono result to out; takeFrame is the take frame of index `from`. */
  process(left, right, out, count, takeFrame, from = 0) {
    const st = this.st, fi = this.filter, fo = f(1 - fi), th = this.threshold, gg = this.drive;
    for (let i = from; i < from + count; i++) {
      let tmp = f(f(0.5) * f(left[i] + right[i]));
      st[0] = f(f(fo * st[0]) + f(fi * tmp));
      tmp = f(tmp - st[0]);
      st[1] = f(f(fo * st[1]) + f(fi * tmp));
      tmp = f(gg * f(tmp - st[1]));
      st[2] = tmp > st[2] ? f(st[2] + f(ATTACK * f(tmp - st[2]))) : f(st[2] * RELEASE);
      const both = f(st[0] + st[1]);
      out[i] = st[2] > th ? f(both + f(tmp * f(th / st[2]))) : f(both + tmp);
      if ((takeFrame + i - from + 1) % MDA_DEESS_BLOCK === 0) {
        if (Math.abs(st[0]) < 1.0e-10) { st[0] = 0; st[1] = 0; }
        if (Math.abs(st[2]) < 1.0e-10) st[2] = 0;
      }
    }
  }
}

/** A float result as a 16-bit sample, as MdaDeEss.ToShort: times 32768, rounded half away from zero, held to the 16-bit range. */
export function mdaDeEssShort(y) {
  const v = y * 32768, r = Math.sign(v) * Math.floor(Math.abs(v) + 0.5);
  return clamp(r, -32768, 32767);
}
