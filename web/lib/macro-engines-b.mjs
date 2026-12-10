// Twin of the Plaits engines 11 (GrainEngine.cs, GrainOscillators.cs) and 12 (AdditiveEngine.cs) (Plaits by Emilie Gillet, MIT; ported for the
// macro block). Single-precision steps as in macro-stmlib.mjs.
import { f, trunc, semitonesToRatio, Interp, OnePoleFilter, DIRTY, HP, onePole, thisBlepSample, nextBlepSample } from './macro-stmlib.mjs';
import { noteToFrequency, sine, sineNoWrap, MAX_FREQUENCY } from './macro-oscillators.mjs';
import { Engine } from './macro-engines-a.mjs';

function carrier(phase, shape) {
  shape = f(shape * 3);
  const si = trunc(shape), sf = f(shape - si);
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
  return f(f(sine(phase) + 1) * 0.25);
}
function grainlet(carrierPhase, formantPhase, shape, bleed) {
  const c = carrier(carrierPhase, shape), formant = sine(formantPhase);
  return f(f(c * f(formant + bleed)) / f(1 + bleed));
}

export class GrainletOscillator {
  init() { this.carrierPhase = 0; this.formantPhase = 0; this.nextSample = 0; this.carrierFrequency = 0; this.formantFrequency = 0; this.carrierShape = 0; this.carrierBleed = 0; }
  render(carrierF, formantF, shape, bleed, output) {
    const size = output.length;
    if (carrierF >= MAX_FREQUENCY * 0.5) carrierF = MAX_FREQUENCY * 0.5;
    if (formantF >= MAX_FREQUENCY) formantF = MAX_FREQUENCY;
    const cfm = new Interp(this, 'carrierFrequency', carrierF, size), ffm = new Interp(this, 'formantFrequency', formantF, size);
    const sm = new Interp(this, 'carrierShape', shape, size), bm = new Interp(this, 'carrierBleed', bleed, size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const f0 = cfm.next(), f1 = ffm.next();
      this.carrierPhase = f(this.carrierPhase + f0);
      if (this.carrierPhase >= 1) {
        this.carrierPhase = f(this.carrierPhase - 1);
        const resetTime = f(this.carrierPhase / f0);
        const before = grainlet(1, f(this.formantPhase + f(f(1 - resetTime) * f1)), sm.subsample(f(1 - resetTime)), bm.subsample(f(1 - resetTime)));
        const after = grainlet(0, 0, sm.subsample(1), bm.subsample(1));
        const d = f(after - before);
        ts = f(ts + f(d * thisBlepSample(resetTime))); next = f(next + f(d * nextBlepSample(resetTime)));
        this.formantPhase = f(resetTime * f1);
      } else {
        this.formantPhase = f(this.formantPhase + f1);
        if (this.formantPhase >= 1) this.formantPhase = f(this.formantPhase - 1);
      }
      next = f(next + grainlet(this.carrierPhase, this.formantPhase, sm.next(), bm.next()));
      output[n] = ts;
    }
    this.nextSample = next;
  }
}

function zShape(c, d, fr, shape, mode) {
  let rampDown = f(0.5 * f(1 + sine(f(f(0.5 * d) + 0.25))));
  let offset, phaseShift;
  if (mode < f(0.333)) { offset = 1; phaseShift = f(0.25 + f(mode * 1.5)); }
  else if (mode < f(0.666)) { phaseShift = f(f(0.7495) - f(f(mode - f(0.33)) * 0.75)); offset = -sine(phaseShift); }
  else { phaseShift = f(f(0.7495) - f(f(mode - f(0.33)) * 0.75)); offset = f(0.001); }
  const discontinuity = sine(f(fr + phaseShift));
  let contour;
  if (shape < 0.5) {
    shape = f(shape * 2);
    if (c >= 0.5) rampDown = f(rampDown * shape);
    contour = f(1 + f(f(sine(f(c + 0.25)) - 1) * shape));
  } else contour = sine(f(c + f(shape * 0.5)));
  return f(f(f(rampDown * f(offset + discontinuity)) - offset) * contour);
}

export class ZOscillator {
  init() {
    this.carrierPhase = 0; this.discontinuityPhase = 0; this.formantPhase = 0; this.nextSample = 0;
    this.carrierFrequency = 0; this.formantFrequency = 0; this.carrierShape = 0; this.modeState = 0;
  }
  render(carrierF, formantF, shape, mode, output) {
    const size = output.length;
    if (carrierF >= MAX_FREQUENCY * 0.5) carrierF = MAX_FREQUENCY * 0.5;
    if (formantF >= MAX_FREQUENCY) formantF = MAX_FREQUENCY;
    const cfm = new Interp(this, 'carrierFrequency', carrierF, size), ffm = new Interp(this, 'formantFrequency', formantF, size);
    const sm = new Interp(this, 'carrierShape', shape, size), mm = new Interp(this, 'modeState', mode, size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const f0 = cfm.next(), f1 = ffm.next();
      this.discontinuityPhase = f(this.discontinuityPhase + f(2 * f0));
      this.carrierPhase = f(this.carrierPhase + f0);
      if (this.discontinuityPhase >= 1) {
        this.discontinuityPhase = f(this.discontinuityPhase - 1);
        const resetTime = f(this.discontinuityPhase / f(2 * f0));
        const before = zShape(this.carrierPhase >= 1 ? 1 : 0.5, 1, f(this.formantPhase + f(f(1 - resetTime) * f1)), sm.subsample(f(1 - resetTime)),
          mm.subsample(f(1 - resetTime)));
        const after = zShape(this.carrierPhase >= 1 ? 0 : 0.5, 0, 0, sm.subsample(1), mm.subsample(1));
        const d = f(after - before);
        ts = f(ts + f(d * thisBlepSample(resetTime))); next = f(next + f(d * nextBlepSample(resetTime)));
        this.formantPhase = f(resetTime * f1);
        if (this.carrierPhase > 1) this.carrierPhase = f(this.discontinuityPhase * 0.5);
      } else {
        this.formantPhase = f(this.formantPhase + f1);
        if (this.formantPhase >= 1) this.formantPhase = f(this.formantPhase - 1);
      }
      if (this.carrierPhase >= 1) this.carrierPhase = f(this.carrierPhase - 1);
      next = f(next + zShape(this.carrierPhase, this.discontinuityPhase, this.formantPhase, sm.next(), mm.next()));
      output[n] = ts;
    }
    this.nextSample = next;
  }
}

export class GrainEngine extends Engine {
  constructor() { super(); this.grainlet = [new GrainletOscillator(), new GrainletOscillator()]; this.z = new ZOscillator(); this.dc = [new OnePoleFilter(), new OnePoleFilter()]; }
  init() { this.grainlet[0].init(); this.grainlet[1].init(); this.z.init(); this.dc[0].init(); this.dc[1].init(); }
  render(p, output, aux, enveloped) {
    const root = p.note, f0 = noteToFrequency(root);
    const f1 = noteToFrequency(f(24 + f(84 * p.timbre)));
    const ratio = semitonesToRatio(f(-24 + f(48 * p.harmonics)));
    const bleed = p.harmonics < 0.5 ? f(1 - f(2 * p.harmonics)) : 0;
    const bleedFixed = f(bleed * f(2 - bleed));
    const shape = f(f(0.33) + f(f(p.morph - f(0.33)) * Math.max(f(1 - f(f0 * 24)), 0)));
    this.grainlet[0].render(f0, f1, shape, bleedFixed, output);
    this.grainlet[1].render(f0, f(f1 * ratio), shape, bleedFixed, aux);
    this.dc[0].setF(DIRTY, f(f(0.3) * f0));
    for (let i = 0; i < output.length; i++) output[i] = this.dc[0].process(HP, f(output[i] + aux[i]));
    const cutoff = noteToFrequency(f(root + f(96 * p.timbre)));
    this.z.render(f0, cutoff, p.morph, p.harmonics, aux);
    this.dc[1].setF(DIRTY, f(f(0.3) * f0));
    for (let i = 0; i < aux.length; i++) aux[i] = this.dc[1].process(HP, aux[i]);
    return enveloped;
  }
}

const INTEGER_HARMONICS = Array.from({ length: 24 }, (_, i) => i);
const ORGAN_HARMONICS = [0, 1, 2, 3, 5, 7, 9, 11];
function updateAmplitudes(centroid, slope, bumps, amplitudes, offset, indices) {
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
    const bump = f(1 + sine(b));
    gain = f(gain * bump); gain = f(gain * gain); gain = f(gain * gain);
    const j = offset + indices[i];
    amplitudes[j] = onePole(amplitudes[j], gain, f(0.001));
    sum = f(sum + amplitudes[j]);
  }
  sum = f(1 / sum);
  for (let i = 0; i < count; i++) amplitudes[offset + indices[i]] = f(amplitudes[offset + indices[i]] * sum);
}

export class HarmonicOscillator {
  constructor(count) { this.count = count; this.amplitude = new Float32Array(count); this.increment = new Float32Array(count); this.phase = 0; this.frequency = 0; }
  init() { this.phase = 0; this.frequency = 0; this.amplitude.fill(0); }
  render(first, fr, amplitudes, offset, output) {
    const size = output.length;
    if (fr >= 0.5) fr = 0.5;
    const fm = new Interp(this, 'frequency', fr, size);
    for (let i = 0; i < this.count; i++) {
      let hf = f(fr * (first + i));
      if (hf >= 0.5) hf = 0.5;
      this.increment[i] = f(f(f(amplitudes[offset + i] * f(1 - f(hf * 2))) - this.amplitude[i]) / size);
    }
    for (let n = 0; n < size; n++) {
      this.phase = f(this.phase + fm.next());
      if (this.phase >= 1) this.phase = f(this.phase - 1);
      const twoX = f(2 * sineNoWrap(this.phase));
      let previous, current;
      if (first === 1) { previous = 1; current = f(twoX * 0.5); }
      else { previous = sine(f(f(this.phase * f(first - 1)) + 0.25)); current = sine(f(this.phase * first)); }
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
  }
}

export class AdditiveEngine extends Engine {
  constructor() { super(); this.oscillators = [new HarmonicOscillator(12), new HarmonicOscillator(12), new HarmonicOscillator(12)]; this.amplitudes = new Float32Array(36); }
  init() { for (const h of this.oscillators) h.init(); }
  reset() { this.amplitudes.fill(0); }
  render(p, output, aux, enveloped) {
    const f0 = noteToFrequency(p.note), centroid = p.timbre, rawBumps = p.harmonics;
    const rawSlope = f(f(1 - f(f(0.6) * rawBumps)) * p.morph);
    const slope = f(f(0.01) + f(f(f(f(1.99) * rawSlope) * rawSlope) * rawSlope));
    const bumps = f(f(16 * rawBumps) * rawBumps);
    updateAmplitudes(centroid, slope, bumps, this.amplitudes, 0, INTEGER_HARMONICS);
    this.oscillators[0].render(1, f0, this.amplitudes, 0, output);
    this.oscillators[1].render(13, f0, this.amplitudes, 12, output);
    updateAmplitudes(centroid, slope, bumps, this.amplitudes, 24, ORGAN_HARMONICS);
    this.oscillators[2].render(1, f0, this.amplitudes, 24, aux);
    return enveloped;
  }
}
