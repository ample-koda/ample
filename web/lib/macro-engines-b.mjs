// Twin of the Plaits engines 11 (GrainEngine.cs, GrainOscillators.cs) and 12 (AdditiveEngine.cs) (Plaits by Emilie Gillet, MIT; ported for the
// macro block). Single-precision steps as in macro-stmlib.mjs.
import { f, trunc, semitonesToRatio, Interp, OnePoleFilter, DIRTY, HP, onePole, thisBlepSample, nextBlepSample, STM, semitonesToRatioCore } from './macro-stmlib.mjs';
import { noteToFrequency, sine, sineNoWrap, MAX_FREQUENCY as IMPORTED_MAX_FREQUENCY, noteToFrequencyCore, sineCore, sineNoWrapCore } from './macro-oscillators.mjs';
import { Engine } from './macro-engines-a.mjs';
// imported numbers kept as constants of this module: an imported binding is read from its cell in hot code, and a double read that way can be
// a box (#2744)
const MAX_FREQUENCY = IMPORTED_MAX_FREQUENCY;

// grainlet of GR[0..3] and zShape of GR[0..4], into GR[0], carrier inside (#2744: no number into or out of a call that is not inlined)
const GR = new Float64Array(5);
function grainletCore() {
  const bleed = GR[3];
  let phase = GR[0], shape = f(GR[2] * 3);
  const si = ((shape) | 0), sf = f(shape - si);
  let t = f(1 - sf);
  if (si === 0) {
    phase = f(phase * f(1 + f(f(f(t * t) * t) * 15)));
    if (phase >= 1) phase = 1;
    phase = f(phase + 0.75);
  } else if (si === 1) {
    const breakpoint = f(f(0.001) + f(f(f(f(0.499) * t) * t) * t));
    phase = phase < breakpoint ? f(phase * f(0.5 / breakpoint)) : f(0.5 + f(f(f(phase - breakpoint) * 0.5) / f(1 - breakpoint)));
    phase = f(phase + 0.75);
  } else {
    t = f(1 - t);
    phase = f(0.25 + f(phase * f(0.5 + f(f(f(t * t) * t) * f(14.5)))));
    if (phase >= 0.75) phase = 0.75;
  }
  const c = f(f((STM[0] = phase, sineCore(), STM[0]) + 1) * 0.25), formant = (STM[0] = GR[1], sineCore(), STM[0]);
  GR[0] = f(f(c * f(formant + bleed)) / f(1 + bleed));
}

export class GrainletOscillator {
  a = new Float64Array(8);
  init() { this.carrierPhase = 0; this.formantPhase = 0; this.nextSample = 0; this.carrierFrequency = 0; this.formantFrequency = 0; this.carrierShape = 0; this.carrierBleed = 0; }
  render(carrierF, formantF, shape, bleed, output) { const a = this.a; a[0] = carrierF; a[1] = formantF; a[2] = shape; a[3] = bleed; this.renderA(output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(output) {
    let carrierF = this.a[0], formantF = this.a[1], shape = this.a[2], bleed = this.a[3];
    const size = output.length;
    if (carrierF >= MAX_FREQUENCY * 0.5) carrierF = MAX_FREQUENCY * 0.5;
    if (formantF >= MAX_FREQUENCY) formantF = MAX_FREQUENCY;
    let cfmV = this.carrierFrequency, cfmI = f(f(carrierF - cfmV) / size);
    let ffmV = this.formantFrequency, ffmI = f(f(formantF - ffmV) / size);
    let smV = this.carrierShape, smI = f(f(shape - smV) / size), bmV = this.carrierBleed, bmI = f(f(bleed - bmV) / size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const f0 = (cfmV = f(cfmV + cfmI)), f1 = (ffmV = f(ffmV + ffmI));
      this.carrierPhase = f(this.carrierPhase + f0);
      if (this.carrierPhase >= 1) {
        this.carrierPhase = f(this.carrierPhase - 1);
        const resetTime = f(this.carrierPhase / f0);
        const before = (GR[0] = 1, GR[1] = f(this.formantPhase + f(f(1 - resetTime) * f1)), GR[2] = f(smV + f(smI * f(1 - resetTime))),
          GR[3] = f(bmV + f(bmI * f(1 - resetTime))), grainletCore(), GR[0]);
        const after = (GR[0] = 0, GR[1] = 0, GR[2] = f(smV + f(smI * 1)), GR[3] = f(bmV + f(bmI * 1)), grainletCore(), GR[0]);
        const d = f(after - before);
        ts = f(ts + f(d * (STM[0] = resetTime, f(f(0.5 * STM[0]) * STM[0])))); next = f(next + f(d * (STM[0] = f(1 - (resetTime)), f(f(-0.5 * STM[0]) * STM[0]))));
        this.formantPhase = f(resetTime * f1);
      } else {
        this.formantPhase = f(this.formantPhase + f1);
        if (this.formantPhase >= 1) this.formantPhase = f(this.formantPhase - 1);
      }
      next = f(next + (GR[0] = this.carrierPhase, GR[1] = this.formantPhase, GR[2] = (smV = f(smV + smI)), GR[3] = (bmV = f(bmV + bmI)), grainletCore(), GR[0]));
      output[n] = ts;
    }
    this.nextSample = next;
    this.carrierFrequency = cfmV; this.formantFrequency = ffmV; this.carrierShape = smV; this.carrierBleed = bmV;   // the interpolated values back (Interp written out, #2744)
  }
}

function zShapeCore() {
  const c = GR[0], d = GR[1], fr = GR[2], mode = GR[4];
  let shape = GR[3];
  let rampDown = f(0.5 * f(1 + (STM[0] = f(f(0.5 * d) + 0.25), sineCore(), STM[0])));
  let offset, phaseShift;
  if (mode < f(0.333)) { offset = 1; phaseShift = f(0.25 + f(mode * 1.5)); }
  else if (mode < f(0.666)) { phaseShift = f(f(0.7495) - f(f(mode - f(0.33)) * 0.75)); offset = -(STM[0] = phaseShift, sineCore(), STM[0]); }
  else { phaseShift = f(f(0.7495) - f(f(mode - f(0.33)) * 0.75)); offset = f(0.001); }
  const discontinuity = (STM[0] = f(fr + phaseShift), sineCore(), STM[0]);
  let contour;
  if (shape < 0.5) {
    shape = f(shape * 2);
    if (c >= 0.5) rampDown = f(rampDown * shape);
    contour = f(1 + f(f((STM[0] = f(c + 0.25), sineCore(), STM[0]) - 1) * shape));
  } else contour = (STM[0] = f(c + f(shape * 0.5)), sineCore(), STM[0]);
  GR[0] = f(f(f(rampDown * f(offset + discontinuity)) - offset) * contour);
}

export class ZOscillator {
  a = new Float64Array(8);
  init() {
    this.carrierPhase = 0; this.discontinuityPhase = 0; this.formantPhase = 0; this.nextSample = 0;
    this.carrierFrequency = 0; this.formantFrequency = 0; this.carrierShape = 0; this.modeState = 0;
  }
  render(carrierF, formantF, shape, mode, output) { const a = this.a; a[0] = carrierF; a[1] = formantF; a[2] = shape; a[3] = mode; this.renderA(output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(output) {
    let carrierF = this.a[0], formantF = this.a[1], shape = this.a[2], mode = this.a[3];
    const size = output.length;
    if (carrierF >= MAX_FREQUENCY * 0.5) carrierF = MAX_FREQUENCY * 0.5;
    if (formantF >= MAX_FREQUENCY) formantF = MAX_FREQUENCY;
    let cfmV = this.carrierFrequency, cfmI = f(f(carrierF - cfmV) / size);
    let ffmV = this.formantFrequency, ffmI = f(f(formantF - ffmV) / size);
    let smV = this.carrierShape, smI = f(f(shape - smV) / size), mmV = this.modeState, mmI = f(f(mode - mmV) / size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const f0 = (cfmV = f(cfmV + cfmI)), f1 = (ffmV = f(ffmV + ffmI));
      this.discontinuityPhase = f(this.discontinuityPhase + f(2 * f0));
      this.carrierPhase = f(this.carrierPhase + f0);
      if (this.discontinuityPhase >= 1) {
        this.discontinuityPhase = f(this.discontinuityPhase - 1);
        const resetTime = f(this.discontinuityPhase / f(2 * f0));
        const before = (GR[0] = this.carrierPhase >= 1 ? 1 : 0.5, GR[1] = 1, GR[2] = f(this.formantPhase + f(f(1 - resetTime) * f1)),
          GR[3] = f(smV + f(smI * f(1 - resetTime))), GR[4] = f(mmV + f(mmI * f(1 - resetTime))), zShapeCore(), GR[0]);
        const after = (GR[0] = this.carrierPhase >= 1 ? 0 : 0.5, GR[1] = 0, GR[2] = 0, GR[3] = f(smV + f(smI * 1)), GR[4] = f(mmV + f(mmI * 1)), zShapeCore(), GR[0]);
        const d = f(after - before);
        ts = f(ts + f(d * (STM[0] = resetTime, f(f(0.5 * STM[0]) * STM[0])))); next = f(next + f(d * (STM[0] = f(1 - (resetTime)), f(f(-0.5 * STM[0]) * STM[0]))));
        this.formantPhase = f(resetTime * f1);
        if (this.carrierPhase > 1) this.carrierPhase = f(this.discontinuityPhase * 0.5);
      } else {
        this.formantPhase = f(this.formantPhase + f1);
        if (this.formantPhase >= 1) this.formantPhase = f(this.formantPhase - 1);
      }
      if (this.carrierPhase >= 1) this.carrierPhase = f(this.carrierPhase - 1);
      next = f(next + (GR[0] = this.carrierPhase, GR[1] = this.discontinuityPhase, GR[2] = this.formantPhase, GR[3] = (smV = f(smV + smI)), GR[4] = (mmV = f(mmV + mmI)), zShapeCore(), GR[0]));
      output[n] = ts;
    }
    this.nextSample = next;
    this.carrierFrequency = cfmV; this.formantFrequency = ffmV; this.carrierShape = smV; this.modeState = mmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class GrainEngine extends Engine {
  constructor() { super(); this.grainlet = [new GrainletOscillator(), new GrainletOscillator()]; this.z = new ZOscillator(); this.dc = [new OnePoleFilter(), new OnePoleFilter()]; }
  init() { this.grainlet[0].init(); this.grainlet[1].init(); this.z.init(); this.dc[0].init(); this.dc[1].init(); }
  render(p, output, aux, enveloped) {
    const root = p.note, f0 = (STM[0] = root, noteToFrequencyCore(), STM[0]);
    const f1 = (STM[0] = f(24 + f(84 * p.timbre)), noteToFrequencyCore(), STM[0]);
    const ratio = (STM[0] = f(-24 + f(48 * p.harmonics)), semitonesToRatioCore(), STM[0]);
    const bleed = p.harmonics < 0.5 ? f(1 - f(2 * p.harmonics)) : 0;
    const bleedFixed = f(bleed * f(2 - bleed));
    const shape = f(f(0.33) + f(f(p.morph - f(0.33)) * Math.max(f(1 - f(f0 * 24)), 0)));
    (this.grainlet[0].a[0] = f0, this.grainlet[0].a[1] = f1, this.grainlet[0].a[2] = shape, this.grainlet[0].a[3] = bleedFixed, this.grainlet[0].renderA(output));
    (this.grainlet[1].a[0] = f0, this.grainlet[1].a[1] = f(f1 * ratio), this.grainlet[1].a[2] = shape, this.grainlet[1].a[3] = bleedFixed, this.grainlet[1].renderA(aux));
    (this.dc[0].io[0] = f(f(0.3) * f0), this.dc[0].setFCore(DIRTY));
    for (let i = 0; i < output.length; i++) output[i] = (this.dc[0].io[0] = f(output[i] + aux[i]), this.dc[0].processCore(HP), this.dc[0].io[0]);
    const cutoff = (STM[0] = f(root + f(96 * p.timbre)), noteToFrequencyCore(), STM[0]);
    (this.z.a[0] = f0, this.z.a[1] = cutoff, this.z.a[2] = p.morph, this.z.a[3] = p.harmonics, this.z.renderA(aux));
    (this.dc[1].io[0] = f(f(0.3) * f0), this.dc[1].setFCore(DIRTY));
    for (let i = 0; i < aux.length; i++) aux[i] = (this.dc[1].io[0] = aux[i], this.dc[1].processCore(HP), this.dc[1].io[0]);
    return enveloped;
  }
}

const INTEGER_HARMONICS = Array.from({ length: 24 }, (_, i) => i);
const ORGAN_HARMONICS = [0, 1, 2, 3, 5, 7, 9, 11];
// centroid, slope and bumps of updateAmplitudes, a register (#2744: no number into a call that is not inlined)
const AMPLITUDES = new Float64Array(3);
function updateAmplitudes(centroid, slope, bumps, amplitudes, offset, indices) {
  AMPLITUDES[0] = centroid; AMPLITUDES[1] = slope; AMPLITUDES[2] = bumps;
  updateAmplitudesCore(amplitudes, offset, indices);
}
function updateAmplitudesCore(amplitudes, offset, indices) {
  const centroid = AMPLITUDES[0], slope = AMPLITUDES[1], bumps = AMPLITUDES[2];
  const count = indices.length, n = count - 1;
  const margin = f(f(f(1 / slope) - 1) / f(1 + bumps));
  const center = f(f(centroid * f(n + margin)) - f(0.5 * margin));
  let sum = f(0.001);
  for (let i = 0; i < count; i++) {
    const order = f(Math.abs(f(i - center)) * slope);
    let gain = f(1 - order);
    gain = f(gain + Math.abs(gain));
    gain = f(gain * gain);
    const b = f(0.25 + f(order * bumps));
    const bump = f(1 + (STM[0] = b, sineCore(), STM[0]));
    gain = f(gain * bump); gain = f(gain * gain); gain = f(gain * gain);
    const j = offset + indices[i];
    amplitudes[j] = onePole(amplitudes[j], gain, f(0.001));
    sum = f(sum + amplitudes[j]);
  }
  sum = f(1 / sum);
  for (let i = 0; i < count; i++) amplitudes[offset + indices[i]] = f(amplitudes[offset + indices[i]] * sum);
}

export class HarmonicOscillator {
  constructor(count) { this.count = count; this.amplitude = new Float32Array(count); this.increment = new Float32Array(count); this.phase = 0; this.frequency = 0;
    this.fr = 0; }
  init() { this.phase = 0; this.frequency = 0; this.amplitude.fill(0); }
  render(first, fr, amplitudes, offset, output) { this.fr = fr; this.run(first, amplitudes, offset, output); }
  // render with the frequency in this.fr (#2744)
  run(first, amplitudes, offset, output) {
    let fr = this.fr;
    const size = output.length;
    if (fr >= 0.5) fr = 0.5;
    let fmV = this.frequency, fmI = f(f(fr - fmV) / size);
    for (let i = 0; i < this.count; i++) {
      let hf = f(fr * (first + i));
      if (hf >= 0.5) hf = 0.5;
      this.increment[i] = f(f(f(amplitudes[offset + i] * f(1 - f(hf * 2))) - this.amplitude[i]) / size);
    }
    for (let n = 0; n < size; n++) {
      this.phase = f(this.phase + (fmV = f(fmV + fmI)));
      if (this.phase >= 1) this.phase = f(this.phase - 1);
      const twoX = f(2 * (STM[0] = this.phase, sineNoWrapCore(), STM[0]));
      let previous, current;
      if (first === 1) { previous = 1; current = f(twoX * 0.5); }
      else { previous = (STM[0] = f(f(this.phase * f(first - 1)) + 0.25), sineCore(), STM[0]); current = (STM[0] = f(this.phase * first), sineCore(), STM[0]); }
      let sum = 0;
      for (let i = 0; i < this.count; i++) {
        this.amplitude[i] = f(this.amplitude[i] + this.increment[i]);
        sum = f(sum + f(this.amplitude[i] * current));
        const temp = current;
        current = f(f(twoX * current) - previous);
        previous = temp;
      }
      if (first === 1) output[n] = sum;
      else output[n] = f(output[n] + sum);
    }
    this.frequency = fmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class AdditiveEngine extends Engine {
  constructor() { super(); this.oscillators = [new HarmonicOscillator(12), new HarmonicOscillator(12), new HarmonicOscillator(12)]; this.amplitudes = new Float32Array(36); }
  init() { for (const h of this.oscillators) h.init(); }
  reset() { this.amplitudes.fill(0); }
  render(p, output, aux, enveloped) {
    const f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]), centroid = p.timbre, rawBumps = p.harmonics;
    const rawSlope = f(f(1 - f(f(0.6) * rawBumps)) * p.morph);
    const slope = f(f(0.01) + f(f(f(f(1.99) * rawSlope) * rawSlope) * rawSlope));
    const bumps = f(f(16 * rawBumps) * rawBumps);
    AMPLITUDES[0] = centroid; AMPLITUDES[1] = slope; AMPLITUDES[2] = bumps;
    updateAmplitudesCore(this.amplitudes, 0, INTEGER_HARMONICS);
    const o = this.oscillators;
    o[0].fr = f0; o[0].run(1, this.amplitudes, 0, output);
    o[1].fr = f0; o[1].run(13, this.amplitudes, 12, output);
    AMPLITUDES[0] = centroid; AMPLITUDES[1] = slope; AMPLITUDES[2] = bumps;
    updateAmplitudesCore(this.amplitudes, 24, ORGAN_HARMONICS);
    o[2].fr = f0; o[2].run(1, this.amplitudes, 24, aux);
    return enveloped;
  }
}
