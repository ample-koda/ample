// The mda Piano of Paul Kellett (MIT, mda-vst2 of Elk Audio), the JS twin of src/Ample.Audio/Engine/MdaPiano.cs and MdaPianoEngine.cs: the same
// single-precision arithmetic in the same order (Math.fround after every float operation, Math.imul where C# multiplies ints), exp and the logarithm from
// deterministic-math.mjs as DeterministicMath in C#. The fifteen looped piano waves (MdaPianoWaves.bin) come from GET /api/mda-piano/waves in the browser
// and from the repository in node. The shared corpus spec-tests/mda-piano/render-cases.json checks it against C# bit for bit. @ample:mda-piano
import { exp, exp10 } from './deterministic-math.mjs';

const f = Math.fround;

export const VOICES = 32;
export const BLOCK = 64;
const SILENCE = f(0.0001);
const VOLUME = f(0.2), MUFF = f(160);
const WAVE_COUNT = 586345;

// root, high, pos, end, loop per key group (mdaPiano.cpp)
const GROUPS = [
  [36, 37, 0, 36275, 14774], [40, 41, 36278, 83135, 16268], [43, 45, 83137, 146756, 33541], [48, 49, 146758, 204997, 21156],
  [52, 53, 204999, 244908, 17191], [55, 57, 244910, 290978, 23286], [60, 61, 290980, 342948, 18002], [64, 65, 342950, 391750, 19746],
  [67, 69, 391752, 436915, 22253], [72, 73, 436917, 468807, 8852], [76, 77, 468809, 492772, 9693], [79, 81, 492774, 532293, 10596],
  [84, 85, 532295, 560192, 6011], [88, 89, 560194, 574121, 3414], [93, 999, 574123, 586343, 2399],
];

let waves = null;

/** The waves from the bytes of MdaPianoWaves.bin (16-bit little endian). */
export function setWaves(bytes) {
  const all = new Int16Array(bytes.byteLength >> 1), view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  for (let i = 0; i < all.length; i++) all[i] = view.getInt16(2 * i, true);
  if (all.length < WAVE_COUNT) throw new Error('MdaPianoWaves.bin: not the waves of the mda Piano');
  waves = all;
  return waves;
}

/** Node: reads src/Ample.Audio/Instruments/MdaPianoWaves.bin from the repository. */
export async function loadNodeWaves() {
  if (waves) return waves;
  const { readFileSync } = await import('node:fs');
  return setWaves(new Uint8Array(readFileSync(new URL('../../src/Ample.Audio/Instruments/MdaPianoWaves.bin', import.meta.url))));
}

/** Whether the waves are there. */
export const hasWaves = () => waves !== null;

// double.TryParse with NumberStyles.Float and the invariant culture, after a unit is cut (MdaPianoRenderer.Number)
function number(text, fallback) {
  let t = String(text ?? '').trim();
  for (const unit of ['cents', 'cent', 'dB', '%']) {
    if (t.endsWith(unit)) { t = t.slice(0, -unit.length).trim(); break; }
  }
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(t)) return fallback;
  const value = Number(t);
  return Number.isFinite(value) ? value : fallback;
}
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/** The knobs of a block (MdaPianoRenderer.Knobs.Of with Nearest): `text(name)` gives the written value or the template default. */
export function knobsOf(text) {
  const p = (name) => f(clamp(number(text(name), 50) / 100, 0, 1));
  return {
    decay: p('decay'), release: p('release'), hardness: p('hardness'), velocityHardness: p('velocity-hardness'), muffle: p('muffle'),
    velocityMuffle: p('velocity-muffle'), sensitivity: p('sensitivity'), width: p('width'), polyphony: p('polyphony'),
    tune: f(0.5 + clamp(number(text('tune'), 0), -50, 50) / 100), detune: p('detune'), stretch: p('stretch'),
    nearest: String(text('rounding')).trim() === 'nearest',
  };
}

/** The factor from the float output to 16-bit samples (MdaPianoRenderer.OutputGain). */
export const outputGain = (text) => exp10(clamp(number(text('gain'), 0), -36, 24) / 20) * 32768;

/** A float times the gain to a 16-bit sample: Math.Round away from zero, then the 16-bit clip (FixedAudio.Clip). */
export function toSample(x, gain) {
  const v = x * gain, r = Math.sign(v) * Math.round(Math.abs(v));
  return Math.max(-32768, Math.min(32767, r));
}

/** The natural logarithm by Newton's method on exp (MdaPianoRenderer.Ln): only exact IEEE operations. */
export function ln(x) {
  const view = new DataView(new ArrayBuffer(8));
  view.setFloat64(0, x);
  const hi = view.getUint32(0), exponent = ((hi >>> 20) & 0x7FF) - 1023;
  view.setUint32(0, (hi & 0x000FFFFF) | 0x3FF00000);
  const mantissa = view.getFloat64(0);
  let y = exponent * 0.6931471805599453 + (mantissa - 1);
  for (let i = 0; i < 8; i++) y += x * exp(-y) - 1;
  return y;
}

// (int)x of C# (truncation) or MathF.Round to even with rounding nearest
function roundEven(x) {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
}

/** The stepper (MdaPianoEngine): one frame at a time, as Build runs it over a take and the live twin a buffer at a time. */
export class MdaPianoEngine {
  /**
   * @param {object} knobs knobsOf(...)
   * @param {Array} notes [{ start, held, pitch, velocity }] in frames at `rate`
   * @param {number} rate the sample rate
   * @param {number} length the frames of the take (Infinity for live notes only)
   */
  constructor(knobs, notes, rate, length = Infinity) {
    if (!waves) throw new Error('mda-piano: the waves are not loaded (setWaves or loadNodeWaves first)');
    const fs = f(rate);
    this.iFs = f(1 / fs);
    this.cmax = fs > 64000 ? 0xFF : 0x7F;
    this.retune(knobs);
    const list = [];
    for (const n of notes) {
      if (n.start >= length) continue;
      const start = Math.max(0, n.start);
      list.push({ at: start, note: n.pitch, velocity: clamp(n.velocity, 1, 127) });
      list.push({ at: start + Math.max(1, n.held), note: n.pitch, velocity: 0 });
    }
    // List.Sort of C# is not stable; two events at the same frame and velocity differ only in the note, whose order does not change the sound
    list.sort((a, b) => (a.at !== b.at ? a.at - b.at : a.velocity - b.velocity));
    this.events = list;
    this.e = 0;
    this.v = Array.from({ length: VOICES }, () => ({ delta: 0, frac: 0, pos: 0, end: 0, loop: 0, note: 0, env: 0, dec: f(0.99), f0: 0, f1: 0, ff: 0, outL: 0, outR: 0 }));
    this.comb = new Float32Array(256);
    this.cpos = 0;
    this.active = 0;
    this.position = 0;
  }

  toInt(x) { return this.k.nearest ? roundEven(x) : Math.trunc(x); }

  /** The values update() of the original computes; the sounding voices keep theirs. */
  retune(k) {
    this.k = k;
    this.size = this.toInt(f(f(12 * k.hardness) - 6));
    this.sizevel = f(f(0.12) * k.velocityHardness);
    this.muffvel = f(f(k.velocityMuffle * k.velocityMuffle) * 5);
    let velsens = f(f(1 + k.sensitivity) + k.sensitivity);
    if (k.sensitivity < f(0.25)) velsens = f(velsens - f(f(0.75) - f(3 * k.sensitivity)));
    this.velsens = velsens;
    this.fine = f(k.tune - 0.5);
    this.random = f(f(f(0.077) * k.detune) * k.detune);
    this.stretch = f(f(0.000434) * f(k.stretch - 0.5));
    this.cdep = f(k.width * k.width);
    this.trim = f(1.5 - f(f(0.79) * this.cdep));
    let width = f(f(0.04) * k.width);
    if (width > f(0.03)) width = f(0.03);
    this.width = width;
    this.poly = 8 + this.toInt(f(f(24.9) * k.polyphony));
  }

  /** Leaves out the notes before `frame` (only on an engine that has not run). */
  startAt(frame) {
    while (this.e < this.events.length && this.events[this.e].at < frame) this.e++;
    this.position = frame;
  }

  /** A live note: struck (velocity 1-127) or released (0) before the next frame. */
  live(pitch, velocity) { this.noteOn(clamp(pitch, 0, 127), clamp(velocity, 0, 127)); }

  noteOn(note, velocity) {
    const k = this.k, iFs = this.iFs, voice = this.v;
    if (velocity > 0) {
      let vl = 0;
      if (this.active < this.poly) {
        vl = this.active++;
      } else {
        let quietest = 99;
        for (let i = 0; i < this.poly; i++) if (voice[i].env < quietest) { quietest = voice[i].env; vl = i; }
      }
      const kk = (note - 60) * (note - 60);
      let l = f(this.fine + f(this.random * f((kk % 13) - 6.5)));
      if (note > 60) l = f(l + f(this.stretch * kk));
      let s = this.size;
      if (velocity > 40) s += this.toInt(f(this.sizevel * (velocity - 40)));
      let g = 0;
      while (note > GROUPS[g][1] + s) g++;
      l = f(l + (note - GROUPS[g][0]));
      l = f(f(f(22050) * iFs) * f(exp(0.05776226505 * l)));
      const V = voice[vl];
      V.delta = this.toInt(f(65536 * l));
      V.frac = 0;
      V.pos = GROUPS[g][2];
      V.end = GROUPS[g][3];
      V.loop = GROUPS[g][4];
      V.env = f(f(0.5 + this.velsens) * f(exp(this.velsens * ln(f(f(0.0078) * velocity)))));
      l = f(f(50 + f(f(k.muffle * k.muffle) * MUFF)) + f(this.muffvel * (velocity - 64)));
      const least = f(55 + f(0.25 * note));
      if (l < least) l = least;
      if (l > 210) l = f(210);
      V.ff = f(f(l * l) * iFs);
      V.f0 = 0; V.f1 = 0;
      V.note = note;
      let n = clamp(note, 12, 108);
      l = f(VOLUME * this.trim);
      V.outR = f(l + f(f(l * this.width) * (n - 60)));
      V.outL = f(f(l + l) - V.outR);
      n = Math.max(n, 44);
      l = f(2 * k.decay);
      if (l < 1) l = f(l + f(0.25 - f(0.5 * k.decay)));
      V.dec = f(exp(-iFs * exp(-0.6 + 0.033 * n - l)));
    } else {
      for (let i = 0; i < VOICES; i++) {
        if (voice[i].note === note && note < 94) voice[i].dec = f(exp(-iFs * exp(2.0 + 0.017 * note - 2.0 * k.release)));
      }
    }
  }

  /** One frame: [left, right] as floats. */
  next(out) {
    const t = this.position, ev = this.events, w = waves, voice = this.v;
    while (this.e < ev.length && ev[this.e].at === t) { this.noteOn(ev[this.e].note, ev[this.e].velocity); this.e++; }
    let l = 0, r = 0;
    for (let i = 0; i < this.active; i++) {
      const V = voice[i];
      V.frac = (V.frac + V.delta) | 0;
      V.pos = (V.pos + (V.frac >> 16)) | 0;
      V.frac &= 0xFFFF;
      if (V.pos > V.end) V.pos -= V.loop;
      const a = w[V.pos], s = (a + (Math.imul(V.frac, w[V.pos + 1] - a) >> 16)) | 0;
      const x = f(f(V.env * s) / 32768);
      V.env = f(V.env * V.dec);
      V.f0 = f(V.f0 + f(V.ff * f(f(x + V.f1) - V.f0)));
      V.f1 = x;
      l = f(l + f(V.outL * V.f0));
      r = f(r + f(V.outR * V.f0));
      if (!(l > -2) || !(l < 2)) l = 0;
      if (!(r > -2) || !(r < 2)) r = 0;
    }
    this.comb[this.cpos] = f(l + r);
    this.cpos = (this.cpos + 1) & this.cmax;
    const s = f(this.cdep * this.comb[this.cpos]);
    this.position = t + 1;
    if (this.position % BLOCK === 0) {
      for (let i = 0; i < this.active; i++) {
        if (voice[i].env < SILENCE) { const gone = voice[i]; voice[i] = voice[--this.active]; voice[this.active] = gone; }
      }
    }
    out[0] = f(l + s);
    out[1] = f(r - s);
    return out;
  }
}

/** Renders notes into two float channels of `length` frames (MdaPianoRenderer.Render). */
export function renderMdaPiano(knobs, notes, rate, length) {
  const engine = new MdaPianoEngine(knobs, notes, rate, length), left = new Float32Array(length), right = new Float32Array(length), lr = [0, 0];
  for (let t = 0; t < length; t++) { engine.next(lr); left[t] = lr[0]; right[t] = lr[1]; }
  return { left, right };
}
