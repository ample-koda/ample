// The FM instruments of STK for the live twin of the `physical` block: the JS of src/Ample.Audio/Stk/StkFm.cs, line for line (same operations in the same
// order, so the samples equal the C#). Ported from the Synthesis ToolKit in C++ (STK) by Perry R. Cook and Gary P. Scavone, thestk/stk commit 6aacd35,
// MIT-like licence (LICENSES/stk.txt): FM, Rhodey, Wurley, TubeBell, BeeThree, HevyMetl, PercFlut, FMVoices, TwoZero, FileLoop. A modification. @ample:physical
import { Adsr, SineWave, VOICE_OUT } from './stk-core.mjs';
import { Sinewave, Fwavblnk, formantFrequency } from './stk-tables.mjs';

const ONE_OVER_128 = 0.0078125;
export const FILE_RATE = 22050.0;

/** TwoZero: a two-zero filter with an input gain (FM's feedback, b2 only). */
export class TwoZero {
  constructor() { this.in = 0; this.out = 0; this.b0 = 1.0; this.b1 = 0; this.b2 = 0; this.in1 = 0; this.in2 = 0; this.gain = 1.0; this.last = 0; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const input = this.in;
    const in0 = this.gain * input;
    this.last = (this.b2 * this.in2) + (this.b1 * this.in1) + (this.b0 * in0);
    this.in2 = this.in1;
    this.in1 = in0;
    this.out = this.last;
  }
}

const made = new Map();
/** A rawwave as FileLoop and FileWvIn read it: scaled by 1/32768, a guard point, normalized to a peak of 1 (shared, read only). */
export function table(raw) {
  let data = made.get(raw);
  if (data) return data;
  const gain = 1.0 / 32768.0;
  data = new Float64Array(raw.length + 1);
  for (let i = 0; i < raw.length; i++) data[i] = raw[i] * gain;
  data[raw.length] = data[0];
  let max = 0.0;
  for (const d of data) max = Math.max(max, Math.abs(d));
  if (max > 0.0) {
    max = 1.0 / max;
    max *= 1.0;
    for (let i = 0; i < data.length; i++) data[i] *= max;
  }
  made.set(raw, data);
  return data;
}

/** StkFrames::interpolate on one channel. */
export function interpolate(data, frame) {
  const i = Math.trunc(frame);
  const alpha = frame - i;
  let output = data[i];
  if (alpha > 0.0) output += alpha * (data[i + 1] - output);
  return output;
}

/** FileLoop: a rawwave in a loop at a frequency, with a phase offset. */
export class FileLoop {
  constructor(raw, sampleRate) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.data = table(raw);
    this.fileSize = raw.length;
    this.sampleRate = sampleRate;
    this.time = 0; this.rate = 0; this.phaseOffset = 0; this.interpolate = false; this.wanted = 0;
    this.setRate(FILE_RATE / sampleRate);
  }
  setRate(r) { this.rate = r; this.interpolate = r % 1.0 !== 0.0; }
  setFrequency(frequency) { this.wanted = frequency; this.retune(); }
  // setFrequency(f) with f in this.wanted: the sample path calls it with no number argument (#2744)
  retune() { const r = this.fileSize * this.wanted / this.sampleRate; this.rate = r; this.interpolate = r % 1.0 !== 0.0; }
  addPhaseOffset(angle) { this.phaseOffset = this.fileSize * angle; }
  tick() { this.run(); return this.out; }
  run() {
    const n = this.fileSize;
    while (this.time < 0.0) this.time += n;
    while (this.time >= n) this.time -= n;
    let tyme = this.time;
    if (this.phaseOffset !== 0.0) {
      tyme += this.phaseOffset;
      while (tyme < 0.0) tyme += n;
      while (tyme >= n) tyme -= n;
    }
    let last;
    if (this.interpolate) {   // interpolate(this.data, tyme), written out (no number boxed per sample)
      const i = Math.trunc(tyme), alpha = tyme - i;
      last = this.data[i];
      if (alpha > 0.0) last += alpha * (this.data[i + 1] - last);
    } else last = this.data[Math.trunc(tyme)];
    this.time += this.rate;
    this.out = last;
  }
}

const FM_GAINS = (() => { const g = new Float64Array(100); let t = 1.0; for (let i = 99; i >= 0; i--) { g[i] = t; t *= 0.933033; } return g; })();
const FM_SUS = (() => { const s = new Float64Array(16); let t = 1.0; for (let i = 15; i >= 0; i--) { s[i] = t; t *= 0.707101; } return s; })();

/** FM: four operators (three sinewaves and fwavblnk), their ADSRs, a vibrato and a two-zero feedback. */
class Fm {
  constructor(sampleRate) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = sampleRate;
    this.twozero = new TwoZero();
    this.twozero.b2 = -1.0;
    this.twozero.gain = 0.0;
    this.vibrato = new SineWave(sampleRate);
    this.vibrato.setFrequency(6.0);
    this.ratios = [1.0, 1.0, 1.0, 1.0];
    this.opGains = [1.0, 1.0, 1.0, 1.0];
    this.adsr = [0, 1, 2, 3].map(() => new Adsr(sampleRate));
    this.waves = [new FileLoop(Sinewave, sampleRate), new FileLoop(Sinewave, sampleRate), new FileLoop(Sinewave, sampleRate), new FileLoop(Fwavblnk, sampleRate)];
    this.baseFrequency = 440.0;
    this.modDepth = 0;
    this.control1 = 1.0;
    this.control2 = 1.0;
  }
  setFrequency(frequency) {
    this.baseFrequency = frequency;
    for (let i = 0; i < 4; i++) this.waves[i].setFrequency(this.baseFrequency * this.ratios[i]);
  }
  setRatio(i, ratio) {
    this.ratios[i] = ratio;
    if (ratio > 0.0) this.waves[i].setFrequency(this.baseFrequency * ratio);
    else this.waves[i].setFrequency(ratio);
  }
  setModulationSpeed(speed) { this.vibrato.setFrequency(speed); }
  setModulationDepth(depth) { this.modDepth = depth; }
  keyOn() { for (let i = 0; i < 4; i++) this.adsr[i].keyOn(); }
  keyOff() { for (let i = 0; i < 4; i++) this.adsr[i].keyOff(); }
  noteOff() { this.keyOff(); }
  controlChange(number, value) {
    const v = value * ONE_OVER_128;
    if (number === 2) this.control1 = v * 2.0;
    else if (number === 4) this.control2 = v * 2.0;
    else if (number === 11) this.setModulationSpeed(v * 12.0);
    else if (number === 1) this.setModulationDepth(v);
    else if (number === 128) { this.adsr[1].setTarget(v); this.adsr[3].setTarget(v); }
  }
  algorithm5Tick() {
    const { opGains: g, adsr: a, waves: w } = this;
    let temp = g[1] * (a[1].run(), a[1].out) * (w[1].run(), w[1].out);
    temp *= this.control1;
    w[0].phaseOffset = w[0].fileSize * temp;
    w[3].phaseOffset = w[3].fileSize * this.twozero.last;
    temp = g[3] * (a[3].run(), a[3].out) * (w[3].run(), w[3].out);
    this.twozero.in = temp; this.twozero.run();
    w[2].phaseOffset = w[2].fileSize * temp;
    temp = (1.0 - (this.control2 * 0.5)) * g[0] * (a[0].run(), a[0].out) * (w[0].run(), w[0].out);
    temp += this.control2 * 0.5 * g[2] * (a[2].run(), a[2].out) * (w[2].run(), w[2].out);
    const temp2 = (this.vibrato.run(), this.vibrato.out) * this.modDepth;
    temp *= 1.0 + temp2;
    this.out = VOICE_OUT[0] = temp * 0.5;
  }
  setGains(amplitude, g0, g1, g2, g3) {
    this.opGains[0] = amplitude * FM_GAINS[g0];
    this.opGains[1] = amplitude * FM_GAINS[g1];
    this.opGains[2] = amplitude * FM_GAINS[g2];
    this.opGains[3] = amplitude * FM_GAINS[g3];
  }
}

export class Rhodey extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.setRatio(0, 1.0); this.setRatio(1, 0.5); this.setRatio(2, 1.0); this.setRatio(3, 15.0);
    this.setGains(1.0, 99, 90, 99, 67);
    this.adsr[0].setAllTimes(0.001, 1.50, 0.0, 0.04);
    this.adsr[1].setAllTimes(0.001, 1.50, 0.0, 0.04);
    this.adsr[2].setAllTimes(0.001, 1.00, 0.0, 0.04);
    this.adsr[3].setAllTimes(0.001, 0.25, 0.0, 0.04);
    this.twozero.gain = 1.0;
  }
  setFrequency(frequency) {
    this.baseFrequency = frequency * 2.0;
    for (let i = 0; i < 4; i++) this.waves[i].setFrequency(this.baseFrequency * this.ratios[i]);
  }
  noteOn(frequency, amplitude) { this.setGains(amplitude, 99, 90, 99, 67); this.setFrequency(frequency); this.keyOn(); }
  tick() { this.run(); return this.out; }
  run() { this.algorithm5Tick(); }
}

export class Wurley extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.setRatio(0, 1.0); this.setRatio(1, 4.0); this.setRatio(2, -510.0); this.setRatio(3, -510.0);
    this.setGains(1.0, 99, 82, 92, 68);
    this.adsr[0].setAllTimes(0.001, 1.50, 0.0, 0.04);
    this.adsr[1].setAllTimes(0.001, 1.50, 0.0, 0.04);
    this.adsr[2].setAllTimes(0.001, 0.25, 0.0, 0.04);
    this.adsr[3].setAllTimes(0.001, 0.15, 0.0, 0.04);
    this.twozero.gain = 2.0;
    this.vibrato.setFrequency(8.0);
  }
  setFrequency(frequency) {
    this.baseFrequency = frequency;
    this.waves[0].setFrequency(this.baseFrequency * this.ratios[0]);
    this.waves[1].setFrequency(this.baseFrequency * this.ratios[1]);
    this.waves[2].setFrequency(this.ratios[2]);
    this.waves[3].setFrequency(this.ratios[3]);
  }
  noteOn(frequency, amplitude) { this.setGains(amplitude, 99, 82, 82, 68); this.setFrequency(frequency); this.keyOn(); }
  tick() { this.run(); return this.out; }
  run() { this.algorithm5Tick(); }
}

export class TubeBell extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.setRatio(0, 1.0 * 0.995); this.setRatio(1, 1.414 * 0.995); this.setRatio(2, 1.0 * 1.005); this.setRatio(3, 1.414 * 1.000);
    this.setGains(1.0, 94, 76, 99, 71);
    this.adsr[0].setAllTimes(0.005, 4.0, 0.0, 0.04);
    this.adsr[1].setAllTimes(0.005, 4.0, 0.0, 0.04);
    this.adsr[2].setAllTimes(0.001, 2.0, 0.0, 0.04);
    this.adsr[3].setAllTimes(0.004, 4.0, 0.0, 0.04);
    this.twozero.gain = 0.5;
    this.vibrato.setFrequency(2.0);
  }
  noteOn(frequency, amplitude) { this.setGains(amplitude, 94, 76, 99, 71); this.setFrequency(frequency); this.keyOn(); }
  tick() { this.run(); return this.out; }
  run() { this.algorithm5Tick(); }
}

export class BeeThree extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.setRatio(0, 0.999); this.setRatio(1, 1.997); this.setRatio(2, 3.006); this.setRatio(3, 6.009);
    this.setGains(1.0, 95, 95, 99, 95);
    this.adsr[0].setAllTimes(0.005, 0.003, 1.0, 0.01);
    this.adsr[1].setAllTimes(0.005, 0.003, 1.0, 0.01);
    this.adsr[2].setAllTimes(0.005, 0.003, 1.0, 0.01);
    this.adsr[3].setAllTimes(0.005, 0.001, 0.4, 0.03);
    this.twozero.gain = 0.1;
  }
  noteOn(frequency, amplitude) { this.setGains(amplitude, 95, 95, 99, 95); this.setFrequency(frequency); this.keyOn(); }
  tick() { this.run(); return this.out; }
  run() {
    const { opGains: g, adsr: a, waves: w } = this;
    let temp;
    if (this.modDepth > 0.0) {
      temp = 1.0 + (this.modDepth * (this.vibrato.run(), this.vibrato.out) * 0.1);
      for (let i = 0; i < 4; i++) { w[i].wanted = this.baseFrequency * temp * this.ratios[i]; w[i].retune(); }
    }
    w[3].phaseOffset = w[3].fileSize * this.twozero.last;
    temp = this.control1 * 2.0 * g[3] * (a[3].run(), a[3].out) * (w[3].run(), w[3].out);
    this.twozero.in = temp; this.twozero.run();
    temp += this.control2 * 2.0 * g[2] * (a[2].run(), a[2].out) * (w[2].run(), w[2].out);
    temp += g[1] * (a[1].run(), a[1].out) * (w[1].run(), w[1].out);
    temp += g[0] * (a[0].run(), a[0].out) * (w[0].run(), w[0].out);
    this.out = VOICE_OUT[0] = temp * 0.125;
  }
}

export class HevyMetl extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.setRatio(0, 1.0 * 1.000); this.setRatio(1, 4.0 * 0.999); this.setRatio(2, 3.0 * 1.001); this.setRatio(3, 0.5 * 1.002);
    this.setGains(1.0, 92, 76, 91, 68);
    this.adsr[0].setAllTimes(0.001, 0.001, 1.0, 0.01);
    this.adsr[1].setAllTimes(0.001, 0.010, 1.0, 0.50);
    this.adsr[2].setAllTimes(0.010, 0.005, 1.0, 0.20);
    this.adsr[3].setAllTimes(0.030, 0.010, 0.2, 0.20);
    this.twozero.gain = 2.0;
    this.vibrato.setFrequency(5.5);
    this.modDepth = 0.0;
  }
  noteOn(frequency, amplitude) { this.setGains(amplitude, 92, 76, 91, 68); this.setFrequency(frequency); this.keyOn(); }
  tick() { this.run(); return this.out; }
  run() {
    const { opGains: g, adsr: a, waves: w } = this;
    let temp = (this.vibrato.run(), this.vibrato.out) * this.modDepth * 0.2;
    for (let i = 0; i < 4; i++) { w[i].wanted = this.baseFrequency * (1.0 + temp) * this.ratios[i]; w[i].retune(); }
    temp = g[2] * (a[2].run(), a[2].out) * (w[2].run(), w[2].out);
    w[1].phaseOffset = w[1].fileSize * temp;
    w[3].phaseOffset = w[3].fileSize * this.twozero.last;
    temp = (1.0 - (this.control2 * 0.5)) * g[3] * (a[3].run(), a[3].out) * (w[3].run(), w[3].out);
    this.twozero.in = temp; this.twozero.run();
    temp += this.control2 * 0.5 * g[1] * (a[1].run(), a[1].out) * (w[1].run(), w[1].out);
    temp *= this.control1;
    w[0].phaseOffset = w[0].fileSize * temp;
    temp = g[0] * (a[0].run(), a[0].out) * (w[0].run(), w[0].out);
    this.out = VOICE_OUT[0] = temp * 0.5;
  }
}

export class PercFlut extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.setRatio(0, 1.50 * 1.000); this.setRatio(1, 3.00 * 0.995); this.setRatio(2, 2.99 * 1.005); this.setRatio(3, 6.00 * 0.997);
    this.setGains(1.0, 99, 71, 93, 85);
    this.adsr[0].setAllTimes(0.05, 0.05, FM_SUS[14], 0.05);
    this.adsr[1].setAllTimes(0.02, 0.50, FM_SUS[13], 0.5);
    this.adsr[2].setAllTimes(0.02, 0.30, FM_SUS[11], 0.05);
    this.adsr[3].setAllTimes(0.02, 0.05, FM_SUS[13], 0.01);
    this.twozero.gain = 0.0;
    this.modDepth = 0.005;
  }
  // exact: the carrier runs at 1.5 times the base, so the base is the note / 1.5 (PhysicalTuning); STK plays a fifth up
  setFrequency(frequency) { this.baseFrequency = this.exact ? frequency / 1.5 : frequency; }
  noteOn(frequency, amplitude) {
    this.opGains[0] = amplitude * FM_GAINS[99] * 0.5;
    this.opGains[1] = amplitude * FM_GAINS[71] * 0.5;
    this.opGains[2] = amplitude * FM_GAINS[93] * 0.5;
    this.opGains[3] = amplitude * FM_GAINS[85] * 0.5;
    this.setFrequency(frequency);
    this.keyOn();
  }
  tick() { this.run(); return this.out; }
  run() {
    const { opGains: g, adsr: a, waves: w } = this;
    let temp = (this.vibrato.run(), this.vibrato.out) * this.modDepth * 0.2;
    for (let i = 0; i < 4; i++) { w[i].wanted = this.baseFrequency * (1.0 + temp) * this.ratios[i]; w[i].retune(); }
    w[3].phaseOffset = w[3].fileSize * this.twozero.last;
    temp = g[3] * (a[3].run(), a[3].out) * (w[3].run(), w[3].out);
    this.twozero.in = temp; this.twozero.run();
    w[2].phaseOffset = w[2].fileSize * temp;
    temp = (1.0 - (this.control2 * 0.5)) * g[2] * (a[2].run(), a[2].out) * (w[2].run(), w[2].out);
    temp += this.control2 * 0.5 * g[1] * (a[1].run(), a[1].out) * (w[1].run(), w[1].out);
    temp *= this.control1;
    w[0].phaseOffset = w[0].fileSize * temp;
    temp = g[0] * (a[0].run(), a[0].out) * (w[0].run(), w[0].out);
    this.out = VOICE_OUT[0] = temp * 0.5;
  }
}

export class FmVoices extends Fm {
  constructor(sampleRate) {
    super(sampleRate);
    this.tilt = [1.0, 0.5, 0.2];
    this.mods = [1.0, 1.1, 1.1];
    this.currentVowel = 0;
    this.setRatio(0, 2.00); this.setRatio(1, 4.00); this.setRatio(2, 12.0); this.setRatio(3, 1.00);
    this.opGains[3] = FM_GAINS[80];
    this.adsr[0].setAllTimes(0.05, 0.05, FM_SUS[15], 0.05);
    this.adsr[1].setAllTimes(0.05, 0.05, FM_SUS[15], 0.05);
    this.adsr[2].setAllTimes(0.05, 0.05, FM_SUS[15], 0.05);
    this.adsr[3].setAllTimes(0.01, 0.01, FM_SUS[15], 0.5);
    this.twozero.gain = 0.0;
    this.modDepth = 0.005;
    this.baseFrequency = 110.0;
    this.setFrequency(110.0);
  }
  setFrequency(frequency) {
    let i, temp2;
    const v = this.currentVowel ?? 0;
    if (v < 32) { i = v; temp2 = 0.9; }
    else if (v < 64) { i = v - 32; temp2 = 1.0; }
    else if (v < 96) { i = v - 64; temp2 = 1.1; }
    else if (v < 128) { i = v - 96; temp2 = 1.2; }
    else return;
    this.baseFrequency = frequency;
    for (let p = 0; p < 3; p++) {
      const temp = (temp2 * formantFrequency(i, p) / this.baseFrequency) + 0.5;
      this.setRatio(p, Math.trunc(temp));
    }
    this.opGains[0] = 1.0;
    this.opGains[1] = 1.0;
    this.opGains[2] = 1.0;
  }
  noteOn(frequency, amplitude) {
    this.setFrequency(frequency);
    this.tilt[0] = amplitude;
    this.tilt[1] = amplitude * amplitude;
    this.tilt[2] = this.tilt[1] * amplitude;
    this.keyOn();
  }
  controlChange(number, value) {
    const v = value * ONE_OVER_128;
    if (number === 2) this.opGains[3] = FM_GAINS[Math.trunc(v * 99.9)];
    else if (number === 4) { this.currentVowel = Math.trunc(v * 127.0); this.setFrequency(this.baseFrequency); }
    else if (number === 11) this.setModulationSpeed(v * 12.0);
    else if (number === 1) this.setModulationDepth(v);
    else if (number === 128) { this.tilt[0] = v; this.tilt[1] = v * v; this.tilt[2] = this.tilt[1] * v; }
  }
  tick() { this.run(); return this.out; }
  run() {
    const { opGains: g, adsr: a, waves: w } = this;
    let temp = g[3] * (a[3].run(), a[3].out) * (w[3].run(), w[3].out);
    const temp2 = (this.vibrato.run(), this.vibrato.out) * this.modDepth * 0.1;
    for (let i = 0; i < 4; i++) { w[i].wanted = this.baseFrequency * (1.0 + temp2) * this.ratios[i]; w[i].retune(); }
    w[0].phaseOffset = w[0].fileSize * (temp * this.mods[0]);
    w[1].phaseOffset = w[1].fileSize * (temp * this.mods[1]);
    w[2].phaseOffset = w[2].fileSize * (temp * this.mods[2]);
    w[3].phaseOffset = w[3].fileSize * this.twozero.last;
    this.twozero.in = temp; this.twozero.run();
    temp = g[0] * this.tilt[0] * (a[0].run(), a[0].out) * (w[0].run(), w[0].out);
    temp += g[1] * this.tilt[1] * (a[1].run(), a[1].out) * (w[1].run(), w[1].out);
    temp += g[2] * this.tilt[2] * (a[2].run(), a[2].out) * (w[2].run(), w[2].out);
    this.out = VOICE_OUT[0] = temp * 0.33;
  }
}

/** The FM models by the word of the model option, and the FM controls of the block (the same as PhysicalModels.Group2.cs Fm). */
export const FM_MODELS = { rhodey: Rhodey, wurley: Wurley, tubebell: TubeBell, beethree: BeeThree, hevymetl: HevyMetl, percflut: PercFlut, fmvoices: FmVoices };
