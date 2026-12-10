// Twin of src/Ample.Audio/Engine/MdaRoundPan.cs: the mda RoundPan of Paul Kellett (mda-vst2, MIT), the pan block's model mda-roundpan, as the build
// plays it. Every float step is rounded to float32; sin is the float of the correctly rounded sine (deterministic-math.mjs) as sinOf gives it: the fast
// Math.sin when it is not near a float midpoint, else the exact one. The angle is
// wrapped at the end of a host block of 64 frames counted from frame 0 of the take, so one object plays a whole take or a live stream. @ample:pan
import { sin } from './deterministic-math.mjs';

const f = Math.fround;
const BLOCK = 64, FOURPI = f(12.566371), X = f(0.5), Y = f(0.7854);
const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));

// One float step of x (the neighbour above when dir > 0, below when dir < 0), as a double: the bits of the float, plus or minus one (sign-magnitude).
const bitsView = new Int32Array(1), floatView = new Float32Array(bitsView.buffer);
function floatStep(x, dir) {
  if (x === 0) return dir > 0 ? 2 ** -149 : -(2 ** -149);
  floatView[0] = x;
  bitsView[0] += (x > 0) === (dir > 0) ? 1 : -1;
  return floatView[0];
}

/** True when the double sine s lies within the margin of a midpoint between the float fv (its rounding) and a neighbour: MdaRoundPan.NeedsExact. */
export function needsExact(s, fv) {
  const up = floatStep(fv, 1), down = floatStep(fv, -1);
  const margin = Math.max(up - fv, fv - down) * 2 ** -20;
  return Math.abs(s - (fv + up) / 2) <= margin || Math.abs(s - (fv + down) / 2) <= margin;
}

/** The float sine of a float argument: the rounding of the fast Math.sin, or of the exact sine when the fast one is near a midpoint (MdaRoundPanCore.SinOf). */
export function sinOf(x) {
  const s = Math.sin(x), fv = f(s);
  return needsExact(s, fv) ? f(sin(x)) : fv;
}
/** The original's defaults: the angle at 0.5 (straight ahead), the turn at 0.8 (286 degrees a second). */
export const DEFAULTS = [f(0.5), f(0.8)];

/** The two 0..1 knobs of a pan block with model mda-roundpan (MdaRoundPan.KnobsOf): angle in degrees (-180..180), turn in % (50 stands still). */
export function knobsOfText(text) {
  const k = DEFAULTS.slice(), written = (n) => { const t = String(text[n] ?? '').trim().replace(/^"|"$/g, ''); return t === '' ? null : t; };
  if (written('angle') !== null) k[0] = f(0.5 + clamp(number(written('angle'), 0), -180, 180) / 360);
  if (written('turn') !== null) k[1] = f(clamp(number(written('turn'), 80), 0, 100) / 100);
  return k;
}

/** A written number with its unit (deg or %) cut off (PanVersions and MdaRoundPanCore.Number); fallback when it is not a number. */
function number(text, fallback) {
  let t = String(text ?? '').trim().replace(/^"|"$/g, '').trim();
  if (t.endsWith('deg')) t = t.slice(0, -3).trim(); else if (t.endsWith('%')) t = t.slice(0, -1).trim();
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(t)) return fallback;
  const value = Number(t);
  return Number.isFinite(value) ? value : fallback;
}

const roundAway = (x) => (x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5));
/** A float sample of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits. */
export const toSample = (x) => clamp(roundAway(x * 32768), -32768, 32767);

export class RoundPanEngine {
  constructor(rate, knobs = DEFAULTS) { this.rate = rate; this.phi = 0; this.dphi = 0; this.ph = 0; this.left = 0; this.angle = NaN; this.set(knobs); }

  /** New knob values (setParameter): a new angle puts the panner there, the turn sets the speed. */
  set([angle, turn]) {
    angle = f(angle); turn = f(turn);
    if (angle !== this.angle) this.phi = f(6.2831853 * (angle - 0.5));
    this.angle = angle;
    if (turn > 0.55) this.dphi = f(20.0 * (turn - 0.55) / this.rate);
    else if (turn < 0.45) this.dphi = f(-20.0 * (0.45 - turn) / this.rate);
    else this.dphi = 0;
  }

  /** Plays frames: floats in (sample / 32768), floats out; `last` ends the take (its last block may be short). */
  process(inL, inR, outL, outR, n, last = false) {
    for (let i = 0; i < n; i++) {
      if (this.left === 0) { this.ph = this.phi; this.left = BLOCK; }
      const a = f(X * f(inL[i] + inR[i])), xp = f(X * this.ph);
      outL[i] = f(a * -sinOf(f(xp - Y)));
      outR[i] = f(a * sinOf(f(xp + Y)));
      this.ph = f(this.ph + this.dphi);
      this.left--;
      if (this.left === 0 || (last && i === n - 1)) { this.end(); this.left = 0; }
    }
  }

  end() {
    let p = this.ph;
    if (p < 0) p = f(p + FOURPI); else if (p > FOURPI) p = f(p - FOURPI);
    this.phi = p;
  }
}
