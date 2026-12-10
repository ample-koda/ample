// Jezar's Freeverb (public domain) as `room { model freeverb }` in the browser: twin of ReverbFreeverb.Process (src/Ample.Audio/Engine/ReverbFreeverb.cs),
// the same single-precision floats in the same order (every step through Math.fround), with the original's flush of denormal values.
// Eight lowpass-feedback combs in parallel and four all-passes in series per side, the right side 23 samples longer, the input the sum of both sides x 0.015.

const f = Math.fround;
/** The comb and all-pass lengths of the left side at 44.1 kHz (tuning.h), and the stereo spread. */
export const COMBS = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
export const ALL_PASSES = [556, 441, 341, 225];
export const STEREO_SPREAD = 23;
const FIXED_GAIN = f(0.015), SCALE_WET = 3, SCALE_DRY = 2, SCALE_DAMP = f(0.4), SCALE_ROOM = f(0.28), OFFSET_ROOM = f(0.7), FREEZE_MODE = 0.5;
const MIN_NORMAL = 1.1754943508222875e-38;

/** A delay length at a rate: the original at 44.1 kHz, otherwise the same time in whole samples (twin of ReverbFreeverb.Length). */
export function freeverbLength(tuning, rate) {
  return rate === 44100 ? tuning : Math.max(1, Math.floor((tuning * rate + 22050) / 44100));
}

// denormals.h: a float with all exponent bits zero (a denormal or zero) becomes 0
const undenormalise = (v) => (Math.abs(v) < MIN_NORMAL ? 0 : v);

/** The coefficients of the original's update() (twin of ReverbFreeverb.Coefficients). */
export function freeverbCoefficients(k, frozen) {
  const roomSize = f(f(f(k.roomSize) * SCALE_ROOM) + OFFSET_ROOM), damp = f(f(k.damping) * SCALE_DAMP);
  const wet = f(f(k.wet) * SCALE_WET), dry = f(f(k.dry) * SCALE_DRY), width = f(k.width);
  const wet1 = f(wet * f(f(width / 2) + 0.5)), wet2 = f(wet * f(f(1 - width) / 2));
  const damp1 = frozen ? 0 : damp;
  return { feedback: frozen ? 1 : roomSize, damp1, damp2: f(1 - damp1), gain: frozen ? 0 : FIXED_GAIN, wet1, wet2, dry };
}

function comb(size) {
  const buffer = new Float32Array(size);
  let store = 0, index = 0;
  return (input, c) => {
    const output = undenormalise(buffer[index]);
    store = undenormalise(f(f(output * c.damp2) + f(store * c.damp1)));
    buffer[index] = f(input + f(store * c.feedback));
    if (++index >= size) index = 0;
    return output;
  };
}

function allPass(size) {
  const buffer = new Float32Array(size);
  let index = 0;
  return (input) => {
    const bufOut = undenormalise(buffer[index]);
    const output = f(-input + bufOut);
    buffer[index] = f(input + f(bufOut * 0.5));
    if (++index >= size) index = 0;
    return output;
  };
}

/**
 * The room one frame at a time (the live worklet and the offline render run this same model): configure(k) takes new knobs and keeps the tail,
 * next(inL, inR, frozen) gives the two outputs of one frame (full scale 1.0, the dry sound mixed in as the original does), clear() empties it.
 */
export class FreeverbModel {
  constructor(rate) {
    this.combL = COMBS.map((t) => comb(freeverbLength(t, rate))); this.combR = COMBS.map((t) => comb(freeverbLength(t + STEREO_SPREAD, rate)));
    this.passL = ALL_PASSES.map((t) => allPass(freeverbLength(t, rate))); this.passR = ALL_PASSES.map((t) => allPass(freeverbLength(t + STEREO_SPREAD, rate)));
    this.rate = rate; this.out = [0, 0];
    this.configure({ roomSize: 0.5, damping: 0.5, width: 1, wet: 0.333, dry: 0.5 });
  }

  configure(k) { this.plain = freeverbCoefficients(k, false); this.held = freeverbCoefficients(k, true); }

  clear() { Object.assign(this, new FreeverbModel(this.rate), { plain: this.plain, held: this.held }); }

  /** One frame; the array it returns is reused by the next call. */
  next(left, right, frozen) {
    const c = frozen ? this.held : this.plain, inL = f(left), inR = f(right);
    let outL = 0, outR = 0;
    const input = f(f(inL + inR) * c.gain);
    for (let n = 0; n < this.combL.length; n++) {
      outL = f(outL + this.combL[n](input, c));
      outR = f(outR + this.combR[n](input, c));
    }
    for (let n = 0; n < this.passL.length; n++) {
      outL = this.passL[n](outL);
      outR = this.passR[n](outR);
    }
    this.out[0] = f(f(f(outL * c.wet1) + f(outR * c.wet2)) + f(inL * c.dry));
    this.out[1] = f(f(f(outR * c.wet1) + f(outL * c.wet2)) + f(inR * c.dry));
    return this.out;
  }
}

/** Whether a freeze level (0..1) holds the room: the original's mode from 0.5 on, compared as a float (twin of ReverbFreeverb.Frozen). */
export const freeverbFrozen = (level) => f(level) >= FREEZE_MODE;

/**
 * The reverb of a stereo pair, full scale 1.0 (processreplace): [left, right] Float32Arrays with the dry sound mixed in as the original does.
 * freeze(i) is the mode per frame (0..1); from 0.5 the room holds.
 */
export function freeverbProcess(k, left, right, rate, freeze = () => 0) {
  const model = k.flavour === 'stk' ? new FreeverbStkModel(rate) : new FreeverbModel(rate);
  model.configure(k);
  const Out = k.flavour === 'stk' ? Float64Array : Float32Array;
  const length = left.length, outLeft = new Out(length), outRight = new Out(length);
  for (let i = 0; i < length; i++) {
    const [l, r] = model.next(left[i], right[i], freeverbFrozen(freeze(i)));
    outLeft[i] = l;
    outRight[i] = r;
  }
  return [outLeft, outRight];
}

// The FreeVerb of the Synthesis ToolKit (STK 6aacd35, MIT-style licence) as `freeverb { flavour stk }`: twin of ReverbFreeverbStk
// (src/Ample.Audio/Engine/ReverbFreeverbStk.cs), doubles in the same order. Each comb adds its new value to the sum, one mix knob, the lengths floored at
// other rates with an unscaled spread of 23.
export const STK_COMBS = [1617, 1557, 1491, 1422, 1356, 1277, 1188, 1116];
export const STK_ALL_PASSES = [225, 556, 441, 341];
/** The start values of the STK constructor: the defaults of the flavour when a knob is not written. */
export const STK_DEFAULTS = { roomSize: 0.75, damping: 0.25, mix: 0.75 };

/** A delay length at a rate as the STK constructor scales it (twin of ReverbFreeverbStk.Length). */
export function stkLength(tuning, rate) {
  const scale = rate / 44100.0;
  return scale === 1.0 ? tuning : Math.max(1, Math.floor(scale * tuning));
}

/** update() of FreeVerb.cpp (twin of ReverbFreeverbStk.Update). */
export function stkCoefficients(k, frozen) {
  let wet = 3 * k.mix, dry = 2 * (1.0 - k.mix);
  wet /= wet + dry;
  dry /= wet + dry;
  const wet1 = wet * (k.width / 2.0 + 0.5), wet2 = wet * (1.0 - k.width) / 2.0;
  const damp = frozen ? 0.0 : k.damping * 0.4;
  return { feedback: frozen ? 1.0 : k.roomSize * 0.28 + 0.7, b0: 1.0 - damp, a1: -damp, gain: frozen ? 0.0 : 0.015, wet1, wet2, dry };
}

/** The STK room one frame at a time, the same shape as FreeverbModel (configure, clear, next). */
export class FreeverbStkModel {
  constructor(rate) {
    const lengths = (table, extra) => table.map((t) => stkLength(t, rate) + extra);
    this.combL = lengths(STK_COMBS, 0).map((n) => new Float64Array(n)); this.combR = lengths(STK_COMBS, STEREO_SPREAD).map((n) => new Float64Array(n));
    this.passL = lengths(STK_ALL_PASSES, 0).map((n) => new Float64Array(n)); this.passR = lengths(STK_ALL_PASSES, STEREO_SPREAD).map((n) => new Float64Array(n));
    this.lowL = new Float64Array(8); this.lowR = new Float64Array(8);
    this.combAt = new Int32Array(16); this.passAt = new Int32Array(8);
    this.out = [0, 0];
    this.configure({ roomSize: STK_DEFAULTS.roomSize, damping: STK_DEFAULTS.damping, width: 1, mix: STK_DEFAULTS.mix });
  }

  configure(k) { this.plain = stkCoefficients(k, false); this.held = stkCoefficients(k, true); }

  clear() {
    for (const b of [...this.combL, ...this.combR, ...this.passL, ...this.passR]) b.fill(0);
    this.lowL.fill(0); this.lowR.fill(0); this.combAt.fill(0); this.passAt.fill(0);
  }

  // one comb: the low pass of the delayed value fed back; the new value is stored and returned (FreeVerb.h:194-196)
  comb(buffer, low, n, slot, input, c) {
    const at = this.combAt[slot];
    low[n] = c.b0 * buffer[at] - c.a1 * low[n];
    const yn = input + c.feedback * low[n];
    buffer[at] = yn;
    this.combAt[slot] = at + 1 >= buffer.length ? 0 : at + 1;
    return yn;
  }

  pass(buffer, slot, input) {
    const at = this.passAt[slot], delayed = buffer[at], vn = input + 0.5 * delayed;
    buffer[at] = vn;
    this.passAt[slot] = at + 1 >= buffer.length ? 0 : at + 1;
    return -vn + 1.5 * delayed;
  }

  /** One frame (full scale 1.0); the array it returns is reused by the next call. */
  next(left, right, frozen) {
    const c = frozen ? this.held : this.plain, input = (left + right) * c.gain;
    let outL = 0.0, outR = 0.0;
    for (let n = 0; n < 8; n++) {
      outL += this.comb(this.combL[n], this.lowL, n, n, input, c);
      outR += this.comb(this.combR[n], this.lowR, n, n + 8, input, c);
    }
    for (let n = 0; n < 4; n++) {
      outL = this.pass(this.passL[n], n, outL);
      outR = this.pass(this.passR[n], n + 4, outR);
    }
    this.out[0] = outL * c.wet1 + outR * c.wet2 + left * c.dry;
    this.out[1] = outR * c.wet1 + outL * c.wet2 + right * c.dry;
    return this.out;
  }
}
