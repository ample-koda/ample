// Twin of src/Ample.Audio/Engine/MdaLeslie.cs: the mda Leslie of Paul Kellett (mda-vst2, MIT), a rotating speaker, as the build plays it. Every float
// step is rounded to float32 as the C# code (and the original's processReplacing) does it; sin, cos and pow are the correctly rounded double ones of
// deterministic-math.mjs rounded to float. The original works in host blocks of 64 frames (it steps its rotors and keeps its phases at the end of a
// block), counted from frame 0 of the take, so the same object plays a whole take, a range from frame 0, or a live stream. @ample:mda-leslie
import { ANGLE, exp10, sinCosAngle } from './deterministic-math.mjs';
import { number } from './mda-epiano-core.mjs';

const f = Math.fround;
export const TYPE = 'mda-leslie';
const BLOCK = 64;
const TWOPI = f(6.2831853);
const K0 = f(0.03125);
const K1 = f(32);

/** The knobs in the original's parameter order (setParameter 0..8), as 0..1 values, and their defaults (the program "Leslie Simulator"). */
export const KNOB_NAMES = ['speed', 'lo-width', 'lo-throb', 'hi-width', 'hi-depth', 'hi-throb', 'crossover', 'output', 'rotor-speed'];
export const DEFAULTS = [0.66, 0.50, 0.60, 0.70, 0.60, 0.70, 0.48, 0.50, 0.50].map(f);
const SPEEDS = { stop: f(0), slow: f(0.33), fast: f(0.66) };
const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));

/**
 * The 0..1 values of the block's options (MdaLeslieRenderer.KnobsOf): speed stop, slow or fast (the original's three ranges, at the values of its
 * programs), the percents as they are, output in dB (-20..20, the original's display), rotor-speed 0..200 %.
 */
export function knobsOf(writtenText) {
  const k = DEFAULTS.slice();
  const written = (name) => { const t = String(writtenText(name) ?? '').trim().replace(/^"|"$/g, ''); return t === '' ? null : t; };
  const speed = written('speed') ?? '';
  if (speed in SPEEDS) k[0] = SPEEDS[speed];
  for (let i = 1; i <= 6; i++) {
    const t = written(KNOB_NAMES[i]);
    if (t != null && String(t).trim() !== '') k[i] = f(clamp(number(t, k[i] * 100), 0, 100) / 100);
  }
  const out = written('output');
  if (out != null && String(out).trim() !== '') k[7] = f((clamp(number(out, 0), -20, 20) + 20) / 40);
  const rs = written('rotor-speed');
  if (rs != null && String(rs).trim() !== '') k[8] = f(clamp(number(rs, 100), 0, 200) / 200);
  return k;
}

/** The knobs of a block's option text ({ name: text }). */
export const knobsOfText = (text) => knobsOf((n) => text[n]);

const roundAway = (x) => (x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5));
/** A float sample of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits. */
export const toSample = (x) => clamp(roundAway(x * 32768), -32768, 32767);

export class LeslieEngine {
  constructor(rate, knobs = DEFAULTS) {
    this.rate = f(rate);
    this.hbuf = new Float32Array(256);
    this.fbuf1 = 0; this.fbuf2 = 0;
    this.chp = 0; this.dchp = 0; this.clp = 0; this.dclp = 0; this.shp = 0; this.dshp = 0; this.slp = 0; this.dslp = 0;
    this.lspd = 0; this.hspd = 0; this.lphi = 0; this.hphi = f(1.6);
    this.hpos = 0;
    // the place inside the host block: frames left, the running phases and the step counter of the block
    this.inputs = new Float64Array(2);   // the frame in for frame(): no number passed per frame (#2744)
    this.left = 0; this.lp = 0; this.hp = 0; this.k = 0; this.ht = 0; this.lt = 0;
    this.set(knobs);
  }

  /** Takes new knob values (setParameter, then update()); the state is kept. */
  set(knobs) {
    // param[] of the program: setParameter i writes slot [0, 6, 8, 3, 4, 5, 2, 1, 7][i]
    const p = new Array(9);
    [0, 6, 8, 3, 4, 5, 2, 1, 7].forEach((slot, i) => { p[slot] = f(knobs[i]); });
    const ifs = f(1 / this.rate);
    const spd = f(f(f(TWOPI * ifs) * 2) * p[7]);
    const x = f(f(p[2] * f(f(2.27) - f(f(0.54) * p[2]))) - f(1.92));
    this.filo = f(1 - f(exp10Pow(x)));
    let lset, hset, lmom, hmom;
    if (p[0] < f(0.5)) {
      if (p[0] < f(0.1)) { lset = 0; hset = 0; lmom = f(0.12); hmom = f(0.10); } else { lset = f(0.49); hset = f(0.66); lmom = f(0.27); hmom = f(0.18); }
    } else { lset = f(5.31); hset = f(6.40); lmom = f(0.14); hmom = f(0.09); }
    this.hmom = f(exp10Pow(f(f(-ifs) / hmom)));
    this.lmom = f(exp10Pow(f(f(-ifs) / lmom)));
    this.hset = f(hset * spd);
    this.lset = f(lset * spd);
    this.gain = f(f(0.4) * f(exp10Pow(f(f(2 * p[1]) - 1))));
    this.lwid = f(p[6] * p[6]);
    this.llev = f(f(f(this.gain * f(0.9)) * p[8]) * p[8]);
    this.hwid = f(p[3] * p[3]);
    this.hdep = f(f(f(p[4] * p[4]) * this.rate) / f(760));
    this.hlev = f(f(f(this.gain * f(0.9)) * p[5]) * p[5]);
  }

  // the start of a host block: target speeds and the LFO values from the kept phases
  begin() {
    this.ht = f(this.hset * f(1 - this.hmom));
    this.lt = f(this.lset * f(1 - this.lmom));
    // one series for both: the rotors' sin and cos are what costs here (through ANGLE: no array made, #2744)
    ANGLE[0] = this.hphi; sinCosAngle();
    const hs = ANGLE[1], hc = ANGLE[2];
    ANGLE[0] = this.lphi; sinCosAngle();
    const ls = ANGLE[1], lc = ANGLE[2];
    const chp = f(hc);
    this.chp = f(chp * f(chp * chp));
    this.clp = f(lc);
    this.shp = f(hs);
    this.slp = f(ls);
    this.lp = this.lphi; this.hp = this.hphi; this.k = 0;
    this.left = BLOCK;
  }

  // the end of a host block (also of the last, shorter one): the phases and the crossover memories are kept
  end() {
    const kk = f(K1 - this.k);
    this.lphi = f(f(this.lp + f(kk * this.lspd)) % TWOPI);
    this.hphi = f(f(this.hp + f(kk * this.hspd)) % TWOPI);
    if (!(Math.abs(this.fbuf1) > 1.0e-10)) this.fbuf1 = 0;
    if (!(Math.abs(this.fbuf2) > 1.0e-10)) this.fbuf2 = 0;
  }

  /** Plays frames: inL/inR are floats (sample / 32768), the result goes to outL/outR. `last` ends the take (its last block may be short). */
  process(inL, inR, outL, outR, n, last = false) {
    for (let i = 0; i < n; i++) {
      if (this.left === 0) this.begin();
      this.inputs[0] = inL[i]; this.inputs[1] = inR[i];
      this.frame(outL, outR, i);
      this.left--;
      if (this.left === 0 || (last && i === n - 1)) { this.end(); this.left = 0; }
    }
  }

  // one frame: the input in this.inputs (a double passed to a call that is not inlined is boxed, #2744)
  frame(outL, outR, i) {
    let a = f(this.inputs[0] + this.inputs[1]);
    if (this.k) this.k--;
    else {
      this.lspd = f(f(this.lmom * this.lspd) + this.lt);
      this.hspd = f(f(this.hmom * this.hspd) + this.ht);
      this.lp = f(this.lp + f(K1 * this.lspd));
      this.hp = f(this.hp + f(K1 * this.hspd));
      ANGLE[0] = f(this.hp + f(K1 * this.hspd)); sinCosAngle();
      const hs = ANGLE[1], hc = ANGLE[2];
      ANGLE[0] = f(this.lp + f(K1 * this.lspd)); sinCosAngle();
      const ls = ANGLE[1], lc = ANGLE[2];
      const d = f(hc);
      this.dchp = f(K0 * f(f(f(d * d) * d) - this.chp));
      this.dclp = f(K0 * f(f(lc) - this.clp));
      this.dshp = f(K0 * f(f(hs) - this.shp));
      this.dslp = f(K0 * f(f(ls) - this.slp));
      this.k = 32;
    }
    const fo = this.filo;
    this.fbuf1 = f(f(fo * f(this.fbuf1 - a)) + a);
    this.fbuf2 = f(f(fo * f(this.fbuf2 - this.fbuf1)) + this.fbuf1);
    const g = this.gain;
    let h = f(f(g - f(this.hlev * this.chp)) * f(a - this.fbuf2));
    let l = f(f(g - f(this.llev * this.clp)) * this.fbuf2);
    let hps = this.hpos;
    if (hps > 0) hps--; else hps = 200;
    this.hpos = hps;
    let hint = f(hps + f(this.hdep * f(1 + this.chp)));
    let hdd = Math.trunc(hint);
    hint = f(hint - hdd);
    let hdd2 = hdd + 1;
    if (hdd > 199) { if (hdd > 200) hdd -= 201; hdd2 -= 201; }
    const buf = this.hbuf;
    buf[hps] = h;
    a = buf[hdd];
    h = f(h + f(a + f(hint * f(buf[hdd2] - a))));
    let c = f(l + h);
    let dd = f(l + h);
    h = f(h * f(this.hwid * this.shp));
    l = f(l * f(this.lwid * this.slp));
    dd = f(dd + f(l - h));
    c = f(c + f(h - l));
    outL[i] = c;
    outR[i] = dd;
    this.chp = f(this.chp + this.dchp);
    this.clp = f(this.clp + this.dclp);
    this.shp = f(this.shp + this.dshp);
    this.slp = f(this.slp + this.dslp);
  }
}

// pow(10, x) of the original: the correctly rounded 10^x (deterministic-math), rounded to float by the caller
function exp10Pow(x) { return exp10(x); }
