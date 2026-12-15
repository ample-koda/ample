// Twin of src/Ample.Audio/Mutable/Stmlib (the stmlib helpers of Mutable Instruments, MIT, ported for the macro block): single-precision float
// arithmetic as the C# code does it. Every float operation is rounded with Math.fround (f); a value stored in a Float32Array is rounded by the store.
// One float operation rounded from double gives the float result (+, -, *, / and sqrt), so the steps below give the same bits as the C#.
import { sin as engineSin, cos as engineCos, tan as engineTan } from './engine-math.mjs';

export const f = Math.fround;
/** (int) of a C# float or double: truncates toward zero. */
// the C cast of a float to an int; the same as x | 0 for every double (ToInt32 cuts toward zero), which this module writes in its hot code: a call
// that is not inlined takes its number in a box (#2744)
export const trunc = (x) => (x < 0 ? Math.ceil(x) : Math.floor(x)) | 0;
const PI_F_LOCAL = f(Math.PI);
export const PI_F = PI_F_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)

/** C# (float) of a uint or int. */
export const toFloat = f;

// StmDsp
export function interpolate(table, index, size, offset = 0) {
  index = f(index * size);
  const integral = (index | 0), fractional = f(index - integral);
  const a = table[offset + integral], b = table[offset + integral + 1];
  return f(a + f(f(b - a) * fractional));
}
export function interpolateHermite(table, index, size, offset = 0) {
  index = f(index * size);
  const i = (index | 0) + offset;
  const fr = f(index - (i - offset));
  const xm1 = table[i - 1], x0 = table[i], x1 = table[i + 1], x2 = table[i + 2];
  const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
  const a = f(f(w + v) + f(f(x2 - x0) * 0.5));
  const bNeg = f(w + a);
  return f(f(f(f(f(f(f(a * fr) - bNeg) * fr) + c)) * fr) + x0);
}
/** interpolateHermite(table, STM[0], size, offset), into STM[0] (#2744). */
export function interpolateHermiteCore(table, size, offset) {
  const index = f(STM[0] * size);
  const i = (index | 0) + offset;
  const fr = f(index - (i - offset));
  const xm1 = table[i - 1], x0 = table[i], x1 = table[i + 1], x2 = table[i + 2];
  const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
  const a = f(f(w + v) + f(f(x2 - x0) * 0.5));
  const bNeg = f(w + a);
  STM[0] = f(f(f(f(f(f(f(a * fr) - bNeg) * fr) + c)) * fr) + x0);
}
export function interpolateWrap(table, index, size) {
  index = f(index - (index | 0));
  index = f(index * size);
  const integral = (index | 0), fractional = f(index - integral);
  const a = table[integral], b = table[integral + 1];
  return f(a + f(f(b - a) * fractional));
}
/** interpolate(table, STM[0], size, offset), into STM[0] (no number into or out of the call, #2744). */
export function interpolateCore(table, size, offset) {
  const index = f(STM[0] * size), integral = (index | 0), fractional = f(index - integral);
  const a = table[offset + integral], b = table[offset + integral + 1];
  STM[0] = f(a + f(f(b - a) * fractional));
}
/** interpolateWrap(table, STM[0], size), into STM[0]. */
export function interpolateWrapCore(table, size) {
  let index = STM[0];
  index = f(index - (index | 0));
  index = f(index * size);
  const integral = (index | 0), fractional = f(index - integral);
  const a = table[integral], b = table[integral + 1];
  STM[0] = f(a + f(f(b - a) * fractional));
}
export const smoothStep = (v) => f(f(v * v) * f(3 - f(2 * v)));
export const crossfade = (a, b, fade) => f(a + f(f(b - a) * fade));
export const softLimit = (x) => f(f(x * f(27 + f(x * x))) / f(27 + f(f(9 * x) * x)));
export const softClip = (x) => (x < -3 ? -1 : x > 3 ? 1 : softLimit(x));
/** softLimit over io[0..size) in place, written out: no number into or out of a call per sample (#2744). */
export function softLimitBlock(io, size) {
  for (let i = 0; i < size; i++) { const x = io[i]; io[i] = f(f(x * f(27 + f(x * x))) / f(27 + f(f(9 * x) * x))); }
}
/** dst[i] = softLimit(f(src[i] * 0.5)) over [0, count), written out (#2744). */
export function softLimitHalf(src, dst, count) {
  for (let i = 0; i < count; i++) { const x = f(src[i] * 0.5); dst[i] = f(f(x * f(27 + f(x * x))) / f(27 + f(f(9 * x) * x))); }
}
export const clip16 = (x) => (x < -32768 ? -32768 : x > 32767 ? 32767 : x);
export const clipU16 = (x) => (x < 0 ? 0 : x > 65535 ? 65535 : x);
export const sqrtF = (x) => f(Math.sqrt(x));
export const softConvert = (x) => clip16((f(softLimit(f(x * 0.5)) * 32768) | 0));
export const constrain = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
/** ONE_POLE: returns the new output. */
export const onePole = (out, input, coefficient) => f(out + f(coefficient * f(input - out)));
export function slope(out, input, positive, negative) { const e = f(input - out); return f(out + f((e > 0 ? positive : negative) * e)); }
export function slew(out, input, delta) { let e = f(input - out); if (e > delta) e = delta; else if (e < -delta) e = -delta; return f(out + e); }
export const minF = (a, b) => Math.min(a, b);
export const maxF = (a, b) => Math.max(a, b);
export const absF = (x) => Math.abs(x);

export function interpolate824i16(table, phase) {
  const i = phase >>> 24, a = table[i], b = table[i + 1];
  return (a + (Math.imul(b - a, (phase >>> 8) & 0xffff) >> 16)) << 16 >> 16;
}
export function interpolate824u8(table, phase) {
  const i = phase >>> 24, a = table[i], b = table[i + 1];
  return ((a << 8) + (Math.imul(b - a, phase & 0xffffff) >> 16) - 32768) << 16 >> 16;
}
export function interpolate88(table, index) {
  const a = table[index >> 8], b = table[(index >> 8) + 1];
  return (a + (Math.imul(b - a, index & 0xff) >> 8)) << 16 >> 16;
}
export function interpolate1022(table, phase) {
  const i = phase >>> 22, a = table[i], b = table[i + 1];
  return (a + (Math.imul(b - a, (phase >>> 6) & 0xffff) >> 16)) << 16 >> 16;
}
export function interpolate115(table, phase) {
  const a = table[phase >> 5], b = table[(phase >> 5) + 1];
  return (a + (Math.imul(b - a, phase & 0x1f) >> 5)) << 16 >> 16;
}
export const mixI16 = (a, b, balance) => ((Math.imul(a, 65535 - balance) + Math.imul(b, balance)) >> 16) << 16 >> 16;

/** stmlib Random as an instance (StmRandom.cs). */
export class StmRandom {
  constructor(seed = 0x21) { this.state = seed >>> 0; this.float = 0; }
  seed(s) { this.state = s >>> 0; }
  getWord() { this.state = (Math.imul(this.state, 1664525) + 1013904223) >>> 0; return this.state; }
  getSample() { return (this.getWord() >>> 16) << 16 >> 16; }
  getFloat() { return f(f(this.getWord()) / 4294967296); }
  /** getWord into this.state only: no number out of the call (#2744); read the word from this.state. */
  nextWord() { this.state = (Math.imul(this.state, 1664525) + 1013904223) >>> 0; }
  /** getFloat into this.float: no number out of the call (#2744). */
  nextFloat() { this.state = (Math.imul(this.state, 1664525) + 1013904223) >>> 0; this.float = f(f(this.state) / 4294967296); }
}

/**
 * ParameterInterpolator over a field of an object (the C# ref float). `byStep` gives the constructor with a step fraction.
 */
export class Interp {
  constructor(owner, key, newValue, size, byStep = false) {
    this.o = owner; this.k = key;
    const d = f(newValue - owner[key]);
    this.inc = byStep ? f(d * size) : f(d / size);
  }
  next() { const v = f(this.o[this.k] + this.inc); this.o[this.k] = v; return v; }
  subsample(t) { return f(this.o[this.k] + f(this.inc * t)); }
}

// Polyblep
export const thisBlepSample = (t) => f(f(0.5 * t) * t);
export function nextBlepSample(t) { t = f(1 - t); return f(f(-0.5 * t) * t); }
export function nextIntegratedBlepSample(t) {
  const t1 = f(0.5 * t), t2 = f(t1 * t1), t4 = f(t2 * t2);
  return f(f(f(0.1875 - t1) + f(1.5 * t2)) - t4);
}
export const thisIntegratedBlepSample = (t) => nextIntegratedBlepSample(f(1 - t));

export class CosineOscillator {
  constructor() { this.y1 = 0; this.y0 = 0; this.iir = 0; this.initialAmplitude = 0; }
  get value() { return f(this.y1 + 0.5); }
  init(exact, frequency) {
    if (exact) {
      this.iir = f(2 * f(engineCos(f(f(2 * PI_F_LOCAL) * frequency))));
      this.initialAmplitude = f(this.iir * 0.25);
    } else this.initApproximate(frequency);
    this.start();
  }
  initApproximate(frequency) {
    let sign = 16;
    frequency = f(frequency - 0.25);
    if (frequency < 0) frequency = -frequency;
    else if (frequency > 0.5) frequency = f(frequency - 0.5);
    else sign = -16;
    this.iir = f(f(sign * frequency) * f(1 - f(2 * frequency)));
    this.initialAmplitude = f(this.iir * 0.25);
  }
  start() { this.y1 = this.initialAmplitude; this.y0 = 0.5; }
  next() {
    const temp = this.y0;
    this.y0 = f(f(this.iir * this.y0) - this.y1);
    this.y1 = temp;
    return f(temp + 0.5);
  }
}

export class DelayLine {
  constructor(maxDelay) { this.maxDelay = maxDelay; this.line = new Float32Array(maxDelay); this.io = new Float64Array(2); this.reset(); }
  init() { this.reset(); }
  reset() { this.line.fill(0); this.delay = 1; this.writePtr = 0; }
  setDelay(d) { this.delay = d; }
  write(sample) { this.line[this.writePtr] = sample; this.writePtr = (this.writePtr - 1 + this.maxDelay) % this.maxDelay; }
  allpass(sample, allpassDelay, coefficient) {
    const read = this.line[(this.writePtr + allpassDelay) % this.maxDelay];
    const w = f(sample + f(coefficient * read));
    this.write(w);
    return f(f(-w * coefficient) + read);
  }
  writeRead(sample, readDelay) { this.write(sample); return this.readF(readDelay); }
  read() { return this.line[(this.writePtr + this.delay) % this.maxDelay]; }
  readI(d) { return this.line[(this.writePtr + d) % this.maxDelay]; }
  readF(readDelay) {
    const integral = (readDelay | 0), fractional = f(readDelay - integral);
    const a = this.line[(this.writePtr + integral) % this.maxDelay], b = this.line[(this.writePtr + integral + 1) % this.maxDelay];
    return f(a + f(f(b - a) * fractional));
  }
  // write, readF, readHermite and allpass with their numbers in this.io (a result in io[0]): no number into or out of a call (#2744)
  writeCore() { this.line[this.writePtr] = this.io[0]; this.writePtr = (this.writePtr - 1 + this.maxDelay) % this.maxDelay; }
  readFCore() {
    const readDelay = this.io[0], integral = (readDelay | 0), fractional = f(readDelay - integral);
    const a = this.line[(this.writePtr + integral) % this.maxDelay], b = this.line[(this.writePtr + integral + 1) % this.maxDelay];
    this.io[0] = f(a + f(f(b - a) * fractional));
  }
  readHermiteCore() {
    const readDelay = this.io[0], integral = (readDelay | 0), fr = f(readDelay - integral), m = this.maxDelay, l = this.line;
    const t = this.writePtr + integral + m;
    const xm1 = l[(t - 1) % m], x0 = l[t % m], x1 = l[(t + 1) % m], x2 = l[(t + 2) % m];
    const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
    const a = f(f(w + v) + f(f(x2 - x0) * 0.5)), bNeg = f(w + a);
    this.io[0] = f(f(f(f(f(f(f(a * fr) - bNeg) * fr) + c)) * fr) + x0);
  }
  allpassCore(allpassDelay) {
    const coefficient = this.io[1], read = this.line[(this.writePtr + allpassDelay) % this.maxDelay];
    const w = f(this.io[0] + f(coefficient * read));
    this.line[this.writePtr] = w; this.writePtr = (this.writePtr - 1 + this.maxDelay) % this.maxDelay;
    this.io[0] = f(f(-w * coefficient) + read);
  }
  readHermite(readDelay) {
    const integral = (readDelay | 0), fr = f(readDelay - integral), m = this.maxDelay, l = this.line;
    const t = this.writePtr + integral + m;
    const xm1 = l[(t - 1) % m], x0 = l[t % m], x1 = l[(t + 1) % m], x2 = l[(t + 2) % m];
    const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
    const a = f(f(w + v) + f(f(x2 - x0) * 0.5)), bNeg = f(w + a);
    return f(f(f(f(f(f(f(a * fr) - bNeg) * fr) + c)) * fr) + x0);
  }
}

export class HysteresisQuantizer {
  constructor() { this.q = 0; }
  init() { this.q = 0; }
  process(value, numSteps, hysteresis = 0.25, baseStep = 0) {
    value = f(value * (numSteps - 1));
    value = f(value + baseStep);
    const feedback = value > this.q ? -hysteresis : hysteresis;
    let q = (f(f(value + feedback) + 0.5) | 0);
    q = constrain(q, 0, numSteps - 1);
    this.q = q;
    return q;
  }
}
export class HysteresisQuantizer2 {
  // value starts as NaN (it is written before processCore reads it), so its field holds doubles from the start (#2774)
  constructor() { this.numSteps = 0; this.hysteresis = 0; this.scale = 0; this.offset = 0; this.quantizedValue = 0; this.value = NaN; }
  /** process(this.value, 0): the number in a field, not an argument (#2744); the same steps. */
  processCore() {
    let value = f(this.value * this.scale);
    value = f(value + this.offset);
    value = f(value + 0);
    const sign = value > this.quantizedValue ? -1 : 1;
    let q = f(f(value + f(sign * this.hysteresis)) + 0.5) | 0;
    q = q < 0 ? 0 : q > this.numSteps - 1 ? this.numSteps - 1 : q;
    this.quantizedValue = q;
    return q;
  }
  init(steps, hysteresis, symmetric) {
    this.numSteps = steps; this.hysteresis = f(hysteresis);
    this.scale = symmetric ? steps - 1 : steps; this.offset = symmetric ? 0 : -0.5; this.quantizedValue = 0;
  }
  process(value, baseStep = 0) {
    value = f(value * this.scale);
    value = f(value + this.offset);
    value = f(value + baseStep);
    const sign = value > this.quantizedValue ? -1 : 1;
    let q = (f(f(value + f(sign * this.hysteresis)) + 0.5) | 0);
    q = constrain(q, 0, this.numSteps - 1);
    this.quantizedValue = q;
    return q;
  }
}
export class HysteresisFilter {
  constructor() { this.value = 0; this.threshold = 0; }
  init(t) { this.value = 0; this.threshold = f(t); }
  process(value, withThreshold = this.threshold) {
    if (withThreshold === 0) this.value = value;
    else {
      const e = f(value - this.value);
      if (e > withThreshold) this.value = f(value - withThreshold);
      else if (e < -withThreshold) this.value = f(value + withThreshold);
    }
    return this.value;
  }
}
export class Limiter {
  constructor() { this.peak = 0.5; }
  init() { this.peak = 0.5; }
  process(preGain, io) {
    for (let i = 0; i < io.length; i++) {
      const s = f(io[i] * preGain);
      this.peak = slope(this.peak, Math.abs(s), f(0.05), f(0.00002));
      const gain = this.peak <= 1 ? 1 : f(1 / this.peak);
      io[i] = f(f(s * gain) * f(0.8));
    }
  }
}

const bits = new DataView(new ArrayBuffer(4));
const floatBits = (x) => { bits.setFloat32(0, x); return bits.getUint32(0); };
const bitsFloat = (u) => { bits.setUint32(0, u >>> 0); return bits.getFloat32(0); };
export function fastRsqrtCarmack(x) {
  let i = floatBits(x);
  i = (0x5f3759df - (i >>> 1)) >>> 0;
  let y = bitsFloat(i);
  const x2 = f(x * 0.5);
  y = f(y * f(1.5 - f(f(x2 * y) * y)));
  return y;
}
export function fastRsqrtAccurate(fp0) {
  const q = floatBits(fp0);
  let fp2 = bitsFloat((0x5F3997BB - ((q >>> 1) & 0x3FFFFFFF)) >>> 0);
  const fp1 = f(f(1.5 * fp0) - fp0);
  let fp3 = f(fp2 * fp2);
  if (fp0 < f(1.0e-38)) return fp0 > 0 ? fp2 : 1000;
  fp3 = f(1.5 - f(fp1 * fp3)); fp2 = f(fp2 * fp3);
  fp3 = f(fp2 * fp2); fp3 = f(1.5 - f(fp1 * fp3)); fp2 = f(fp2 * fp3);
  fp3 = f(fp2 * fp2); fp3 = f(1.5 - f(fp1 * fp3));
  return f(fp2 * fp3);
}

// Units: lut_pitch_ratio_high/low, made as the C# makes them (2 ** (x / 12) printed with 10 digits, then rounded to float) from the same text
import { PITCH_RATIO_HIGH, PITCH_RATIO_LOW } from './macro-pitch-tables.mjs';
export function semitonesToRatio(semitones) {
  const pitch = f(semitones + 128), integral = (pitch | 0), fractional = f(pitch - integral);
  return f(PITCH_RATIO_HIGH[integral] * PITCH_RATIO_LOW[(f(fractional * 256) | 0)]);
}
/** buffer.subarray(start, end), each view made once and kept (#2744: a view a block is garbage). */
export class Views {
  constructor(buffer) { this.buffer = buffer; this.made = new Map(); }
  at(start, end) {
    const key = start * 65536 + end;
    let view = this.made.get(key);
    if (view === undefined) { view = this.buffer.subarray(start, end); this.made.set(key, view); }
    return view;
  }
}
/** The views buffer.subarray(0, n) for n = 0..buffer.length, made once: a block of n samples takes views[n] and makes no view (#2744). */
export const viewsOf = (buffer) => Array.from({ length: buffer.length + 1 }, (_, n) => buffer.subarray(0, n));

/** The register of the core forms below: the number in and out (a number into or out of a call that is not inlined is a box, #2744). */
export const STM = new Float64Array(2);
/** semitonesToRatio of STM[0], into STM[0]. */
export function semitonesToRatioCore() {   // trunc as | 0 (the same, see trunc): a smaller body that the big renders can still inline (#2744)
  const pitch = f(STM[0] + 128), integral = pitch | 0, fractional = f(pitch - integral);
  STM[0] = f(PITCH_RATIO_HIGH[integral] * PITCH_RATIO_LOW[f(fractional * 256) | 0]);
}
export function semitonesToRatioSafe(semitones) {
  let scale = 1;
  while (semitones > 120) { semitones = f(semitones - 120); scale = f(scale * 1024); }
  while (semitones < -120) { semitones = f(semitones + 120); scale = f(scale * f(1 / 1024)); }
  return f(scale * semitonesToRatio(semitones));
}
export const exp2Safe = (v) => semitonesToRatioSafe(f(v * 12));

// Filters
export const LP = 0, BP = 1, BPN = 2, HP = 3;
export const EXACT = 0, ACCURATE = 1, FAST = 2, DIRTY = 3;
const P = Math.PI;
const DIRTY_A_LOCAL = f(f(3.736e-01) * P * P * P), FAST_A_LOCAL = f(f(3.260e-01) * P * P * P), FAST_B_LOCAL = f(f(1.823e-01) * P * P * P * P * P);
export const FAST_B = FAST_B_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)
export const FAST_A = FAST_A_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)
export const DIRTY_A = DIRTY_A_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)
const ACC_A = f(f(3.333314036e-01) * P * P * P), ACC_B = f(f(1.333923995e-01) * P * P * P * P * P), ACC_C = f(f(5.33740603e-02) * P * P * P * P * P * P * P);
const ACC_D = f(f(2.900525e-03) * P * P * P * P * P * P * P * P * P), ACC_E = f(f(9.5168091e-03) * P * P * P * P * P * P * P * P * P * P * P);
export function tanApprox(approximation, fr) {
  switch (approximation) {
    case EXACT: fr = fr < f(0.497) ? fr : f(0.497); return f(engineTan(f(PI_F_LOCAL * fr)));
    case DIRTY: return f(fr * f(PI_F_LOCAL + f(f(DIRTY_A_LOCAL * fr) * fr)));
    case FAST: { const f2 = f(fr * fr); return f(fr * f(PI_F_LOCAL + f(f2 * f(FAST_A_LOCAL + f(FAST_B_LOCAL * f2))))); }
    default: {
      const f2 = f(fr * fr);
      return f(fr * f(PI_F_LOCAL + f(f2 * f(ACC_A + f(f2 * f(ACC_B + f(f2 * f(ACC_C + f(f2 * f(ACC_D + f(f2 * ACC_E)))))))))));
    }
  }
}
/** tanApprox(approximation, STM[0]), into STM[0] (no number into or out of the call, #2744). */
export function tanApproxCore(approximation) {
  let fr = STM[0];
  switch (approximation) {
    case EXACT: fr = fr < f(0.497) ? fr : f(0.497); STM[0] = f(engineTan(f(PI_F_LOCAL * fr))); return;
    case DIRTY: STM[0] = f(fr * f(PI_F_LOCAL + f(f(DIRTY_A_LOCAL * fr) * fr))); return;
    case FAST: { const f2 = f(fr * fr); STM[0] = f(fr * f(PI_F_LOCAL + f(f2 * f(FAST_A_LOCAL + f(FAST_B_LOCAL * f2))))); return; }
    default: {
      const f2 = f(fr * fr);
      STM[0] = f(fr * f(PI_F_LOCAL + f(f2 * f(ACC_A + f(f2 * f(ACC_B + f(f2 * f(ACC_C + f(f2 * f(ACC_D + f(f2 * ACC_E)))))))))));
    }
  }
}
export class DcBlocker {
  constructor() { this.pole = 0; this.x = 0; this.y = 0; }
  init(pole) { this.x = 0; this.y = 0; this.pole = f(pole); }
  process(io) {
    let lx = this.x, ly = this.y;
    for (let i = 0; i < io.length; i++) { const old = lx; lx = io[i]; ly = f(f(f(ly * this.pole) + lx) - old); io[i] = ly; }
    this.x = lx; this.y = ly;
  }
}
export class OnePoleFilter {
  constructor() { this.g = 0; this.gi = 0; this.state = 0; this.io = new Float64Array(1); }
  // setF and process with the number in this.io[0] (and the result there): no number into or out of the call (#2744), the same steps
  setFCore(approximation) { STM[0] = this.io[0]; tanApproxCore(approximation); this.g = STM[0]; this.gi = f(1 / f(1 + this.g)); }
  processCore(mode) {
    const input = this.io[0], lp = f(f(f(this.g * input) + this.state) * this.gi);
    this.state = f(f(this.g * f(input - lp)) + lp);
    this.io[0] = mode === LP ? lp : mode === HP ? f(input - lp) : 0;
  }
  init() { this.setF(DIRTY, f(0.01)); this.reset(); }
  reset() { this.state = 0; }
  setF(approximation, fr) { this.g = tanApprox(approximation, fr); this.gi = f(1 / f(1 + this.g)); }
  process(mode, input) {
    const lp = f(f(f(this.g * input) + this.state) * this.gi);
    this.state = f(f(this.g * f(input - lp)) + lp);
    return mode === LP ? lp : mode === HP ? f(input - lp) : 0;
  }
  // the loop through processCore (#2744: a number passed to or from process() is a box when V8 does not inline it)
  processBuffer(mode, io) { const r = this.io; for (let i = 0; i < io.length; i++) { r[0] = io[i]; this.processCore(mode); io[i] = r[0]; } }
}
export class Svf {
  constructor() { this.g = 0; this.r = 0; this.h = 0; this.s1 = 0; this.s2 = 0; this.hp = 0; this.bp = 0; this.lp = 0; this.io = new Float64Array(2); }
  // setFQ and process with the numbers in this.io (the result in io[0]): no number into or out of the call (#2744), the same steps
  setFQCore(approximation) {
    STM[0] = this.io[0]; tanApproxCore(approximation);
    const g = STM[0];
    this.g = g; this.r = f(1 / this.io[1]); this.h = f(1 / f(f(1 + f(this.r * g)) + f(g * g)));
  }
  processCore(mode) {
    const g = this.g, input = this.io[0];
    const hp = f(f(f(f(input - f(this.r * this.s1)) - f(g * this.s1)) - this.s2) * this.h);
    const bp = f(f(g * hp) + this.s1);
    this.s1 = f(f(g * hp) + bp);
    const lp = f(f(g * bp) + this.s2);
    this.s2 = f(f(g * bp) + lp);
    this.hp = hp; this.bp = bp; this.lp = lp;
    this.io[0] = mode === LP ? lp : mode === BP ? bp : mode === BPN ? f(bp * this.r) : hp;
  }
  init() { this.setFQ(DIRTY, f(0.01), 100); this.reset(); }
  reset() { this.s1 = 0; this.s2 = 0; }
  set(o) { this.g = o.g; this.r = o.r; this.h = o.h; }
  setGRH(g, r, h) { this.g = g; this.r = r; this.h = h; }
  setGR(g, r) { this.g = g; this.r = r; this.h = f(1 / f(f(1 + f(r * g)) + f(g * g))); }
  setGQ(g, resonance) { this.g = g; this.r = f(1 / resonance); this.h = f(1 / f(f(1 + f(this.r * g)) + f(g * g))); }
  setFQ(approximation, fr, resonance) {
    const g = tanApprox(approximation, fr);
    this.g = g; this.r = f(1 / resonance); this.h = f(1 / f(f(1 + f(this.r * g)) + f(g * g)));
  }
  pick(mode, hp, bp, lp) { return mode === LP ? lp : mode === BP ? bp : mode === BPN ? f(bp * this.r) : hp; }
  step(input) {
    const g = this.g;
    const hp = f(f(f(f(input - f(this.r * this.s1)) - f(g * this.s1)) - this.s2) * this.h);
    const bp = f(f(g * hp) + this.s1);
    this.s1 = f(f(g * hp) + bp);
    const lp = f(f(g * bp) + this.s2);
    this.s2 = f(f(g * bp) + lp);
    this.hp = hp; this.bp = bp; this.lp = lp;
  }
  process(mode, input) { this.step(input); return this.pick(mode, this.hp, this.bp, this.lp); }
  /** Process with two modes: returns [out1, out2]. */
  process2(mode1, mode2, input) { this.step(input); return [this.pick(mode1, this.hp, this.bp, this.lp), this.pick(mode2, this.hp, this.bp, this.lp)]; }
  // the loops below go through processCore with the sample in io[0] (#2744: a number passed to or from process() or step() is a box when V8
  // does not inline the call, which depends on its budget), the same steps
  processBuffer(mode, input, output, n = output.length) {
    const io = this.io;
    for (let i = 0; i < n; i++) { io[0] = input[i]; this.processCore(mode); output[i] = io[0]; }
  }
  processAdd(mode, input, output, gain, n = output.length) {
    const io = this.io;
    for (let i = 0; i < n; i++) { io[0] = input[i]; this.processCore(mode); output[i] = f(output[i] + f(gain * io[0])); }
  }
  processStride(mode, input, output, size, stride, offset = 0) {
    const io = this.io;
    for (let i = 0, at = offset; i < size; i++, at += stride) { io[0] = input[at]; this.processCore(mode); output[at] = io[0]; }
  }
  processTwo(mode, input, out1, out2, gain1, gain2, n = input.length) {
    const io = this.io;
    for (let i = 0; i < n; i++) {
      io[0] = input[i]; this.processCore(mode);
      const value = io[0];
      out1[i] = f(out1[i] + f(value * gain1));
      out2[i] = f(out2[i] + f(value * gain2));
    }
  }
  processMultimode(input, output, mode, n = output.length) {
    const hpGain = mode < 0.5 ? f(-mode * 2) : f(-2 + f(mode * 2));
    const lpGain = mode < 0.5 ? f(1 - f(mode * 2)) : 0;
    const bpGain = mode < 0.5 ? 0 : f(f(mode * 2) - 1);
    const io = this.io;
    for (let i = 0; i < n; i++) {
      io[0] = input[i]; this.processCore(LP);   // step(input[i]) with the sample in io[0] (#2744)
      output[i] = f(f(f(hpGain * this.hp) + f(bpGain * this.bp)) + f(lpGain * this.lp));
    }
  }
  processMultimodeLpToHp(input, output, mode, n = output.length) {
    const hpGain = Math.min(f(f(-mode * 2) + 1), 0);
    const bpGain = f(1 - f(2 * Math.abs(f(mode - 0.5))));
    const lpGain = Math.max(f(1 - f(mode * 2)), 0);
    const io = this.io;
    for (let i = 0; i < n; i++) {
      io[0] = input[i]; this.processCore(LP);   // step(input[i]) with the sample in io[0] (#2744)
      output[i] = f(f(f(hpGain * this.hp) + f(bpGain * this.bp)) + f(lpGain * this.lp));
    }
  }
}
export class NaiveSvf {
  constructor() { this.f = 0; this.damp = 0; this.lp = 0; this.bp = 0; this.hp = 0; this.bpn = 0; this.io = new Float64Array(2); }
  // setFQ and process with the numbers in this.io (the result in io[0]): no number into or out of the call (#2744), the same steps
  setFQCore(approximation) {
    let frequency = this.io[0];
    if (approximation === EXACT) {
      frequency = frequency < f(0.497) ? frequency : f(0.497);
      this.f = f(2 * f(engineSin(f(PI_F_LOCAL * frequency))));
    } else {
      frequency = frequency < f(0.158) ? frequency : f(0.158);
      this.f = f(f(2 * PI_F_LOCAL) * frequency);
    }
    this.damp = f(1 / this.io[1]);
  }
  processCore(mode) {
    const input = this.io[0], bpn = f(this.bp * this.damp), notch = f(input - bpn);
    this.lp = f(this.lp + f(this.f * this.bp));
    const hp = f(notch - this.lp);
    this.bp = f(this.bp + f(this.f * hp));
    this.hp = hp; this.bpn = bpn;
    this.io[0] = mode === LP ? this.lp : mode === BP ? this.bp : mode === BPN ? bpn : hp;
  }
  init() { this.setFQ(DIRTY, f(0.01), 100); this.reset(); }
  reset() { this.lp = 0; this.bp = 0; }
  setFQ(approximation, frequency, resonance) {
    if (approximation === EXACT) {
      frequency = frequency < f(0.497) ? frequency : f(0.497);
      this.f = f(2 * f(engineSin(f(PI_F_LOCAL * frequency))));
    } else {
      frequency = frequency < f(0.158) ? frequency : f(0.158);
      this.f = f(f(2 * PI_F_LOCAL) * frequency);
    }
    this.damp = f(1 / resonance);
  }
  step(input) {
    const bpn = f(this.bp * this.damp), notch = f(input - bpn);
    this.lp = f(this.lp + f(this.f * this.bp));
    const hp = f(notch - this.lp);
    this.bp = f(this.bp + f(this.f * hp));
    this.hp = hp; this.bpn = bpn;
  }
  pick(mode) { return mode === LP ? this.lp : mode === BP ? this.bp : mode === BPN ? this.bpn : this.hp; }
  process(mode, input) { this.step(input); return this.pick(mode); }
  // the loops go through processCore with the sample in io[0] (#2744: a number passed to or from step() or process() is a box when V8 does not
  // inline the call), the same steps
  processBuffer(mode, input, output, n = output.length) {
    const io = this.io;
    for (let i = 0; i < n; i++) { io[0] = input[i]; this.processCore(mode); output[i] = io[0]; }
  }
  split(input, low, high, n = input.length) {
    const io = this.io;
    for (let i = 0; i < n; i++) { io[0] = input[i]; this.processCore(LP); low[i] = this.lp; high[i] = this.hp; }
  }
  processDecimate(mode, input, output, decimate, n = input.length) {
    let k = decimate - 1, o = 0;
    const io = this.io;
    for (let i = 0; i < n; i++) {
      io[0] = input[i]; this.processCore(LP);
      if (++k === decimate) { output[o++] = this.pick(mode); k = 0; }
    }
  }
}
export class ModifiedSvf {
  constructor() { this.f = 0; this.fq = 0; this.x = 0; this.lp = 0; this.bp = 0; }
  init() { this.reset(); }
  reset() { this.lp = 0; this.bp = 0; }
  setFFq(fr, fq) { this.f = fr; this.fq = fq; this.x = 0; }
  processBuffer(mode, input, output, n = output.length) {
    const band = mode === BP || mode === BPN, fr = this.f, fq = this.fq;
    for (let i = 0; i < n; i++) {
      this.lp = f(this.lp + f(fr * this.bp));
      this.bp = f(this.bp + f(f(f(-fq * this.bp) - f(fr * this.lp)) + input[i]));
      if (band) this.bp = f(this.bp + this.x);
      this.x = input[i];
      output[i] = mode === LP ? f(this.lp * fr) : mode === BP ? f(this.bp * fr) : mode === BPN ? f(this.bp * fq)
        : f(f(this.x - f(this.lp * fr)) - f(this.bp * fq));
    }
  }
}
export class CrossoverSvf {
  constructor() { this.f = 0; this.fq = 0; this.reset(); }
  init() { this.reset(); }
  reset() { this.lp1 = 0; this.bp1 = 0; this.lp2 = 0; this.bp2 = 0; this.x1 = 0; this.x2 = 0; }
  setFFq(fr, fq) { this.f = fr; this.fq = fq; }
  processBuffer(mode, input, output, n = output.length) {
    const band = mode === BP || mode === BPN, fr = this.f, fq = this.fq;
    const pick = (lp, bp, x) => (mode === LP ? f(lp * fr) : mode === BP ? f(bp * fr) : mode === BPN ? f(bp * fq) : f(f(x - f(lp * fr)) - f(bp * fq)));
    for (let i = 0; i < n; i++) {
      this.lp1 = f(this.lp1 + f(fr * this.bp1));
      this.bp1 = f(this.bp1 + f(f(f(-fq * this.bp1) - f(fr * this.lp1)) + input[i]));
      if (band) this.bp1 = f(this.bp1 + this.x1);
      this.x1 = input[i];
      const y = pick(this.lp1, this.bp1, this.x1);
      this.lp2 = f(this.lp2 + f(fr * this.bp2));
      this.bp2 = f(this.bp2 + f(f(f(-fq * this.bp2) - f(fr * this.lp2)) + y));
      if (band) this.bp2 = f(this.bp2 + this.x2);
      this.x2 = y;
      output[i] = pick(this.lp2, this.bp2, this.x2);
    }
  }
}
