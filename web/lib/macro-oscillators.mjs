// Twin of src/Ample.Audio/Mutable/Plaits/PlaitsDsp.cs, Envelopes.cs and Oscillators.cs (Plaits by Emilie Gillet, MIT; ported for the macro block).
// Single-precision steps as in macro-stmlib.mjs.
import {
  f, trunc, constrain, interpolateWrap, interpolate, semitonesToRatio, Interp, thisBlepSample, nextBlepSample, thisIntegratedBlepSample,
  nextIntegratedBlepSample, Svf, DIRTY, LP, clip16, fastRsqrtCarmack, PI_F as IMPORTED_PI_F, STM, DIRTY_A as IMPORTED_DIRTY_A, interpolateCore, interpolateWrapCore,
} from './macro-stmlib.mjs';
import { PITCH_RATIO_HIGH, PITCH_RATIO_LOW } from './macro-pitch-tables.mjs';
import { tables } from './macro-tables.mjs';
// imported numbers kept as constants of this module: an imported binding is read from its cell in hot code, and a double read that way can be
// a box (#2744)
const PI_F = IMPORTED_PI_F, DIRTY_A = IMPORTED_DIRTY_A;

export const SAMPLE_RATE = 48000;
const A0_LOCAL = f(55 / 48000);
export const A0 = A0_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)
export const MAX_BLOCK_SIZE = 24;
export const BLOCK_SIZE = 12;
const MAX_FREQUENCY_LOCAL = 0.25;
export const MAX_FREQUENCY = MAX_FREQUENCY_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)
const MIN_FREQUENCY_LOCAL = f(0.000001);
export const MIN_FREQUENCY = MIN_FREQUENCY_LOCAL;   // an exported binding is read from its cell: the module itself uses the local (#2744)
const SINE_LUT_SIZE = 512;

/** noteToFrequency of STM[0], into STM[0] (no number into or out of a call, #2744). */
export function noteToFrequencyCore() {
  let midiNote = f(STM[0] - 9);
  midiNote = midiNote < -128 ? -128 : midiNote > 127 ? 127 : midiNote;
  STM[0] = f(midiNote + 128);
  const integral = STM[0] | 0, fractional = f(STM[0] - integral);   // semitonesToRatio(midiNote)
  STM[0] = f(f(A0_LOCAL * 0.25) * f(PITCH_RATIO_HIGH[integral] * PITCH_RATIO_LOW[f(fractional * 256) | 0]));
}
export function noteToFrequency(midiNote) {
  midiNote = f(midiNote - 9);
  midiNote = (STM[0] = midiNote, STM[0] < -128 ? -128 : STM[0] > 127 ? 127 : STM[0]);
  return f(f(A0_LOCAL * 0.25) * semitonesToRatio(midiNote));
}
/** sine and sineNoWrap of STM[0], into STM[0] (#2744). */
export function sineCore() { interpolateWrapCore(tables().sine, SINE_LUT_SIZE); }
export function sineNoWrapCore() { interpolateCore(tables().sine, SINE_LUT_SIZE, 0); }
export const sine = (phase) => (STM[0] = phase, interpolateWrapCore(tables().sine, SINE_LUT_SIZE), STM[0]);
export const sineNoWrap = (phase) => (STM[0] = phase, interpolateCore(tables().sine, SINE_LUT_SIZE, 0), STM[0]);
export function sinePM(phase, pm) {
  const t = tables().sine;
  phase = (phase + Math.imul((STM[0] = f(f(pm + 32) * 67108864), !(STM[0] > 0) ? 0 : STM[0] >= 4294967296 ? 4294967295 : Math.floor(STM[0]) >>> 0), 64)) >>> 0;
  const integral = phase >>> 23;
  const fractional = f(f((phase << 9) >>> 0) / 4294967296);
  const a = t[integral], b = t[integral + 1];
  return f(a + f(f(b - a) * fractional));
}
export const sineRaw = (phase) => tables().sine[phase >>> 23];
export function dust(random, frequency) {
  const inv = f(1 / frequency), u = (random.nextFloat(), random.float);
  return u < frequency ? f(u * inv) : 0;
}
/** (uint) of a C# float: truncates; a value past the range saturates as .NET 9 does. */
export function toUint(x) {
  if (!(x > 0)) return 0;
  if (x >= 4294967296) return 4294967295;
  return Math.floor(x) >>> 0;
}

/** The 4x downsampler over two fields of an owner (the C# ref floats). */
export class Downsampler {
  constructor(owner, headKey, tailKey) { this.o = owner; this.h = headKey; this.t = tailKey; owner[tailKey] = 0; }
  accumulate(i, sample) {
    const fir = tables().downsampler4xFir;
    this.o[this.h] = f(this.o[this.h] + f(sample * fir[3 - (i & 3)]));
    this.o[this.t] = f(this.o[this.t] + f(sample * fir[i & 3]));
  }
  read() { const v = this.o[this.h]; this.o[this.h] = this.o[this.t]; this.o[this.t] = 0; return v; }
}

// Envelopes
export class LpgEnvelope {
  init() { this.vactrolState = 0; this.gain = 1; this.frequency = 0.5; this.hfBleed = 0; this.rampUp = false; }
  trigger() { this.rampUp = true; }
  processPing(attack, shortDecay, decayTail, hf) {
    if (this.rampUp) {
      this.vactrolState = f(this.vactrolState + attack);
      if (this.vactrolState >= 1) { this.vactrolState = 1; this.rampUp = false; }
    }
    this.processLp(this.rampUp ? this.vactrolState : 0, shortDecay, decayTail, hf);
  }
  processLp(level, shortDecay, decayTail, hf) {
    const vs = this.vactrolState, error = f(level - vs), vs2 = f(vs * vs), vs4 = f(vs2 * vs2), tail = f(1 - vs), tail2 = f(tail * tail);
    const coefficient = error > 0 ? f(0.6) : f(shortDecay + f(f(1 - vs4) * decayTail));
    this.vactrolState = f(vs + f(coefficient * error));
    this.gain = this.vactrolState;
    this.frequency = f(f(f(0.003) + f(f(0.3) * vs4)) + f(hf * f(0.04)));
    this.hfBleed = f(f(f(tail2 + f(f(1 - tail2) * hf)) * hf) * hf);
  }
}
export class DecayEnvelope {
  init() { this.value = 0; }
  trigger() { this.value = 1; }
  process(decay) { this.value = f(this.value * f(1 - decay)); }
}
export class LowPassGate {
  constructor() { this.filter = new Svf(); this.previousGain = 0; this.inputs = new Float64Array(3); }
  init() { this.previousGain = 0; this.filter.init(); }
  process(gain, frequency, hfBleed, io) {
    let gmV = this.previousGain, gmI = f(f(gain - gmV) / io.length);
    (this.filter.io[0] = frequency, this.filter.io[1] = f(0.4), this.filter.setFQCore(DIRTY));
    for (let i = 0; i < io.length; i++) {
      const s = f(io[i] * (gmV = f(gmV + gmI))), lp = (this.filter.io[0] = s, this.filter.processCore(LP), this.filter.io[0]);
      io[i] = f(lp + f(f(s - lp) * hfBleed));
    }
    this.previousGain = gmV;   // the interpolated values back (Interp written out, #2744)
  }
  processTo(gain, frequency, hfBleed, input, output) {
    const r = this.inputs;
    r[0] = gain; r[1] = frequency; r[2] = hfBleed;
    this.runTo(input, output);
  }
  // processTo with [gain, frequency, hfBleed] in this.inputs; setFQ(DIRTY), the Svf LP step, trunc and clip16 written out (#2744), the same steps
  runTo(input, output) {
    const r = this.inputs, gain = r[0], frequency = r[1], hfBleed = r[2], sv = this.filter;
    let gmV = this.previousGain;
    const gmI = f(f(gain - gmV) / input.length);
    const g = f(frequency * f(PI_F + f(f(DIRTY_A * frequency) * frequency)));   // setFQ(DIRTY, frequency, 0.4)
    sv.g = g; sv.r = f(1 / f(0.4)); sv.h = f(1 / f(f(1 + f(sv.r * g)) + f(g * g)));
    for (let i = 0; i < input.length; i++) {
      const s = f(input[i] * (gmV = f(gmV + gmI)));
      const hp = f(f(f(f(s - f(sv.r * sv.s1)) - f(g * sv.s1)) - sv.s2) * sv.h);
      const bp = f(f(g * hp) + sv.s1);
      sv.s1 = f(f(g * hp) + bp);
      const lp = f(f(g * bp) + sv.s2);
      sv.s2 = f(f(g * bp) + lp);
      sv.hp = hp; sv.bp = bp; sv.lp = lp;
      const v = 1 + (f(lp + f(f(s - lp) * hfBleed)) | 0);
      output[i] = v < -32768 ? -32768 : v > 32767 ? 32767 : v;
    }
    this.previousGain = gmV;
  }
}

// Oscillators
export const IMPULSE_TRAIN = 0, SAW = 1, TRIANGLE = 2, SLOPE = 3, SQUARE = 4, SQUARE_BRIGHT = 5, SQUARE_DARK = 6, SQUARE_TRIANGLE = 7;

export class Oscillator {
  a = new Float64Array(8);
  init() { this.phase = 0.5; this.nextSample = 0; this.lpState = 1; this.hpState = 0; this.high = true; this.frequencyState = f(0.001); this.pwState = 0.5; }
  render(shape, frequency, pw, output, externalFm = null) { const a = this.a; a[0] = frequency; a[1] = pw; this.renderA(shape, output, externalFm); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(shape, output, externalFm = null) {
    let frequency = this.a[0], pw = this.a[1];
    const hasFm = externalFm !== null, tzfm = hasFm, size = output.length;
    if (!hasFm) {
      frequency = (STM[0] = frequency, STM[0] < MIN_FREQUENCY_LOCAL ? MIN_FREQUENCY_LOCAL : STM[0] > MAX_FREQUENCY_LOCAL ? MAX_FREQUENCY_LOCAL : STM[0]);
      const lo = f(Math.abs(frequency) * 2), hi = f(1 - f(2 * Math.abs(frequency)));   // constrain, written out (#2744)
      pw = pw < lo ? lo : pw > hi ? hi : pw;
    }
    let fmV = this.frequencyState, fmI = f(f(frequency - fmV) / size), pwmV = this.pwState, pwmI = f(f(pw - pwmV) / size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      let fr = (fmV = f(fmV + fmI));
      if (hasFm) {
        fr = f(fr * f(1 + externalFm[n]));
        fr = tzfm ? (fr < -MAX_FREQUENCY_LOCAL ? -MAX_FREQUENCY_LOCAL : fr > MAX_FREQUENCY_LOCAL ? MAX_FREQUENCY_LOCAL : fr) : (STM[0] = fr,
          STM[0] < MIN_FREQUENCY_LOCAL ? MIN_FREQUENCY_LOCAL : STM[0] > MAX_FREQUENCY_LOCAL ? MAX_FREQUENCY_LOCAL : STM[0]);
      }
      let p = shape === SQUARE_TRIANGLE || shape === TRIANGLE ? 0.5 : (pwmV = f(pwmV + pwmI));
      if (hasFm) { const lo = f(Math.abs(fr) * 2), hi = f(1 - f(2 * Math.abs(fr))); p = p < lo ? lo : p > hi ? hi : p; }
      this.phase = f(this.phase + fr);
      if (shape <= SAW) {
        if (this.phase >= 1) {
          this.phase = f(this.phase - 1);
          const t = f(this.phase / fr);
          ts = f(ts - (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next - (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])));
        } else if (tzfm && this.phase < 0) {
          const t = f(this.phase / fr);
          this.phase = f(this.phase + 1);
          ts = f(ts + (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next + (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])));
        }
        next = f(next + this.phase);
        if (shape === SAW) output[n] = f(f(2 * ts) - 1);
        else {
          this.lpState = f(this.lpState + f(0.25 * f(f(this.hpState - ts) - this.lpState)));
          output[n] = f(4 * this.lpState);
          this.hpState = ts;
        }
      } else if (shape <= SLOPE) {
        let up = 2, down = 2;
        if (shape === SLOPE) { up = f(1 / p); down = f(1 / f(1 - p)); }
        if (this.high !== (this.phase < p)) {
          const t = f(f(this.phase - p) / fr);
          let d = f(f(up + down) * fr);
          if (tzfm && fr < 0) d = -d;
          ts = f(ts - f((STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          next = f(next - f((STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          this.high = this.phase < p;
        }
        if (this.phase >= 1) {
          this.phase = f(this.phase - 1);
          const t = f(this.phase / fr), d = f(f(up + down) * fr);
          ts = f(ts + f((STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          next = f(next + f((STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          this.high = true;
        } else if (tzfm && this.phase < 0) {
          const t = f(this.phase / fr);
          this.phase = f(this.phase + 1);
          const d = f(f(up + down) * fr);
          ts = f(ts - f((STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          next = f(next - f((STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          this.high = false;
        }
        next = f(next + (this.high ? f(this.phase * up) : f(1 - f(f(this.phase - p) * down))));
        output[n] = f(f(2 * ts) - 1);
      } else {
        if (this.high !== (this.phase >= p)) {
          const t = f(f(this.phase - p) / fr);
          let d = 1;
          if (tzfm && fr < 0) d = -d;
          ts = f(ts + f((STM[0] = t, f(f(0.5 * STM[0]) * STM[0])) * d)); next = f(next + f((STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])) * d));
          this.high = this.phase >= p;
        }
        if (this.phase >= 1) {
          this.phase = f(this.phase - 1);
          const t = f(this.phase / fr);
          ts = f(ts - (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next - (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])));
          this.high = false;
        } else if (tzfm && this.phase < 0) {
          const t = f(this.phase / fr);
          this.phase = f(this.phase + 1);
          ts = f(ts + (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next + (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])));
          this.high = true;
        }
        next = f(next + (this.phase < p ? 0 : 1));
        if (shape === SQUARE_TRIANGLE) {
          const k = f(fr * 0.0625);
          ts = f(128 * f(ts - 0.5));
          this.lpState = f(this.lpState + f(k * f(ts - this.lpState)));
          output[n] = this.lpState;
        } else if (shape === SQUARE_DARK) {
          const k = f(fr * 2);
          ts = f(4 * f(ts - 0.5));
          this.lpState = f(this.lpState + f(k * f(ts - this.lpState)));
          output[n] = this.lpState;
        } else if (shape === SQUARE_BRIGHT) {
          const k = f(fr * 2);
          ts = f(f(2 * ts) - 1);
          this.lpState = f(this.lpState + f(k * f(ts - this.lpState)));
          output[n] = f(f(ts - this.lpState) * 0.5);
        } else {
          ts = f(f(2 * ts) - 1);
          output[n] = ts;
        }
      }
    }
    this.nextSample = next;
    this.frequencyState = fmV; this.pwState = pwmV;   // the interpolated values back (Interp written out, #2744)
  }
}

function variableShapeNaive(phase, pw, up, down, triangleAmount, squareAmount) {
  let saw = phase;
  const square = phase < pw ? 0 : 1;
  const triangle = phase < pw ? f(phase * up) : f(1 - f(f(phase - pw) * down));
  saw = f(saw + f(f(square - saw) * squareAmount));
  saw = f(saw + f(f(triangle - saw) * triangleAmount));
  return saw;
}

export class VariableShapeOscillator {
  a = new Float64Array(8);
  init() {
    this.masterPhase = 0; this.slavePhase = 0; this.nextSample = 0; this.previousPw = 0.5; this.high = false;
    this.masterFrequencyState = 0; this.slaveFrequencyState = f(0.01); this.pwState = 0.5; this.waveshapeState = 0; this.phaseModulationState = 0;
  }
  setMasterPhase(p) { this.masterPhase = f(p); }
  render(frequency, pw, waveshape, output) { this.renderFull(false, false, 0, frequency, pw, waveshape, 0, output); }
  renderSync(masterFrequency, frequency, pw, waveshape, output) { this.renderFull(true, false, masterFrequency, frequency, pw, waveshape, 0, output); }
  renderFull(enableSync, outputPhase, masterFrequency, frequency, pw, waveshape, pmAmount, output) { const a = this.a; a[0] = masterFrequency; a[1] = frequency;
  a[2] = pw; a[3] = waveshape; a[4] = pmAmount; this.renderFullA(enableSync, outputPhase, output); }
  // renderFull with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderFullA(enableSync, outputPhase, output) {
    let masterFrequency = this.a[0], frequency = this.a[1], pw = this.a[2], waveshape = this.a[3], pmAmount = this.a[4];
    if (masterFrequency >= MAX_FREQUENCY_LOCAL) masterFrequency = MAX_FREQUENCY_LOCAL;
    if (frequency >= MAX_FREQUENCY_LOCAL) frequency = MAX_FREQUENCY_LOCAL;
    if (frequency >= 0.25) pw = 0.5;
    else { const lo = f(frequency * 2), hi = f(1 - f(2 * frequency)); pw = pw < lo ? lo : pw > hi ? hi : pw; }   // constrain, written out (#2744)
    const size = output.length;
    let masterFmV = this.masterFrequencyState, masterFmI = f(f(masterFrequency - masterFmV) / size);
    let fmV = this.slaveFrequencyState, fmI = f(f(frequency - fmV) / size);
    let pwmV = this.pwState, pwmI = f(f(pw - pwmV) / size), wmV = this.waveshapeState, wmI = f(f(waveshape - wmV) / size);
    let pmmV = this.phaseModulationState, pmmI = f(f(pmAmount - pmmV) / size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let reset = false, transitionDuringReset = false, resetTime = 0, ts = next;
      next = 0;
      const masterF = (masterFmV = f(masterFmV + masterFmI)), slaveF = (fmV = f(fmV + fmI)), p = (pwmV = f(pwmV + pwmI)), shape = (wmV = f(wmV + wmI));
      const squareAmount = f(Math.max(f(shape - 0.5), 0) * 2);
      const triangleAmount = Math.max(f(1 - f(shape * 2)), 0);
      const up = f(1 / p), down = f(1 / f(1 - p));
      if (enableSync) {
        this.masterPhase = f(this.masterPhase + masterF);
        if (this.masterPhase >= 1) {
          this.masterPhase = f(this.masterPhase - 1);
          resetTime = f(this.masterPhase / masterF);
          let atReset = f(this.slavePhase + f(f(1 - resetTime) * slaveF));
          reset = true;
          if (atReset >= 1) { atReset = f(atReset - 1); transitionDuringReset = true; }
          if (!this.high && atReset >= p) transitionDuringReset = true;
          let value = atReset;   // variableShapeNaive, written out (#2744)
          { const sq = value < p ? 0 : 1, tri = value < p ? f(value * up) : f(1 - f(f(value - p) * down));
            value = f(value + f(f(sq - value) * squareAmount)); value = f(value + f(f(tri - value) * triangleAmount)); }
          ts = f(ts - f(value * (STM[0] = resetTime, f(f(0.5 * STM[0]) * STM[0]))));
          next = f(next - f(value * (STM[0] = f(1 - (resetTime)), f(f(-0.5 * STM[0]) * STM[0]))));
        }
      } else if (outputPhase) {
        this.masterPhase = f(this.masterPhase + masterF);
        if (this.masterPhase >= 1) this.masterPhase = f(this.masterPhase - 1);
      }
      this.slavePhase = f(this.slavePhase + slaveF);
      while (transitionDuringReset || !reset) {
        if (!this.high) {
          if (this.slavePhase < p) break;
          const t = f(f(this.slavePhase - p) / f(f(this.previousPw - p) + slaveF));
          let step = f(f(up + down) * slaveF);
          step = f(step * triangleAmount);
          ts = f(ts + f(squareAmount * (STM[0] = t, f(f(0.5 * STM[0]) * STM[0])))); next = f(next + f(squareAmount * (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0]))));
          ts = f(ts - f(step * (STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
          next = f(next - f(step * (STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
          this.high = true;
        }
        if (this.high) {
          if (this.slavePhase < 1) break;
          this.slavePhase = f(this.slavePhase - 1);
          const t = f(this.slavePhase / slaveF);
          let step = f(f(up + down) * slaveF);
          step = f(step * triangleAmount);
          ts = f(ts - f(f(1 - triangleAmount) * (STM[0] = t, f(f(0.5 * STM[0]) * STM[0])))); next = f(next - f(f(1 - triangleAmount) * (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0]))));
          ts = f(ts + f(step * (STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
          next = f(next + f(step * (STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
          this.high = false;
        }
      }
      if (enableSync && reset) { this.slavePhase = f(resetTime * slaveF); this.high = false; }
      {
        let value = this.slavePhase;   // variableShapeNaive, written out (#2744)
        const sq = value < p ? 0 : 1, tri = value < p ? f(value * up) : f(1 - f(f(value - p) * down));
        value = f(value + f(f(sq - value) * squareAmount)); value = f(value + f(f(tri - value) * triangleAmount));
        next = f(next + value);
      }
      this.previousPw = p;
      if (outputPhase) {
        let phasor = this.masterPhase;
        if (enableSync) {
          const w = f(f(4 * f(1 - this.masterPhase)) * this.masterPhase);
          ts = f(ts * f(w * f(2 - w)));
          const p2 = f(phasor * phasor);
          phasor = f(phasor + f(f(f(f(p2 * p2) - phasor) * Math.abs(f(p - 0.5))) * 2));
        }
        output[n] = f(phasor + f((pmmV = f(pmmV + pmmI)) * ts));
      } else output[n] = f(f(2 * ts) - 1);
    }
    this.nextSample = next;
    // the interpolated values back (Interp written out, #2744)
    this.masterFrequencyState = masterFmV; this.slaveFrequencyState = fmV; this.pwState = pwmV; this.waveshapeState = wmV; this.phaseModulationState = pmmV;
  }
}

const NOTCH = f(0.2);
function variableSawNaive(phase, pw, up, down, triangleAmount, notchAmount) {
  const notchSaw = phase < pw ? phase : f(1 + NOTCH);
  const triangle = phase < pw ? f(phase * up) : f(1 - f(f(phase - pw) * down));
  return f(f(notchSaw * notchAmount) + f(triangle * triangleAmount));
}
export class VariableSawOscillator {
  a = new Float64Array(8);
  init() { this.phase = 0; this.nextSample = 0; this.previousPw = 0.5; this.high = false; this.frequencyState = f(0.01); this.pwState = 0.5; this.waveshapeState = 0; }
  render(frequency, pw, waveshape, output) { const a = this.a; a[0] = frequency; a[1] = pw; a[2] = waveshape; this.renderA(output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(output) {
    let frequency = this.a[0], pw = this.a[1], waveshape = this.a[2];
    if (frequency >= MAX_FREQUENCY_LOCAL) frequency = MAX_FREQUENCY_LOCAL;
    if (frequency >= 0.25) pw = 0.5;
    else { const lo = f(frequency * 2), hi = f(1 - f(2 * frequency)); pw = pw < lo ? lo : pw > hi ? hi : pw; }   // constrain, written out (#2744)
    const size = output.length;
    let fmV = this.frequencyState, fmI = f(f(frequency - fmV) / size);
    let pwmV = this.pwState, pwmI = f(f(pw - pwmV) / size);
    let wmV = this.waveshapeState, wmI = f(f(waveshape - wmV) / size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fr = (fmV = f(fmV + fmI)), p = (pwmV = f(pwmV + pwmI)), shape = (wmV = f(wmV + wmI));
      const triangleAmount = shape, notchAmount = f(1 - shape);
      const up = f(1 / p), down = f(1 / f(1 - p));
      this.phase = f(this.phase + fr);
      if (!this.high && this.phase >= p) {
        const step = f(f(f(up + down) * fr) * triangleAmount);
        const notch = f(f(f(NOTCH + 1) - p) * notchAmount);
        const t = f(f(this.phase - p) / f(f(this.previousPw - p) + fr));
        ts = f(ts + f(notch * (STM[0] = t, f(f(0.5 * STM[0]) * STM[0])))); next = f(next + f(notch * (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0]))));
        ts = f(ts - f(step * (STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
        next = f(next - f(step * (STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
        this.high = true;
      } else if (this.phase >= 1) {
        this.phase = f(this.phase - 1);
        const step = f(f(f(up + down) * fr) * triangleAmount);
        const notch = f(f(NOTCH + 1) * notchAmount);
        const t = f(this.phase / fr);
        ts = f(ts - f(notch * (STM[0] = t, f(f(0.5 * STM[0]) * STM[0])))); next = f(next - f(notch * (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0]))));
        ts = f(ts + f(step * (STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
        next = f(next + f(step * (STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1])))));
        this.high = false;
      }
      next = f(next + variableSawNaive(this.phase, p, up, down, triangleAmount, notchAmount));
      this.previousPw = p;
      output[n] = f(f(f(2 * ts) - 1) / f(1 + NOTCH));
    }
    this.nextSample = next;
    this.frequencyState = fmV; this.pwState = pwmV; this.waveshapeState = wmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class SineOscillator {
  a = new Float64Array(8);
  init() { this.phase = 0; this.frequencyState = 0; this.amplitudeState = 0; }
  next(frequency) {
    if (frequency >= 0.5) frequency = 0.5;
    this.phase = f(this.phase + frequency);
    if (this.phase >= 1) this.phase = f(this.phase - 1);
    return (STM[0] = this.phase, sineNoWrapCore(), STM[0]);
  }
  /** Returns [sin, cos] times the amplitude. */
  nextQuadrature(frequency, amplitude) {
    if (frequency >= 0.5) frequency = 0.5;
    this.phase = f(this.phase + frequency);
    if (this.phase >= 1) this.phase = f(this.phase - 1);
    return [f(amplitude * (STM[0] = this.phase, sineNoWrapCore(), STM[0])), f(amplitude * (STM[0] = f(this.phase + 0.25), sineNoWrapCore(), STM[0]))];
  }
  renderAdd(frequency, amplitude, output) { this.renderInternal(true, frequency, amplitude, output); }
  render(frequency, output) { this.renderInternal(false, frequency, 1, output); }
  renderInternal(additive, frequency, amplitude, output) { const a = this.a; a[0] = frequency; a[1] = amplitude; this.renderInternalA(additive, output); }
  // renderInternal with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderInternalA(additive, output) {
    let frequency = this.a[0], amplitude = this.a[1];
    if (frequency >= 0.5) frequency = 0.5;
    let fmV = this.frequencyState, fmI = f(f(frequency - fmV) / output.length);
    let amV = this.amplitudeState, amI = f(f(amplitude - amV) / output.length);
    for (let n = 0; n < output.length; n++) {
      this.phase = f(this.phase + (fmV = f(fmV + fmI)));
      if (this.phase >= 1) this.phase = f(this.phase - 1);
      const s = (STM[0] = this.phase, sineNoWrapCore(), STM[0]);
      if (additive) output[n] = f(output[n] + f((amV = f(amV + amI)) * s));
      else output[n] = s;
    }
    this.frequencyState = fmV; this.amplitudeState = amV;   // the interpolated values back (Interp written out, #2744)
  }
}

const FAST2SIN_K = f(f(2 * f(0.96)) / 6);
export function fast2Sin(fr) {
  const fPi = f(fr * PI_F);
  return f(fPi * f(2 - f(f(FAST2SIN_K * fPi) * fPi)));
}
export class FastSineOscillator {
  a = new Float64Array(8);
  init() { this.x = 1; this.y = 0; this.epsilonState = 0; this.amplitudeState = 0; }
  render(frequency, output) { this.renderInternal(0, frequency, 1, output, null); }
  renderAdd(frequency, amplitude, output) { this.renderInternal(1, frequency, amplitude, output, null); }
  renderQuadrature(frequency, amplitude, outX, outY) { this.renderInternal(2, frequency, amplitude, outX, outY); }
  renderInternal(mode, frequency, amplitude, output, output2) { const a = this.a; a[0] = frequency; a[1] = amplitude; this.renderInternalA(mode, output, output2); }
  // renderInternal with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderInternalA(mode, output, output2) {
    let frequency = this.a[0], amplitude = this.a[1];
    if (frequency >= 0.25) { frequency = 0.25; amplitude = 0; } else amplitude = f(amplitude * f(1 - f(frequency * 4)));
    const fPi = f(frequency * PI_F), epsilon = f(fPi * f(2 - f(f(FAST2SIN_K * fPi) * fPi)));   // fast2Sin, written out (#2744)
    let epsV = this.epsilonState, epsI = f(f(epsilon - epsV) / output.length);
    let amV = this.amplitudeState, amI = f(f(amplitude - amV) / output.length);
    let lx = this.x, ly = this.y;
    const norm = f(f(lx * lx) + f(ly * ly));
    if (norm <= 0.5 || norm >= 2) { const s = fastRsqrtCarmack(norm); lx = f(lx * s); ly = f(ly * s); }
    for (let n = 0; n < output.length; n++) {
      const e = (epsV = f(epsV + epsI));
      lx = f(lx + f(e * ly));
      ly = f(ly - f(e * lx));
      if (mode === 1) output[n] = f(output[n] + f((amV = f(amV + amI)) * lx));
      else if (mode === 0) output[n] = lx;
      else { const a = (amV = f(amV + amI)); output[n] = f(lx * a); output2[n] = f(ly * a); }
    }
    this.x = lx; this.y = ly;
    this.epsilonState = epsV; this.amplitudeState = amV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class FormantOscillator {
  a = new Float64Array(8);
  init() { this.carrierPhase = 0; this.formantPhase = 0; this.nextSample = 0; this.carrierFrequencyState = 0; this.formantFrequencyState = f(0.01); this.phaseShiftState = 0; }
  render(carrierFrequency, formantFrequency, phaseShift, output) { const a = this.a; a[0] = carrierFrequency; a[1] = formantFrequency; a[2] = phaseShift; this.renderA(output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(output) {
    let carrierFrequency = this.a[0], formantFrequency = this.a[1], phaseShift = this.a[2];
    if (carrierFrequency >= MAX_FREQUENCY_LOCAL) carrierFrequency = MAX_FREQUENCY_LOCAL;
    if (formantFrequency >= MAX_FREQUENCY_LOCAL) formantFrequency = MAX_FREQUENCY_LOCAL;
    const n0 = output.length;
    let cfmV = this.carrierFrequencyState, cfmI = f(f(carrierFrequency - cfmV) / n0);
    let ffmV = this.formantFrequencyState, ffmI = f(f(formantFrequency - ffmV) / n0);
    let pmV = this.phaseShiftState, pmI = f(f(phaseShift - pmV) / n0);
    let next = this.nextSample;
    for (let n = 0; n < n0; n++) {
      let ts = next;
      next = 0;
      const cf = (cfmV = f(cfmV + cfmI)), ff = (ffmV = f(ffmV + ffmI));
      this.carrierPhase = f(this.carrierPhase + cf);
      if (this.carrierPhase >= 1) {
        this.carrierPhase = f(this.carrierPhase - 1);
        const resetTime = f(this.carrierPhase / cf);
        const atReset = f(this.formantPhase + f(f(1 - resetTime) * ff));
        const before = (STM[0] = f(atReset + f(pmV + f(pmI * f(1 - resetTime)))), sineCore(), STM[0]);
        const after = (STM[0] = f(0 + f(pmV + f(pmI * 1))), sineCore(), STM[0]);
        const d = f(after - before);
        ts = f(ts + f(d * (STM[0] = resetTime, f(f(0.5 * STM[0]) * STM[0])))); next = f(next + f(d * (STM[0] = f(1 - (resetTime)), f(f(-0.5 * STM[0]) * STM[0]))));
        this.formantPhase = f(resetTime * ff);
      } else {
        this.formantPhase = f(this.formantPhase + ff);
        if (this.formantPhase >= 1) this.formantPhase = f(this.formantPhase - 1);
      }
      const shift = (pmV = f(pmV + pmI));
      next = f(next + (STM[0] = f(this.formantPhase + shift), sineCore(), STM[0]));
      output[n] = ts;
    }
    this.nextSample = next;
    this.carrierFrequencyState = cfmV; this.formantFrequencyState = ffmV; this.phaseShiftState = pmV;   // the interpolated values back (Interp written out, #2744)
  }
}
