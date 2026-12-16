// ModalBar, BandedWG, VoicForm, Mesh2D and Resonate of STK for the live twin of the `physical` block: the JS of src/Ample.Audio/Stk/StkModal.cs, line for
// line (same operations in the same order, so the samples equal the C#). Ported from the Synthesis ToolKit in C++ (STK) by Perry R. Cook and Gary P. Scavone,
// thestk/stk commit 6aacd35, MIT-like licence (LICENSES/stk.txt): Modal, ModalBar, BandedWG, BowTable, VoicForm, SingWave, Modulate, FormSwep, Mesh2D,
// Resonate, BiQuad, OnePole, FileWvIn. A modification. @ample:physical
import { M, PI, TWO_PI, ONE_OVER_128, StkRandom, Envelope, SineWave, OneZero, OnePoleGain, DelayL, Adsr, REGISTER, powCore, sinCosCore, VOICE_OUT } from './stk-core.mjs';
import { Marmstk1, Impuls20, PhonemeNames, voiceGain, noiseGain, formantFrequency, formantRadius, formantGain } from './stk-tables.mjs';
import { FileLoop, FILE_RATE, table } from './stk-fm.mjs';

/** BiQuad with an input gain, a resonance (two poles) and a notch (two zeros), as STK's BiQuad and Filter. */
export class Reso {
  constructor(sampleRate) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.b0 = 1.0; this.b1 = 0; this.b2 = 0; this.a1 = 0; this.a2 = 0; this.in1 = 0; this.in2 = 0; this.out1 = 0; this.out2 = 0;
    this.gain = 1.0; this.last = 0;
  }
  setEqualGainZeroes() { this.b0 = 1.0; this.b1 = 0.0; this.b2 = -1.0; }
  setResonance(frequency, radius, normalize = false) {
    this.a2 = radius * radius;
    this.a1 = -2.0 * radius * M.cos(TWO_PI * frequency / this.sampleRate);
    if (normalize) { this.b0 = 0.5 - (0.5 * this.a2); this.b1 = 0.0; this.b2 = -this.b0; }
    else { this.b0 = 1.0; this.b1 = 0.0; this.b2 = 0.0; }
  }
  setNotch(frequency, radius) {
    this.b0 = 1.0;
    this.b1 = -2.0 * radius * M.cos(TWO_PI * frequency / this.sampleRate);
    this.b2 = radius * radius;
    this.a1 = 0.0;
    this.a2 = 0.0;
  }
  clear() { this.in1 = this.in2 = this.out1 = this.out2 = 0; this.last = 0; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const input = this.in;
    const in0 = this.gain * input;
    let y = (this.b0 * in0) + (this.b1 * this.in1) + (this.b2 * this.in2);
    y -= (this.a2 * this.out2) + (this.a1 * this.out1);
    this.in2 = this.in1; this.in1 = in0; this.out2 = this.out1; this.out1 = y;
    this.last = y;
    this.out = y;
  }
}

/** FileWvIn: a rawwave played once at a rate (linear interpolation when the rate is not whole). */
export class WvIn {
  constructor(raw, sampleRate) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.data = table(raw);
    this.fileSize = raw.length;
    this.time = 0; this.rate = 0; this.interpolate = false; this.finished = false;
    this.setRate(FILE_RATE / sampleRate);
    this.reset();
  }
  setRate(r) {
    this.rate = r;
    if (this.rate < 0 && this.time === 0.0) this.time = this.fileSize - 1.0;
    this.interpolate = this.rate % 1.0 !== 0.0;
  }
  reset() { this.time = 0.0; this.finished = false; }
  tick() { this.run(); return this.out; }
  run() {
    if (this.finished) { this.out = 0.0; return; }
    if (this.time < 0.0 || this.time > this.fileSize - 1.0) { this.finished = true; { this.out = 0.0; return; } }
    let last;
    if (this.interpolate) {   // interpolate(this.data, this.time), written out (no number boxed per sample)
      const i = Math.trunc(this.time), alpha = this.time - i;
      last = this.data[i];
      if (alpha > 0.0) last += alpha * (this.data[i + 1] - last);
    } else last = this.data[Math.trunc(this.time)];
    this.time += this.rate;
    this.out = last;
  }
}

/** Modal: a strike (a rawwave through a one-pole) into resonant two-pole filters, one per mode. */
class Modal {
  constructor(sampleRate, modes) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.modes = modes;
    this.onepole = new OnePoleGain();
    this.ratios = new Float64Array(modes);
    this.radii = new Float64Array(modes);
    this.filters = [];
    for (let i = 0; i < modes; i++) { const f = new Reso(sampleRate); f.setEqualGainZeroes(); this.filters.push(f); }
    this.vibrato = new SineWave(sampleRate);
    this.vibrato.setFrequency(6.0);
    this.envelope = new Envelope();
    this.wave = null;
    this.vibratoGain = 0; this.masterGain = 1.0; this.directGain = 0; this.baseFrequency = 440.0;
  }
  setFrequency(frequency) {
    this.baseFrequency = frequency;
    for (let i = 0; i < this.modes; i++) this.setRatioAndRadius(i, this.ratios[i], this.radii[i]);
  }
  setRatioAndRadius(index, ratio, radius) {
    const nyquist = this.sampleRate / 2.0;
    let temp;
    if (ratio * this.baseFrequency < nyquist) this.ratios[index] = ratio;
    else {
      temp = ratio;
      while (temp * this.baseFrequency > nyquist) temp *= 0.5;
      this.ratios[index] = temp;
    }
    this.radii[index] = radius;
    temp = ratio < 0 ? -ratio : ratio * this.baseFrequency;
    this.filters[index].setResonance(temp, radius);
  }
  setModeGain(index, gain) { this.filters[index].gain = gain; }
  setVibratoRate(rate) { this.vibrato.setFrequency(rate); }
  modeFrequency(i) { return this.ratios[i] < 0 ? -this.ratios[i] : this.ratios[i] * this.baseFrequency; }
  strike(amplitude) {
    this.envelope.rate = 1.0;
    this.envelope.setTarget(amplitude);
    this.onepole.setPole(1.0 - amplitude);
    this.envelope.run();
    this.wave.reset();
    for (let i = 0; i < this.modes; i++) this.filters[i].setResonance(this.modeFrequency(i), this.radii[i]);
  }
  noteOn(frequency, amplitude) { this.strike(amplitude); this.setFrequency(frequency); }
  noteOff(amplitude) { this.damp(1.0 - (amplitude * 0.03)); }
  damp(amplitude) { for (let i = 0; i < this.modes; i++) this.filters[i].setResonance(this.modeFrequency(i), this.radii[i] * amplitude); }
  tick() { this.run(); return this.out; }
  run() {
    let temp = this.masterGain * (this.onepole.in = (this.wave.run(), this.wave.out) * (this.envelope.run(), this.envelope.out), this.onepole.run(), this.onepole.out);
    let temp2 = 0.0;
    for (let i = 0; i < this.modes; i++) temp2 += (this.filters[i].in = temp, this.filters[i].run(), this.filters[i].out);
    temp2 -= temp2 * this.directGain;
    temp2 += this.directGain * temp;
    if (this.vibratoGain !== 0.0) {
      temp = 1.0 + ((this.vibrato.run(), this.vibrato.out) * this.vibratoGain);
      temp2 = temp * temp2;
    }
    this.out = VOICE_OUT[0] = temp2;
  }
}

const BAR_PRESETS = [
  [[1.0, 3.99, 10.65, -2443], [0.9996, 0.9994, 0.9994, 0.999], [0.04, 0.01, 0.01, 0.008], [0.429688, 0.445312, 0.093750]],
  [[1.0, 2.01, 3.9, 14.37], [0.99995, 0.99991, 0.99992, 0.9999], [0.025, 0.015, 0.015, 0.015], [0.390625, 0.570312, 0.078125]],
  [[1.0, 4.08, 6.669, -3725.0], [0.999, 0.999, 0.999, 0.999], [0.06, 0.05, 0.03, 0.02], [0.609375, 0.359375, 0.140625]],
  [[1.0, 2.777, 7.378, 15.377], [0.996, 0.994, 0.994, 0.99], [0.04, 0.01, 0.01, 0.008], [0.460938, 0.375000, 0.046875]],
  [[1.0, 2.777, 7.378, 15.377], [0.99996, 0.99994, 0.99994, 0.9999], [0.02, 0.005, 0.005, 0.004], [0.453125, 0.250000, 0.101562]],
  [[1.0, 1.777, 2.378, 3.377], [0.996, 0.994, 0.994, 0.99], [0.04, 0.01, 0.01, 0.008], [0.312500, 0.445312, 0.109375]],
  [[1.0, 1.004, 1.013, 2.377], [0.9999, 0.9999, 0.9999, 0.999], [0.02, 0.005, 0.005, 0.004], [0.398438, 0.296875, 0.070312]],
  [[1.0, 4.0, -1320.0, -3960.0], [0.9996, 0.999, 0.9994, 0.999], [0.04, 0.01, 0.01, 0.008], [0.453125, 0.453125, 0.070312]],
  [[1.0, 1.217, 1.475, 1.729], [0.999, 0.999, 0.999, 0.999], [0.03, 0.03, 0.03, 0.03], [0.390625, 0.570312, 0.078125]],
];

/** ModalBar: struck bars on four modes. */
export class ModalBar extends Modal {
  constructor(sampleRate) {
    super(sampleRate, 4);
    this.wave = new WvIn(Marmstk1, sampleRate);
    this.wave.setRate(0.5 * 22050.0 / sampleRate);
    this.setPreset(0);
  }
  setStickHardness(hardness) {
    this.wave.setRate(0.25 * M.pow(4.0, hardness));
    this.masterGain = 0.1 + (1.8 * hardness);
  }
  setStrikePosition(position) {
    const temp2 = position * PI;
    let temp = M.sin(temp2);
    this.setModeGain(0, 0.12 * temp);
    temp = M.sin(0.05 + (3.9 * temp2));
    this.setModeGain(1, -0.03 * temp);
    temp = M.sin(-0.05 + (11 * temp2));
    this.setModeGain(2, 0.11 * temp);
  }
  setPreset(preset) {
    const temp = preset % 9;
    const p = BAR_PRESETS[temp];
    for (let i = 0; i < 4; i++) { this.setRatioAndRadius(i, p[0][i], p[1][i]); this.setModeGain(i, p[2][i]); }
    this.setStickHardness(p[3][0]);
    this.setStrikePosition(p[3][1]);
    this.directGain = p[3][2];
    this.vibratoGain = temp === 1 ? 0.2 : 0.0;
  }
  controlChange(number, value) {
    const v = value * ONE_OVER_128;
    if (number === 2) this.setStickHardness(v);
    else if (number === 4) this.setStrikePosition(v);
    else if (number === 16) this.setPreset(Math.trunc(value));
    else if (number === 8) this.directGain = v;
    else if (number === 1) this.vibratoGain = v * 0.3;
    else if (number === 11) this.vibrato.setFrequency(v * 12.0);
    else if (number === 128) this.envelope.setTarget(v);
  }
}

const BANDED_MAX_MODES = 20, BANDED_MAX_DELAY = 4095;

/** BandedWG: banded waveguides (uniform bar, tuned bar, glass harmonica, Tibetan bowl), plucked or bowed. */
export class BandedWG {
  constructor(sampleRate) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.adsr = new Adsr(sampleRate);
    this.bandpass = []; this.delay = [];
    for (let i = 0; i < BANDED_MAX_MODES; i++) { this.bandpass.push(new Reso(sampleRate)); this.delay.push(new DelayL()); }
    this.delays = new Float64Array(BANDED_MAX_MODES);
    this.modes = new Float64Array(BANDED_MAX_MODES);
    this.gains = new Float64Array(BANDED_MAX_MODES);
    this.basegains = new Float64Array(BANDED_MAX_MODES);
    this.excitation = new Float64Array(BANDED_MAX_MODES);
    this.doPluck = true; this.trackVelocity = false;
    this.nModes = 0; this.presetModes = 0;
    this.bowSlope = 3.0;
    this.maxVelocity = 0; this.frequency = 220.0; this.baseGain = 0.999; this.integrationConstant = 0; this.velocityInput = 0;
    this.bowVelocity = 0; this.bowTarget = 0; this.bowPosition = 0;
    this.adsr.setAllTimes(0.02, 0.005, 0.9, 0.01);
    this.setPreset(0);
    this.baseGain = 0.999;
  }
  setModes(ratios, decay) {
    this.presetModes = ratios.length;
    for (let i = 0; i < this.presetModes; i++) { this.modes[i] = ratios[i]; this.basegains[i] = M.pow(decay, i + 1); this.excitation[i] = 1.0; }
  }
  setPreset(preset) {
    switch (preset) {
      case 1: this.setModes([1.0, 4.0198391420, 10.7184986595, 18.0697050938], 0.999); break;
      case 2: this.setModes([1.0, 2.32, 4.25, 6.63, 9.38], 0.999); break;
      case 3: {
        this.presetModes = 12;
        const m = [0.996108344, 1.0038916562, 2.979178, 2.99329767, 5.704452, 5.704452, 8.9982, 9.01549726, 12.83303, 12.807382, 17.2808219, 21.97602739726];
        const g = [0.999925960128219, 0.999925960128219, 0.999982774366897, 0.999982774366897, 1.0, 1.0, 1.0, 1.0, 0.999965497558225, 0.999965497558225,
          0.9999999999999999999965497558225, 0.999999999999999965497558225];
        const e = [11.900357 / 10.0, 11.900357 / 10.0, 10.914886 / 10.0, 10.914886 / 10.0, 42.995041 / 10.0, 42.995041 / 10.0, 40.063034 / 10.0, 40.063034 / 10.0,
          7.063034 / 10.0, 7.063034 / 10.0, 57.063034 / 10.0, 57.063034 / 10.0];
        for (let i = 0; i < 12; i++) { this.modes[i] = m[i]; this.basegains[i] = g[i]; this.excitation[i] = e[i]; }
        break;
      }
      default: this.setModes([1.0, 2.756, 5.404, 8.933], 0.9); break;
    }
    this.nModes = this.presetModes;
    this.setFrequency(this.frequency);
  }
  setFrequency(f) {
    if (f > 1568.0) f = 1568.0;
    const baseLength = this.sampleRate / f;
    for (let i = 0; i < this.presetModes; i++) {
      const length = Math.trunc(baseLength / this.modes[i]);
      if (length > 2.0) {
        if (length + 1 <= BANDED_MAX_DELAY + 1) { this.delay[i].setDelay(length); this.delays[i] = length; }
        this.gains[i] = this.basegains[i];
      } else { this.nModes = i; break; }
      let radius = 1.0 - (PI * 32 / this.sampleRate);
      if (radius < 0.0) radius = 0.0;
      this.bandpass[i].setResonance(f * this.modes[i], radius, true);
      this.delay[i].clear();
      this.bandpass[i].clear();
    }
  }
  startBowing(amplitude, rate) { this.adsr.setAttackRate(rate); this.adsr.keyOn(); this.maxVelocity = 0.03 + (0.1 * amplitude); }
  stopBowing(rate) { this.adsr.setReleaseRate(rate); this.adsr.keyOff(); }
  pluck(amplitude) {
    const minLength = this.delays[this.nModes - 1];
    for (let i = 0; i < this.nModes; i++) {
      for (let j = 0; j < Math.trunc(this.delays[i] / minLength); j++) (this.delay[i].in = this.excitation[i] * amplitude / this.nModes, this.delay[i].run(), this.delay[i].out);
    }
  }
  noteOn(f, amplitude) {
    this.setFrequency(f);
    if (this.doPluck) this.pluck(amplitude);
    else this.startBowing(amplitude, amplitude * 0.001);
  }
  noteOff(amplitude) { if (!this.doPluck) this.stopBowing((1.0 - amplitude) * 0.005); }
  tick() { this.run(); return this.out; }
  run() {
    let input = 0.0;
    if (!this.doPluck) {
      this.velocityInput = this.integrationConstant === 0.0 ? 0.0 : this.integrationConstant * this.velocityInput;
      for (let k = 0; k < this.nModes; k++) this.velocityInput += this.baseGain * this.delay[k].last;
      if (this.trackVelocity) {
        this.bowVelocity *= 0.9995;
        this.bowVelocity += this.bowTarget;
        this.bowTarget *= 0.995;
      } else {
        this.bowVelocity = (this.adsr.run(), this.adsr.out) * this.maxVelocity;
      }
      input = this.bowVelocity - this.velocityInput;
      const sample = input * this.bowSlope;   // bow(input), written out with the maths' core: no number boxed per sample
      REGISTER[0] = Math.abs(sample) + 0.75; REGISTER[1] = -4.0; powCore();
      let bowed = REGISTER[0];
      if (bowed < 0.01) bowed = 0.01;
      if (bowed > 0.98) bowed = 0.98;
      input *= bowed;
      input /= this.nModes;
    }
    let data = 0.0;
    for (let k = 0; k < this.nModes; k++) {
      this.bandpass[k].in = input + (this.gains[k] * this.delay[k].last); this.bandpass[k].run();
      this.delay[k].in = this.bandpass[k].last; this.delay[k].run();
      data += this.bandpass[k].last;
    }
    this.out = VOICE_OUT[0] = data * 4;
  }
  controlChange(number, value) {
    const v = value * ONE_OVER_128;
    switch (number) {
      case 2: this.doPluck = v === 0.0; if (!this.doPluck) this.bowSlope = 10.0 - (9.0 * v); break;
      case 4: this.trackVelocity = true; this.bowTarget += 0.005 * (v - this.bowPosition); this.bowPosition = v; break;
      case 128: this.trackVelocity = false; this.maxVelocity = 0.13 * v; this.adsr.setTarget(v); break;
      case 1:
        this.baseGain = 0.8999999999999999 + (0.1 * v);
        for (let i = 0; i < this.nModes; i++) this.gains[i] = this.basegains[i] * this.baseGain;
        break;
      case 11: this.integrationConstant = v; break;
      case 64: this.doPluck = value < 65; break;
      case 65: this.trackVelocity = value >= 65; break;
      case 16: this.setPreset(Math.trunc(value)); break;
      default: break;
    }
  }
}

/** FormSwep: a two-pole formant filter that sweeps to a target frequency, radius and gain. */
export class FormSwep {
  constructor(sampleRate) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.frequency = 0; this.radius = 0; this.gain = 1.0;
    this.startFrequency = 0; this.startRadius = 0; this.startGain = 0; this.targetFrequency = 0; this.targetRadius = 0; this.targetGain = 1.0;
    this.deltaFrequency = 0; this.deltaRadius = 0; this.deltaGain = 0; this.sweepState = 0; this.sweepRate = 0.002;
    this.dirty = false;
    this.b0 = 0; this.b1 = 0; this.b2 = 0; this.a1 = 0; this.a2 = 0; this.in1 = 0; this.in2 = 0; this.out1 = 0; this.out2 = 0;
  }
  setSweepRate(rate) { this.sweepRate = rate; }
  clear() { this.in1 = this.in2 = this.out1 = this.out2 = 0; }
  setResonance(f, r) { this.radius = r; this.frequency = f; this.resonate(); }
  resonate() {   // setResonance(this.frequency, this.radius), with no number argument or result (#2744)
    const r = this.radius, f = this.frequency;
    this.a2 = r * r;
    REGISTER[0] = TWO_PI * f / this.sampleRate; sinCosCore();
    this.a1 = -2.0 * r * REGISTER[1];
    this.b0 = 0.5 - (0.5 * this.a2);
    this.b1 = 0.0;
    this.b2 = -this.b0;
  }
  setTargets(f, r, g) {
    this.dirty = true;
    this.startFrequency = this.frequency; this.startRadius = this.radius; this.startGain = this.gain;
    this.targetFrequency = f; this.targetRadius = r; this.targetGain = g;
    this.deltaFrequency = f - this.frequency; this.deltaRadius = r - this.radius; this.deltaGain = g - this.gain;
    this.sweepState = 0.0;
  }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const input = this.in;
    if (this.dirty) {
      this.sweepState += this.sweepRate;
      if (this.sweepState >= 1.0) {
        this.sweepState = 1.0;
        this.dirty = false;
        this.radius = this.targetRadius; this.frequency = this.targetFrequency; this.gain = this.targetGain;
      } else {
        this.radius = this.startRadius + (this.deltaRadius * this.sweepState);
        this.frequency = this.startFrequency + (this.deltaFrequency * this.sweepState);
        this.gain = this.startGain + (this.deltaGain * this.sweepState);
      }
      this.resonate();
    }
    const in0 = this.gain * input;
    let y = (this.b0 * in0) + (this.b1 * this.in1) + (this.b2 * this.in2);
    y -= (this.a2 * this.out2) + (this.a1 * this.out1);
    this.in2 = this.in1; this.in1 = in0; this.out2 = this.out1; this.out1 = y;
    this.out = y;
  }
}

/** Modulate: a vibrato plus a random wobble (a noise value held for 330 samples at 22050 Hz, through a one-pole). */
export class Modulate {
  constructor(sampleRate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.random = random;
    this.vibrato = new SineWave(sampleRate);
    this.vibrato.setFrequency(6.0);
    this.filter = new OnePoleGain();
    this.noiseRate = Math.trunc(330.0 * sampleRate / 22050.0) >>> 0;
    this.noiseCounter = this.noiseRate;
    this.filter.setPole(0.999);
    this.filter.gain = 0.05;
    this.vibratoGain = 0.04;
    this.noiseLast = 0;
  }
  use(r) { this.random = r; }
  setVibratoRate(rate) { this.vibrato.setFrequency(rate); }
  setVibratoGain(gain) { this.vibratoGain = gain; }
  setRandomGain(gain) { this.filter.gain = gain; }
  tick() { this.run(); return this.out; }
  run() {
    let last = this.vibratoGain * (this.vibrato.run(), this.vibrato.out);
    if (this.noiseCounter++ >= this.noiseRate) { this.noiseLast = (this.random.noiseRun(), this.random.out); this.noiseCounter = 0; }
    last += (this.filter.in = this.noiseLast, this.filter.run(), this.filter.out);
    this.out = last;
  }
}

/** The seed STK's Noise has when it is made (srand(time) there; fixed here), as StkSingWave.StartSeed. */
export const SING_START_SEED = 7;

/** SingWave: a looped rawwave (a glottal pulse) with vibrato, a random pitch wobble, a pitch sweep and a gain envelope. */
export class SingWave {
  constructor(raw, sampleRate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.fileSize = raw.length;
    this.wave = new FileLoop(raw, sampleRate);
    this.modulator = new Modulate(sampleRate, new StkRandom(SING_START_SEED));
    this.envelope = new Envelope();
    this.pitchEnvelope = new Envelope();
    this.sweepRate = 0.001;
    this.rate = 1.0;
    this.modulator.setVibratoRate(6.0);
    this.modulator.setVibratoGain(0.04);
    this.modulator.setRandomGain(0.005);
    this.setFrequency(75.0);
    this.pitchEnvelope.rate = 1.0;
    this.run();
    this.run();
    this.pitchEnvelope.rate = this.sweepRate * this.rate;
    this.modulator.use(random);
  }
  setFrequency(frequency) {
    let temp = this.rate;
    this.rate = this.fileSize * frequency / this.sampleRate;
    temp -= this.rate;
    if (temp < 0) temp = -temp;
    this.pitchEnvelope.setTarget(this.rate);
    this.pitchEnvelope.rate = this.sweepRate * temp;
  }
  setVibratoRate(r) { this.modulator.setVibratoRate(r); }
  setVibratoGain(g) { this.modulator.setVibratoGain(g); }
  setGainRate(r) { this.envelope.rate = r; }
  setGainTarget(t) { this.envelope.setTarget(t); }
  noteOff() { this.envelope.setTarget(0.0); }
  tick() { this.run(); return this.out; }
  run() {
    let newRate = (this.pitchEnvelope.run(), this.pitchEnvelope.out);
    newRate += newRate * (this.modulator.run(), this.modulator.out);
    this.wave.rate = newRate; this.wave.interpolate = newRate % 1.0 !== 0.0;   // this.wave.setRate(newRate), written out (no number argument, #2744)
    let last = (this.wave.run(), this.wave.out);
    last *= (this.envelope.run(), this.envelope.out);
    this.out = last;
  }
}

/** VoicForm: a sung voice, a glottal pulse and noise through four sweeping formant filters (32 phonemes). */
export class VoicForm {
  constructor(sampleRate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.random = random;
    this.voiced = new SingWave(Impuls20, sampleRate, random);
    this.noiseEnv = new Envelope();
    this.filters = [0, 1, 2, 3].map(() => new FormSwep(sampleRate));
    this.onepole = new OnePoleGain();
    this.onezero = new OneZero();
    this.voiced.setGainRate(0.001);
    this.voiced.setGainTarget(0.0);
    for (let i = 0; i < 4; i++) this.filters[i].setSweepRate(0.001);
    this.onezero.setZero(-0.9);
    this.onepole.setPole(0.9);
    this.noiseEnv.rate = 0.001;
    this.noiseEnv.setTarget(0.0);
    this.setPhoneme('eee');
  }
  setVibratoRate(rate) { this.voiced.setVibratoRate(rate); }
  setPhoneme(phoneme) {
    const i = PhonemeNames.indexOf(phoneme);
    if (i < 0) return false;
    this.targets(i, 1.0);
    return true;
  }
  noteOn(frequency, amplitude) {
    this.voiced.setFrequency(frequency);
    this.voiced.setGainTarget(amplitude);
    this.onepole.setPole(0.97 - (amplitude * 0.2));
  }
  noteOff() { this.voiced.noteOff(); this.noiseEnv.setTarget(0.0); }
  controlChange(number, value) {
    const v = value * ONE_OVER_128;
    if (number === 2) { this.voiced.setGainTarget(1.0 - v); this.noiseEnv.setTarget(0.01 * v); }
    else if (number === 4) {
      let temp = 0.0;
      let i = Math.trunc(value) >>> 0;
      if (i < 32) temp = 0.9;
      else if (i < 64) { i -= 32; temp = 1.0; }
      else if (i < 96) { i -= 64; temp = 1.1; }
      else if (i < 128) { i -= 96; temp = 1.2; }
      else if (i === 128) { i = 0; temp = 1.4; }
      this.targets(i, temp);
    }
    else if (number === 11) this.voiced.setVibratoRate(v * 12.0);
    else if (number === 1) this.voiced.setVibratoGain(v * 0.2);
    else if (number === 128) { this.voiced.setGainTarget(v); this.onepole.setPole(0.97 - (v * 0.2)); }
  }
  tick() { this.run(); return this.out; }
  run() {
    let temp = (this.onepole.in = (this.onezero.in = (this.voiced.run(), this.voiced.out), this.onezero.run(), this.onezero.out), this.onepole.run(), this.onepole.out);
    temp += (this.noiseEnv.run(), this.noiseEnv.out) * (this.random.noiseRun(), this.random.out);
    let last = (this.filters[0].in = temp, this.filters[0].run(), this.filters[0].out);
    last += (this.filters[1].in = temp, this.filters[1].run(), this.filters[1].out);
    last += (this.filters[2].in = temp, this.filters[2].run(), this.filters[2].out);
    last += (this.filters[3].in = temp, this.filters[3].run(), this.filters[3].out);
    this.out = VOICE_OUT[0] = last;
  }
  // the four formants of a phoneme (the foot control scales the frequencies), its voiced and noise gains
  targets(i, factor) {
    for (let p = 0; p < 4; p++) this.filters[p].setTargets(factor * formantFrequency(i, p), formantRadius(i, p), M.pow(10.0, formantGain(i, p) / 20.0));
    this.voiced.setGainTarget(voiceGain(i));
    this.noiseEnv.setTarget(noiseGain(i));
  }
}

const NX_MAX = 12, NY_MAX = 12, V_SCALE = 0.5;

/** Mesh2D: a two-dimensional rectilinear waveguide mesh (a drum head or a plate), struck at the input position; junctions [x, y] at x * NY_MAX + y. */
export class Mesh2D {
  constructor(nX = 10, nY = 10) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.nx = 0; this.ny = 0; this.xInput = 0; this.yInput = 0; this.counter = 0;
    const n = NX_MAX * NY_MAX;
    this.v = new Float64Array(n);
    this.vxp = new Float64Array(n); this.vxm = new Float64Array(n); this.vyp = new Float64Array(n); this.vym = new Float64Array(n);
    this.vxp1 = new Float64Array(n); this.vxm1 = new Float64Array(n); this.vyp1 = new Float64Array(n); this.vym1 = new Float64Array(n);
    this.setNX(nX);
    this.setNY(nY);
    this.filterY = []; this.filterX = [];
    for (let i = 0; i < NY_MAX; i++) { const f = new OnePoleGain(); f.setPole(0.05); f.gain = 0.99; this.filterY.push(f); }
    for (let i = 0; i < NX_MAX; i++) { const f = new OnePoleGain(); f.setPole(0.05); f.gain = 0.99; this.filterX.push(f); }
  }
  setNX(lenX) { if (lenX >= 2 && lenX <= NX_MAX) this.nx = lenX; }
  setNY(lenY) { if (lenY >= 2 && lenY <= NY_MAX) this.ny = lenY; }
  setDecay(decay) { for (const f of this.filterY) f.gain = decay; for (const f of this.filterX) f.gain = decay; }
  setInputPosition(xFactor, yFactor) {
    this.xInput = Math.trunc(xFactor * (this.nx - 1)) & 0xffff;
    this.yInput = Math.trunc(yFactor * (this.ny - 1)) & 0xffff;
  }
  noteOn(frequency, amplitude) {
    const i = (this.xInput * NY_MAX) + this.yInput;
    if ((this.counter & 1) !== 0) { this.vxp1[i] += amplitude; this.vyp1[i] += amplitude; }
    else { this.vxp[i] += amplitude; this.vyp[i] += amplitude; }
  }
  noteOff() {}
  tick() { this.run(); return this.out; }
  run() {
    if ((this.counter & 1) !== 0) this.step(this.vxp1, this.vxm1, this.vyp1, this.vym1, this.vxp, this.vxm, this.vyp, this.vym);
    else this.step(this.vxp, this.vxm, this.vyp, this.vym, this.vxp1, this.vxm1, this.vyp1, this.vym1);
    this.counter++;   // step() left the output in this.out
  }
  controlChange(number, value) {
    const n = value * ONE_OVER_128;
    if (number === 2) this.setNX(Math.trunc((n * (NX_MAX - 2)) + 2) & 0xffff);
    else if (number === 4) this.setNY(Math.trunc((n * (NY_MAX - 2)) + 2) & 0xffff);
    else if (number === 11) this.setDecay(0.9 + (n * 0.1));
    else if (number === 1) this.setInputPosition(n, n);
  }
  // tick0 (reads the plain arrays, writes the 1 arrays) and tick1 (the other way round): one step of the mesh
  step(xp, xm, yp, ym, xp1, xm1, yp1, ym1) {
    const S = NY_MAX, nx = this.nx, ny = this.ny, v = this.v;
    for (let x = 0; x < nx - 1; x++) {
      for (let y = 0; y < ny - 1; y++) v[(x * S) + y] = (xp[(x * S) + y] + xm[((x + 1) * S) + y] + yp[(x * S) + y] + ym[(x * S) + y + 1]) * V_SCALE;
    }
    for (let x = 0; x < nx - 1; x++) {
      for (let y = 0; y < ny - 1; y++) {
        const i = (x * S) + y;
        const vxy = v[i];
        xp1[i + S] = vxy - xm[i + S];
        yp1[i + 1] = vxy - ym[i + 1];
        xm1[i] = vxy - xp[i];
        ym1[i] = vxy - yp[i];
      }
    }
    for (let y = 0; y < ny - 1; y++) {
      xp1[y] = (this.filterY[y].in = xm[y], this.filterY[y].run(), this.filterY[y].out);
      xm1[((nx - 1) * S) + y] = xp[((nx - 1) * S) + y];
    }
    for (let x = 0; x < nx - 1; x++) {
      yp1[x * S] = (this.filterX[x].in = ym[x * S], this.filterX[x].run(), this.filterX[x].out);
      ym1[(x * S) + ny - 1] = yp[(x * S) + ny - 1];
    }
    this.out = VOICE_OUT[0] = xp[((nx - 1) * S) + ny - 2] + yp[((nx - 2) * S) + ny - 1];   // the output (no number returned per sample)
  }
}

/** Resonate: noise through a resonant two-pole filter at the note's frequency, under an ADSR. */
export class Resonate {
  constructor(sampleRate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.random = random;
    this.adsr = new Adsr(sampleRate);
    this.filter = new Reso(sampleRate);
    this.poleFrequency = 4000.0; this.poleRadius = 0.95; this.zeroFrequency = 0; this.zeroRadius = 0;
    this.filter.setResonance(this.poleFrequency, this.poleRadius, true);
  }
  noteOn(frequency, amplitude) { this.adsr.setTarget(amplitude); this.adsr.keyOn(); this.setResonance(frequency, this.poleRadius); }
  noteOff() { this.adsr.keyOff(); }
  setResonance(frequency, radius) { this.poleFrequency = frequency; this.poleRadius = radius; this.filter.setResonance(frequency, radius, true); }
  setNotch(frequency, radius) { this.zeroFrequency = frequency; this.zeroRadius = radius; this.filter.setNotch(frequency, radius); }
  controlChange(number, value) {
    const v = value * ONE_OVER_128;
    if (number === 2) this.setResonance(v * this.sampleRate * 0.5, this.poleRadius);
    else if (number === 4) this.setResonance(this.poleFrequency, v * 0.9999);
    else if (number === 11) this.setNotch(v * this.sampleRate * 0.5, this.zeroRadius);
    else if (number === 1) this.setNotch(this.zeroFrequency, v);
    else if (number === 128) this.adsr.setTarget(v);
  }
  tick() { this.run(); return this.out; }
  run() {
    let last = (this.filter.in = (this.random.noiseRun(), this.random.out), this.filter.run(), this.filter.out);
    last *= (this.adsr.run(), this.adsr.out);
    this.out = VOICE_OUT[0] = last;
  }
}
