// Twin of src/Ample.Audio/Engine/MdaSubSynth.cs: the mda SubSynth of Paul Kellett (mda-vst2, MIT), a sub-octave generator for kick and bass, as the build plays it.
// Every float step is rounded to float32; exp10 and sin are the correctly rounded double ones of deterministic-math.mjs rounded to float. The filter
// memories are checked at the end of a host block of 64 frames counted from frame 0 of the take. @ample:mda-subsynth
import { exp10, sin } from './deterministic-math.mjs';
import { number, ln } from './mda-epiano-core.mjs';

const f = Math.fround;
export const TYPE = 'mda-subsynth';
const BLOCK = 64;
const LN10 = 2.302585092994046;
const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));
const TWO_PI = f(6.283185);

/** The names of the types, in the order of the original's type knob. */
export const TYPES = ['distort', 'divide', 'invert', 'oscillator'];
/** The texts of the original's program (MdaSubSynthRenderer.DefaultText): type, level, tune, dry, threshold, release. */
export const DEFAULT_TEXT = ['distort', '30 %', '80 Hz', '100 %', '-24 dB', '140 ms'];

const cut = (text, unit) => (text.endsWith(unit) ? text.slice(0, -unit.length).trim() : text);
const percent = (text) => f(clamp(number(text, 0), 0, 100) / 100);

/** The 0..1 knob of the tune in Hz at a rate: the inverse of the original's display (MdaSubSynthRenderer.KnobOfHz). */
export function knobOfHz(hz, rate) {
  if (!(hz > 0)) return f(0);
  return f(clamp(((ln(hz / (0.0726 * rate)) / LN10) + 2.5) / 1.5, 0, 1));
}

/** The 0..1 knob of the release in ms at a rate (MdaSubSynthRenderer.KnobOfMs). */
export function knobOfMs(ms, rate) {
  if (!(ms > 0)) return f(0);
  const one = 1.0 - exp10(-301.03 / (rate * ms));
  if (!(one > 0)) return f(1);
  return f(clamp(((-ln(one) / LN10) - 2.0) / 3.0, 0, 1));
}

/** The six knobs of a block's option text at the take's rate (MdaSubSynthRenderer.KnobsOf): what is not written is the original's program. */
export function knobsOfText(text, rate) {
  const written = (n, i) => { const t = String(text[n] ?? '').trim().replace(/^"+|"+$/g, ''); return t === '' ? DEFAULT_TEXT[i] : t; };
  const type = TYPES.indexOf(written('type', 0));
  return [
    f(f((type < 0 ? 0 : type) + 0.5) / f(3.5)),
    percent(written('level', 1)),
    knobOfHz(number(cut(written('tune', 2), 'Hz'), 80), rate),
    percent(written('dry', 3)),
    f((clamp(number(written('threshold', 4), -24), -60, 0) + 60) / 60),
    knobOfMs(number(cut(written('release', 5), 'ms'), 140), rate),
  ];
}

const roundAway = (x) => (x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5));
/** A float sample of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits. */
export const toSample = (x) => clamp(roundAway(x * 32768), -32768, 32767);

export class SubSynthEngine {
  constructor(knobs) {
    this.f1 = 0; this.f2 = 0; this.f3 = 0; this.f4 = 0; this.env = 0; this.phi = 0; this.left = 0;
    this.set(knobs);
  }

  /** New knob values (the original's setParameter): the octave divider restarts, the filter memories, phase and envelope are kept. */
  set([k0, k1, k2, k3, k4, k5]) {
    this.dvd = f(1); this.phs = f(1);
    this.typ = Math.trunc(3.5 * f(k0));
    this.filti = this.typ === 3 ? f(0.018) : f(exp10(-3.0 + (2.0 * f(k2))));
    this.filto = f(f(1) - this.filti);
    this.wet = f(k1); this.dry = f(k3);
    this.thr = f(exp10(-3.0 + (3.0 * f(k4))));
    this.rls = f(1.0 - exp10(-2.0 - (3.0 * f(k5))));
    this.dphi = f(0.456159 * exp10(-2.5 + (1.5 * f(k2))));
  }

  /** Plays frames: floats in (sample / 32768), floats out; `last` ends the take (its last block may be short). */
  process(inL, inR, outL, outR, n, last = false) {
    const { filti: fi, filto: fo, thr, rls, dry, wet, typ } = this;
    let { f1, f2, f3, f4, dvd, phs, env, phi } = this;
    for (let i = 0; i < n; i++) {
      if (this.left === 0) this.left = BLOCK;
      const a = inL[i], b = inR[i];
      f1 = f(f(fo * f1) + f(fi * f(a + b)));
      f2 = f(f(fo * f2) + f(fi * f1));
      let sub = f2;
      if (sub > thr) sub = 1; else if (sub < -thr) sub = -1; else sub = 0;
      if (f(sub * dvd) < 0) { dvd = -dvd; if (dvd < 0) phs = -phs; }
      if (typ === 1) sub = f(phs * sub);
      if (typ === 2) sub = f(f(phs * f2) * 2);
      if (typ === 3) {
        if (f2 > thr) env = 1; else env = f(env * rls);
        sub = f(env * f(sin(phi)));
        phi = f(f(phi + this.dphi) % TWO_PI);
      }

      f3 = f(f(fo * f3) + f(fi * sub));
      f4 = f(f(fo * f4) + f(fi * f3));
      outL[i] = f(f(a * dry) + f(f4 * wet));
      outR[i] = f(f(b * dry) + f(f4 * wet));
      this.left--;
      if (this.left === 0 || (last && i === n - 1)) {
        if (Math.abs(f1) < 1.0e-10) f1 = 0;
        if (Math.abs(f2) < 1.0e-10) f2 = 0;
        if (Math.abs(f3) < 1.0e-10) f3 = 0;
        if (Math.abs(f4) < 1.0e-10) f4 = 0;
        this.left = 0;
      }
    }

    // kept field by field: an object made per block to assign from is garbage on the audio thread (#2744)
    this.f1 = f1; this.f2 = f2; this.f3 = f3; this.f4 = f4; this.dvd = dvd; this.phs = phs; this.env = env; this.phi = phi;
  }
}
