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


/**
 * The room one frame at a time (the live worklet and the offline render run this same model): configure(k) takes new knobs and keeps the tail,
 * next(inL, inR, frozen) gives the two outputs of one frame (full scale 1.0, the dry sound mixed in as the original does), clear() empties it.
 */
export class FreeverbModel {
  constructor(rate) {
    // the lines as Float32Arrays with their stores and places in typed arrays (#2744): a comb closure kept its store in a closure variable,
    // and a closure variable that holds a double is boxed again on every write; the frame comes in through this.inputs (no number passed per frame)
    this.combL = COMBS.map((t) => new Float32Array(freeverbLength(t, rate))); this.combR = COMBS.map((t) => new Float32Array(freeverbLength(t + STEREO_SPREAD, rate)));
    this.passL = ALL_PASSES.map((t) => new Float32Array(freeverbLength(t, rate)));
    this.passR = ALL_PASSES.map((t) => new Float32Array(freeverbLength(t + STEREO_SPREAD, rate)));
    this.storeL = new Float64Array(COMBS.length); this.storeR = new Float64Array(COMBS.length);
    this.combAtL = new Int32Array(COMBS.length); this.combAtR = new Int32Array(COMBS.length);
    this.passAtL = new Int32Array(ALL_PASSES.length); this.passAtR = new Int32Array(ALL_PASSES.length);
    this.rate = rate; this.out = [0, 0]; this.inputs = new Float64Array(2);
    this.configure({ roomSize: 0.5, damping: 0.5, width: 1, wet: 0.333, dry: 0.5 });
  }

  configure(k) { this.plain = freeverbCoefficients(k, false); this.held = freeverbCoefficients(k, true); }

  clear() { Object.assign(this, new FreeverbModel(this.rate), { plain: this.plain, held: this.held }); }

  /** One frame; the array it returns is reused by the next call. */
  next(left, right, frozen) { this.inputs[0] = left; this.inputs[1] = right; return this.run(frozen); }

  /** next() with the frame in this.inputs. A comb: out is the delayed value, the store its damped low pass, the input plus the fed-back store goes in. */
  run(frozen) {
    const c = frozen ? this.held : this.plain, inL = f(this.inputs[0]), inR = f(this.inputs[1]);
    let outL = 0, outR = 0;
    const input = f(f(inL + inR) * c.gain);
    for (let n = 0; n < this.combL.length; n++) {
      const bL = this.combL[n], iL = this.combAtL[n], oL = undenormalise(bL[iL]);
      this.storeL[n] = undenormalise(f(f(oL * c.damp2) + f(this.storeL[n] * c.damp1)));
      bL[iL] = f(input + f(this.storeL[n] * c.feedback));
      this.combAtL[n] = iL + 1 >= bL.length ? 0 : iL + 1;
      outL = f(outL + oL);
      const bR = this.combR[n], iR = this.combAtR[n], oR = undenormalise(bR[iR]);
      this.storeR[n] = undenormalise(f(f(oR * c.damp2) + f(this.storeR[n] * c.damp1)));
      bR[iR] = f(input + f(this.storeR[n] * c.feedback));
      this.combAtR[n] = iR + 1 >= bR.length ? 0 : iR + 1;
      outR = f(outR + oR);
    }
    for (let n = 0; n < this.passL.length; n++) {   // an all-pass: out = -in + delayed, in + delayed / 2 goes in
      const bL = this.passL[n], iL = this.passAtL[n], dL = undenormalise(bL[iL]), pL = outL;
      outL = f(-pL + dL); bL[iL] = f(pL + f(dL * 0.5)); this.passAtL[n] = iL + 1 >= bL.length ? 0 : iL + 1;
      const bR = this.passR[n], iR = this.passAtR[n], dR = undenormalise(bR[iR]), pR = outR;
      outR = f(-pR + dR); bR[iR] = f(pR + f(dR * 0.5)); this.passAtR[n] = iR + 1 >= bR.length ? 0 : iR + 1;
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
    this.out = [0, 0]; this.inputs = new Float64Array(2);   // the frame in, so the worklet passes no number per frame (#2744)
    this.configure({ roomSize: STK_DEFAULTS.roomSize, damping: STK_DEFAULTS.damping, width: 1, mix: STK_DEFAULTS.mix });
  }

  configure(k) { this.plain = stkCoefficients(k, false); this.held = stkCoefficients(k, true); }

  clear() {
    for (const b of [...this.combL, ...this.combR, ...this.passL, ...this.passR]) b.fill(0);
    this.lowL.fill(0); this.lowR.fill(0); this.combAt.fill(0); this.passAt.fill(0);
  }

  /** One frame (full scale 1.0); the array it returns is reused by the next call. */
  next(left, right, frozen) { this.inputs[0] = left; this.inputs[1] = right; return this.run(frozen); }

  /** next() with the frame in this.inputs. */
  run(frozen) {
    const left = this.inputs[0], right = this.inputs[1], c = frozen ? this.held : this.plain, input = (left + right) * c.gain;
    // the combs and the all-passes written out, in the same order (#2744: a number passed to or from a call that V8 does not inline is a box)
    const combAt = this.combAt, passAt = this.passAt, lowL = this.lowL, lowR = this.lowR, b0 = c.b0, a1 = c.a1, feedback = c.feedback;
    let outL = 0.0, outR = 0.0;
    for (let n = 0; n < 8; n++) {
      // a comb: the low pass of the delayed value fed back; the new value is stored and summed (FreeVerb.h:194-196)
      let buffer = this.combL[n], at = combAt[n];
      lowL[n] = b0 * buffer[at] - a1 * lowL[n];
      let yn = input + feedback * lowL[n];
      buffer[at] = yn; combAt[n] = at + 1 >= buffer.length ? 0 : at + 1;
      outL += yn;
      buffer = this.combR[n]; at = combAt[n + 8];
      lowR[n] = b0 * buffer[at] - a1 * lowR[n];
      yn = input + feedback * lowR[n];
      buffer[at] = yn; combAt[n + 8] = at + 1 >= buffer.length ? 0 : at + 1;
      outR += yn;
    }
    for (let n = 0; n < 4; n++) {
      let buffer = this.passL[n], at = passAt[n], delayed = buffer[at], vn = outL + 0.5 * delayed;
      buffer[at] = vn; passAt[n] = at + 1 >= buffer.length ? 0 : at + 1;
      outL = -vn + 1.5 * delayed;
      buffer = this.passR[n]; at = passAt[n + 4]; delayed = buffer[at]; vn = outR + 0.5 * delayed;
      buffer[at] = vn; passAt[n + 4] = at + 1 >= buffer.length ? 0 : at + 1;
      outR = -vn + 1.5 * delayed;
    }
    this.out[0] = outL * c.wet1 + outR * c.wet2 + left * c.dry;
    this.out[1] = outR * c.wet1 + outL * c.wet2 + right * c.dry;
    return this.out;
  }
}
