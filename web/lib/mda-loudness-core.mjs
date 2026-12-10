// Twin of src/Ample.Audio/Engine/MdaLoudness.cs: the mda Loudness of Paul Kellett (mda-vst2, MIT), an equal-loudness contour, as the build plays it.
// Every float step is rounded to float32; exp and pow are the correctly rounded double ones of deterministic-math.mjs rounded to float. The filter
// memories are checked at the end of a host block of 64 frames counted from frame 0 of the take. @ample:mda-loudness
import { exp, exp10 } from './deterministic-math.mjs';
import { number } from './mda-epiano-core.mjs';

const f = Math.fround;
export const TYPE = 'mda-loudness';
const BLOCK = 64;
const TABLE = [[402, 0.0025, 0], [334, 0.0121, 0], [256, 0.0353, 0], [192, 0.0900, 0], [150, 0.2116, 0], [150, 0.5185, 0], [1.0, 0, 0],
  [33.7, 5.5, 1.00], [92.0, 8.7, 0.62], [63.7, 18.4, 0.44], [42.9, 48.2, 0.30], [37.6, 116.2, 0.18], [22.9, 428.7, 0.09], [0, 0, 0]].map((r) => r.map(f));
const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));

/** The original's program: loudness 0.7 (+9.6 dB), output 0.5 (0 dB), link 0.35 (off). */
export const DEFAULTS = [f(0.7), f(0.5), f(0.35)];

/** The 0..1 value of a level in dB (-60..60), the inverse of the original's display 60 * (2v - 1)^2 with its sign (MdaLoudnessRenderer.KnobOf). */
export const knobOfDb = (db) => { const d = clamp(db, -60, 60); return f(0.5 + Math.sign(d) * Math.sqrt(Math.abs(d) / 60) / 2); };

/** The three knobs of a block's option text (MdaLoudnessRenderer.KnobsOf): loudness and output in dB, link on or off. */
export function knobsOfText(text) {
  const k = DEFAULTS.slice(), written = (n) => { const t = String(text[n] ?? '').trim().replace(/^"|"$/g, ''); return t === '' ? null : t; };
  if (written('loudness') !== null) k[0] = knobOfDb(number(written('loudness'), 9.6));
  if (written('output') !== null) k[1] = knobOfDb(number(written('output'), 0));
  if (written('link') === 'on') k[2] = f(1); else if (written('link') === 'off') k[2] = DEFAULTS[2];
  return k;
}

const roundAway = (x) => (x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5));
/** A float sample of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits. */
export const toSample = (x) => clamp(roundAway(x * 32768), -32768, 32767);

const dbOf = (v) => { const t = f(f(v + v) - 1); const db = f(f(60 * t) * t); return t < 0 ? f(db * -1) : db; };

export class LoudnessEngine {
  constructor(rate, knobs = DEFAULTS) { this.rate = f(rate); this.Z = [0, 0, 0, 0]; this.z = [0, 0, 0, 0]; this.left = 0; this.set(knobs); }

  /** New knob values (the original's resume()); the filter memories are kept. */
  set([loudness, output, link]) {
    const igain = dbOf(f(loudness)), ogain = dbOf(f(output));
    let ff = f(f(f(0.1) * igain) + 6);
    const i = Math.trunc(ff); ff = f(ff - i);
    const row = (k) => { const t = TABLE[i][k]; return f(t + f(ff * f(TABLE[i + 1][k] - t))); };
    const c0 = row(0); this.a1 = row(1); this.a2 = row(2);
    this.a0 = f(1 - f(exp(f(f(f(-6.283153) * c0) / this.rate))));
    this.boost = igain > 0;
    let tmp = ogain;
    if (f(link) > f(0.5)) { tmp = f(tmp - igain); if (tmp > 0) tmp = 0; }
    this.gain = f(exp10(f(f(0.05) * tmp)));
  }

  /** Plays frames: floats in (sample / 32768), floats out; `last` ends the take (its last block may be short). */
  process(inL, inR, outL, outR, n, last = false) {
    const z = this.z;
    for (let i = 0; i < n; i++) {
      if (this.left === 0) { z[0] = this.Z[0]; z[1] = this.Z[1]; z[2] = this.Z[2]; z[3] = this.Z[3]; this.left = BLOCK; }
      const a0 = this.a0, a1 = this.a1, a2 = this.a2, g = this.gain;
      let a = inL[i], b = inR[i];
      if (!this.boost) {
        z[0] = f(z[0] + f(a0 * f(f(a - z[0]) + f(f(0.3) * z[1])))); a = f(a - z[0]);
        z[1] = f(z[1] + f(a0 * f(a - z[1]))); a = f(a - z[1]);
        a = f(a - f(z[0] * a1));
        z[2] = f(z[2] + f(a0 * f(f(b - z[2]) + f(f(0.3) * z[1])))); b = f(b - z[2]);
        z[3] = f(z[3] + f(a0 * f(b - z[3]))); b = f(b - z[3]);
        b = f(b - f(z[2] * a1));
        outL[i] = f(a * g); outR[i] = f(b * g);
      } else {
        z[0] = f(z[0] + f(a0 * f(a - z[0])));
        z[1] = f(z[1] + f(a0 * f(z[0] - z[1]))); a = f(a + f(a1 * f(z[1] - f(a2 * z[0]))));
        z[2] = f(z[2] + f(a0 * f(b - z[2])));
        z[3] = f(z[3] + f(a0 * f(z[2] - z[3]))); b = f(b + f(a1 * f(z[3] - f(a2 * z[2]))));
        outL[i] = f(g * a); outR[i] = f(g * b);
      }
      this.left--;
      if (this.left === 0 || (last && i === n - 1)) { this.end(); this.left = 0; }
    }
  }

  end() {
    const z = this.z, Z = this.Z;
    if (Math.abs(z[1]) < 1.0e-10 || Math.abs(z[1]) > 100) { Z[0] = 0; Z[1] = 0; } else { Z[0] = z[0]; Z[1] = z[1]; }
    if (Math.abs(z[3]) < 1.0e-10 || Math.abs(z[3]) > 100) { Z[2] = 0; Z[3] = 0; } else { Z[2] = z[2]; Z[3] = z[3]; }
  }
}
