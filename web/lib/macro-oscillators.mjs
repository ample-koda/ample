// Twin of src/Ample.Audio/Mutable/Plaits/PlaitsDsp.cs, Envelopes.cs and Oscillators.cs (Plaits by Emilie Gillet, MIT; ported for the macro block).
// Single-precision steps as in macro-stmlib.mjs.
import {
  f, trunc, constrain, interpolateWrap, interpolate, semitonesToRatio, Interp, thisBlepSample, nextBlepSample, thisIntegratedBlepSample,
  nextIntegratedBlepSample, Svf, DIRTY, LP, clip16, fastRsqrtCarmack, PI_F,
} from './macro-stmlib.mjs';
import { tables } from './macro-tables.mjs';

export const SAMPLE_RATE = 48000;
export const A0 = f(55 / 48000);
export const MAX_BLOCK_SIZE = 24;
export const BLOCK_SIZE = 12;
export const MAX_FREQUENCY = 0.25;
export const MIN_FREQUENCY = f(0.000001);
const SINE_LUT_SIZE = 512;

export function noteToFrequency(midiNote) {
  midiNote = f(midiNote - 9);
  midiNote = constrain(midiNote, -128, 127);
  return f(f(A0 * 0.25) * semitonesToRatio(midiNote));
}
export const sine = (phase) => interpolateWrap(tables().sine, phase, SINE_LUT_SIZE);
export const sineNoWrap = (phase) => interpolate(tables().sine, phase, SINE_LUT_SIZE);
export function sinePM(phase, pm) {
  const t = tables().sine;
  phase = (phase + Math.imul(toUint(f(f(pm + 32) * 67108864)), 64)) >>> 0;
  const integral = phase >>> 23;
  const fractional = f(f((phase << 9) >>> 0) / 4294967296);
  const a = t[integral], b = t[integral + 1];
  return f(a + f(f(b - a) * fractional));
}
export const sineRaw = (phase) => tables().sine[phase >>> 23];
export function dust(random, frequency) {
  const inv = f(1 / frequency), u = random.getFloat();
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
  constructor() { this.filter = new Svf(); this.previousGain = 0; }
  init() { this.previousGain = 0; this.filter.init(); }
  process(gain, frequency, hfBleed, io) {
    const gm = new Interp(this, 'previousGain', gain, io.length);
    this.filter.setFQ(DIRTY, frequency, f(0.4));
    for (let i = 0; i < io.length; i++) {
      const s = f(io[i] * gm.next()), lp = this.filter.process(LP, s);
      io[i] = f(lp + f(f(s - lp) * hfBleed));
    }
  }
  processTo(gain, frequency, hfBleed, input, output) {
    const gm = new Interp(this, 'previousGain', gain, input.length);
    this.filter.setFQ(DIRTY, frequency, f(0.4));
    for (let i = 0; i < input.length; i++) {
      const s = f(input[i] * gm.next()), lp = this.filter.process(LP, s);
      output[i] = clip16(1 + trunc(f(lp + f(f(s - lp) * hfBleed))));
    }
  }
}

// Oscillators
export const IMPULSE_TRAIN = 0, SAW = 1, TRIANGLE = 2, SLOPE = 3, SQUARE = 4, SQUARE_BRIGHT = 5, SQUARE_DARK = 6, SQUARE_TRIANGLE = 7;

export class Oscillator {
  init() { this.phase = 0.5; this.nextSample = 0; this.lpState = 1; this.hpState = 0; this.high = true; this.frequencyState = f(0.001); this.pwState = 0.5; }
  render(shape, frequency, pw, output, externalFm = null) {
    const hasFm = externalFm !== null, tzfm = hasFm, size = output.length;
    if (!hasFm) {
      frequency = constrain(frequency, MIN_FREQUENCY, MAX_FREQUENCY);
      pw = constrain(pw, f(Math.abs(frequency) * 2), f(1 - f(2 * Math.abs(frequency))));
    }
    const fm = new Interp(this, 'frequencyState', frequency, size), pwm = new Interp(this, 'pwState', pw, size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      let fr = fm.next();
      if (hasFm) {
        fr = f(fr * f(1 + externalFm[n]));
        fr = tzfm ? constrain(fr, -MAX_FREQUENCY, MAX_FREQUENCY) : constrain(fr, MIN_FREQUENCY, MAX_FREQUENCY);
      }
      let p = shape === SQUARE_TRIANGLE || shape === TRIANGLE ? 0.5 : pwm.next();
      if (hasFm) p = constrain(p, f(Math.abs(fr) * 2), f(1 - f(2 * Math.abs(fr))));
      this.phase = f(this.phase + fr);
      if (shape <= SAW) {
        if (this.phase >= 1) {
          this.phase = f(this.phase - 1);
          const t = f(this.phase / fr);
          ts = f(ts - thisBlepSample(t)); next = f(next - nextBlepSample(t));
        } else if (tzfm && this.phase < 0) {
          const t = f(this.phase / fr);
          this.phase = f(this.phase + 1);
          ts = f(ts + thisBlepSample(t)); next = f(next + nextBlepSample(t));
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
          ts = f(ts - f(thisIntegratedBlepSample(t) * d)); next = f(next - f(nextIntegratedBlepSample(t) * d));
          this.high = this.phase < p;
        }
        if (this.phase >= 1) {
          this.phase = f(this.phase - 1);
          const t = f(this.phase / fr), d = f(f(up + down) * fr);
          ts = f(ts + f(thisIntegratedBlepSample(t) * d)); next = f(next + f(nextIntegratedBlepSample(t) * d));
          this.high = true;
        } else if (tzfm && this.phase < 0) {
          const t = f(this.phase / fr);
          this.phase = f(this.phase + 1);
          const d = f(f(up + down) * fr);
          ts = f(ts - f(thisIntegratedBlepSample(t) * d)); next = f(next - f(nextIntegratedBlepSample(t) * d));
          this.high = false;
        }
        next = f(next + (this.high ? f(this.phase * up) : f(1 - f(f(this.phase - p) * down))));
        output[n] = f(f(2 * ts) - 1);
      } else {
        if (this.high !== (this.phase >= p)) {
          const t = f(f(this.phase - p) / fr);
          let d = 1;
          if (tzfm && fr < 0) d = -d;
          ts = f(ts + f(thisBlepSample(t) * d)); next = f(next + f(nextBlepSample(t) * d));
          this.high = this.phase >= p;
        }
        if (this.phase >= 1) {
          this.phase = f(this.phase - 1);
          const t = f(this.phase / fr);
          ts = f(ts - thisBlepSample(t)); next = f(next - nextBlepSample(t));
          this.high = false;
        } else if (tzfm && this.phase < 0) {
          const t = f(this.phase / fr);
          this.phase = f(this.phase + 1);
          ts = f(ts + thisBlepSample(t)); next = f(next + nextBlepSample(t));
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
  init() {
    this.masterPhase = 0; this.slavePhase = 0; this.nextSample = 0; this.previousPw = 0.5; this.high = false;
    this.masterFrequencyState = 0; this.slaveFrequencyState = f(0.01); this.pwState = 0.5; this.waveshapeState = 0; this.phaseModulationState = 0;
  }
  setMasterPhase(p) { this.masterPhase = f(p); }
  render(frequency, pw, waveshape, output) { this.renderFull(false, false, 0, frequency, pw, waveshape, 0, output); }
  renderSync(masterFrequency, frequency, pw, waveshape, output) { this.renderFull(true, false, masterFrequency, frequency, pw, waveshape, 0, output); }
  renderFull(enableSync, outputPhase, masterFrequency, frequency, pw, waveshape, pmAmount, output) {
    if (masterFrequency >= MAX_FREQUENCY) masterFrequency = MAX_FREQUENCY;
    if (frequency >= MAX_FREQUENCY) frequency = MAX_FREQUENCY;
    if (frequency >= 0.25) pw = 0.5;
    else pw = constrain(pw, f(frequency * 2), f(1 - f(2 * frequency)));
    const size = output.length;
    const masterFm = new Interp(this, 'masterFrequencyState', masterFrequency, size), fm = new Interp(this, 'slaveFrequencyState', frequency, size);
    const pwm = new Interp(this, 'pwState', pw, size), wm = new Interp(this, 'waveshapeState', waveshape, size);
    const pmm = new Interp(this, 'phaseModulationState', pmAmount, size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let reset = false, transitionDuringReset = false, resetTime = 0, ts = next;
      next = 0;
      const masterF = masterFm.next(), slaveF = fm.next(), p = pwm.next(), shape = wm.next();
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
          const value = variableShapeNaive(atReset, p, up, down, triangleAmount, squareAmount);
          ts = f(ts - f(value * thisBlepSample(resetTime)));
          next = f(next - f(value * nextBlepSample(resetTime)));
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
          ts = f(ts + f(squareAmount * thisBlepSample(t))); next = f(next + f(squareAmount * nextBlepSample(t)));
          ts = f(ts - f(step * thisIntegratedBlepSample(t))); next = f(next - f(step * nextIntegratedBlepSample(t)));
          this.high = true;
        }
        if (this.high) {
          if (this.slavePhase < 1) break;
          this.slavePhase = f(this.slavePhase - 1);
          const t = f(this.slavePhase / slaveF);
          let step = f(f(up + down) * slaveF);
          step = f(step * triangleAmount);
          ts = f(ts - f(f(1 - triangleAmount) * thisBlepSample(t))); next = f(next - f(f(1 - triangleAmount) * nextBlepSample(t)));
          ts = f(ts + f(step * thisIntegratedBlepSample(t))); next = f(next + f(step * nextIntegratedBlepSample(t)));
          this.high = false;
        }
      }
      if (enableSync && reset) { this.slavePhase = f(resetTime * slaveF); this.high = false; }
      next = f(next + variableShapeNaive(this.slavePhase, p, up, down, triangleAmount, squareAmount));
      this.previousPw = p;
      if (outputPhase) {
        let phasor = this.masterPhase;
        if (enableSync) {
          const w = f(f(4 * f(1 - this.masterPhase)) * this.masterPhase);
          ts = f(ts * f(w * f(2 - w)));
          const p2 = f(phasor * phasor);
          phasor = f(phasor + f(f(f(f(p2 * p2) - phasor) * Math.abs(f(p - 0.5))) * 2));
        }
        output[n] = f(phasor + f(pmm.next() * ts));
      } else output[n] = f(f(2 * ts) - 1);
    }
    this.nextSample = next;
  }
}

const NOTCH = f(0.2);
function variableSawNaive(phase, pw, up, down, triangleAmount, notchAmount) {
  const notchSaw = phase < pw ? phase : f(1 + NOTCH);
  const triangle = phase < pw ? f(phase * up) : f(1 - f(f(phase - pw) * down));
  return f(f(notchSaw * notchAmount) + f(triangle * triangleAmount));
}
export class VariableSawOscillator {
  init() { this.phase = 0; this.nextSample = 0; this.previousPw = 0.5; this.high = false; this.frequencyState = f(0.01); this.pwState = 0.5; this.waveshapeState = 0; }
  render(frequency, pw, waveshape, output) {
    if (frequency >= MAX_FREQUENCY) frequency = MAX_FREQUENCY;
    if (frequency >= 0.25) pw = 0.5;
    else pw = constrain(pw, f(frequency * 2), f(1 - f(2 * frequency)));
    const size = output.length;
    const fm = new Interp(this, 'frequencyState', frequency, size), pwm = new Interp(this, 'pwState', pw, size), wm = new Interp(this, 'waveshapeState', waveshape, size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fr = fm.next(), p = pwm.next(), shape = wm.next();
      const triangleAmount = shape, notchAmount = f(1 - shape);
      const up = f(1 / p), down = f(1 / f(1 - p));
      this.phase = f(this.phase + fr);
      if (!this.high && this.phase >= p) {
        const step = f(f(f(up + down) * fr) * triangleAmount);
        const notch = f(f(f(NOTCH + 1) - p) * notchAmount);
        const t = f(f(this.phase - p) / f(f(this.previousPw - p) + fr));
        ts = f(ts + f(notch * thisBlepSample(t))); next = f(next + f(notch * nextBlepSample(t)));
        ts = f(ts - f(step * thisIntegratedBlepSample(t))); next = f(next - f(step * nextIntegratedBlepSample(t)));
        this.high = true;
      } else if (this.phase >= 1) {
        this.phase = f(this.phase - 1);
        const step = f(f(f(up + down) * fr) * triangleAmount);
        const notch = f(f(NOTCH + 1) * notchAmount);
        const t = f(this.phase / fr);
        ts = f(ts - f(notch * thisBlepSample(t))); next = f(next - f(notch * nextBlepSample(t)));
        ts = f(ts + f(step * thisIntegratedBlepSample(t))); next = f(next + f(step * nextIntegratedBlepSample(t)));
        this.high = false;
      }
      next = f(next + variableSawNaive(this.phase, p, up, down, triangleAmount, notchAmount));
      this.previousPw = p;
      output[n] = f(f(f(2 * ts) - 1) / f(1 + NOTCH));
    }
    this.nextSample = next;
  }
}

export class SineOscillator {
  init() { this.phase = 0; this.frequencyState = 0; this.amplitudeState = 0; }
  next(frequency) {
    if (frequency >= 0.5) frequency = 0.5;
    this.phase = f(this.phase + frequency);
    if (this.phase >= 1) this.phase = f(this.phase - 1);
    return sineNoWrap(this.phase);
  }
  /** Returns [sin, cos] times the amplitude. */
  nextQuadrature(frequency, amplitude) {
    if (frequency >= 0.5) frequency = 0.5;
    this.phase = f(this.phase + frequency);
    if (this.phase >= 1) this.phase = f(this.phase - 1);
    return [f(amplitude * sineNoWrap(this.phase)), f(amplitude * sineNoWrap(f(this.phase + 0.25)))];
  }
  renderAdd(frequency, amplitude, output) { this.renderInternal(true, frequency, amplitude, output); }
  render(frequency, output) { this.renderInternal(false, frequency, 1, output); }
  renderInternal(additive, frequency, amplitude, output) {
    if (frequency >= 0.5) frequency = 0.5;
    const fm = new Interp(this, 'frequencyState', frequency, output.length), am = new Interp(this, 'amplitudeState', amplitude, output.length);
    for (let n = 0; n < output.length; n++) {
      this.phase = f(this.phase + fm.next());
      if (this.phase >= 1) this.phase = f(this.phase - 1);
      const s = sineNoWrap(this.phase);
      if (additive) output[n] = f(output[n] + f(am.next() * s));
      else output[n] = s;
    }
  }
}

const FAST2SIN_K = f(f(2 * f(0.96)) / 6);
export function fast2Sin(fr) {
  const fPi = f(fr * PI_F);
  return f(fPi * f(2 - f(f(FAST2SIN_K * fPi) * fPi)));
}
export class FastSineOscillator {
  init() { this.x = 1; this.y = 0; this.epsilonState = 0; this.amplitudeState = 0; }
  render(frequency, output) { this.renderInternal(0, frequency, 1, output, null); }
  renderAdd(frequency, amplitude, output) { this.renderInternal(1, frequency, amplitude, output, null); }
  renderQuadrature(frequency, amplitude, outX, outY) { this.renderInternal(2, frequency, amplitude, outX, outY); }
  renderInternal(mode, frequency, amplitude, output, output2) {
    if (frequency >= 0.25) { frequency = 0.25; amplitude = 0; } else amplitude = f(amplitude * f(1 - f(frequency * 4)));
    const eps = new Interp(this, 'epsilonState', fast2Sin(frequency), output.length), am = new Interp(this, 'amplitudeState', amplitude, output.length);
    let lx = this.x, ly = this.y;
    const norm = f(f(lx * lx) + f(ly * ly));
    if (norm <= 0.5 || norm >= 2) { const s = fastRsqrtCarmack(norm); lx = f(lx * s); ly = f(ly * s); }
    for (let n = 0; n < output.length; n++) {
      const e = eps.next();
      lx = f(lx + f(e * ly));
      ly = f(ly - f(e * lx));
      if (mode === 1) output[n] = f(output[n] + f(am.next() * lx));
      else if (mode === 0) output[n] = lx;
      else { const a = am.next(); output[n] = f(lx * a); output2[n] = f(ly * a); }
    }
    this.x = lx; this.y = ly;
  }
}

export class FormantOscillator {
  init() { this.carrierPhase = 0; this.formantPhase = 0; this.nextSample = 0; this.carrierFrequencyState = 0; this.formantFrequencyState = f(0.01); this.phaseShiftState = 0; }
  render(carrierFrequency, formantFrequency, phaseShift, output) {
    if (carrierFrequency >= MAX_FREQUENCY) carrierFrequency = MAX_FREQUENCY;
    if (formantFrequency >= MAX_FREQUENCY) formantFrequency = MAX_FREQUENCY;
    const n0 = output.length;
    const cfm = new Interp(this, 'carrierFrequencyState', carrierFrequency, n0), ffm = new Interp(this, 'formantFrequencyState', formantFrequency, n0);
    const pm = new Interp(this, 'phaseShiftState', phaseShift, n0);
    let next = this.nextSample;
    for (let n = 0; n < n0; n++) {
      let ts = next;
      next = 0;
      const cf = cfm.next(), ff = ffm.next();
      this.carrierPhase = f(this.carrierPhase + cf);
      if (this.carrierPhase >= 1) {
        this.carrierPhase = f(this.carrierPhase - 1);
        const resetTime = f(this.carrierPhase / cf);
        const atReset = f(this.formantPhase + f(f(1 - resetTime) * ff));
        const before = sine(f(atReset + pm.subsample(f(1 - resetTime))));
        const after = sine(f(0 + pm.subsample(1)));
        const d = f(after - before);
        ts = f(ts + f(d * thisBlepSample(resetTime))); next = f(next + f(d * nextBlepSample(resetTime)));
        this.formantPhase = f(resetTime * ff);
      } else {
        this.formantPhase = f(this.formantPhase + ff);
        if (this.formantPhase >= 1) this.formantPhase = f(this.formantPhase - 1);
      }
      const shift = pm.next();
      next = f(next + sine(f(this.formantPhase + shift)));
      output[n] = ts;
    }
    this.nextSample = next;
  }
}
