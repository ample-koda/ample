// Twin of src/Ample.Audio/Stk/StkClarinet.cs, StkStifKarp.cs and StkShakers.cs and of the pilot's part of PhysicalModels (PhysicalRenderer.cs): the
// clarinet, the plucked stiff string and the shakers of STK, step for step as the C# port. @ample:physical
// Ported from the Synthesis ToolKit in C++ (STK) by Perry R. Cook and Gary P. Scavone (MIT-style licence, see stk-core.mjs and THIRD-PARTY-NOTICES.md).
import {
  M, TWO_PI, ONE_OVER_128, RAND_MAX, DelayL, DelayA, OneZero, Envelope, SineWave, BiQuad, frequencyOf, numberOf, percentOf, phaseDelay, exactOf, VOICE_OUT,
} from './stk-core.mjs';

export class Clarinet {
  constructor(rate, random, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.delayLine = new DelayL(); this.filter = new OneZero(); this.envelope = new Envelope(); this.vibrato = new SineWave(rate);
    this.delayLine.setMaximumDelay(Math.trunc(0.5 * rate / lowest) + 1);
    this.reedOffset = 0.7; this.reedSlope = -0.3;
    this.vibrato.setFrequency(5.735);
    this.outputGain = 1.0; this.noiseGain = 0.2; this.vibratoGain = 0.1;
    this.setFrequency(220.0);
    this.delayLine.clear();
    this.filter.in = 0.0; this.filter.run();
  }
  setFrequency(f) { this.delayLine.setDelay((this.sampleRate / f * 0.5) - this.filter.phaseDelay(f, this.sampleRate) - 1.0); }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(amplitude); }
  stopBlowing(rate) { if (rate < 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(0.0); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(0.55 + (amplitude * 0.30), amplitude * 0.005); this.outputGain = amplitude + 0.001; }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.01); }
  controlChange(number, value) {
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.reedSlope = -0.44 + (0.26 * n); break;
      case 4: this.noiseGain = n * 0.4; break;
      case 11: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.5; break;
      case 128: this.envelope.setValue(n); break;
    }
  }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  setPressure(v) { this.envelope.setValue(v); }
  tick() { this.run(); return this.out; }
  run() {
    let breath = (this.envelope.run(), this.envelope.out);
    breath += breath * this.noiseGain * (this.random.noiseRun(), this.random.out);
    breath += breath * this.vibratoGain * (this.vibrato.run(), this.vibrato.out);
    let pressureDiff = -0.95 * (this.filter.in = this.delayLine.last, this.filter.run(), this.filter.out);
    pressureDiff -= breath;
    let reed = this.reedOffset + (this.reedSlope * pressureDiff);
    if (reed > 1.0) reed = 1.0;
    if (reed < -1.0) reed = -1.0;
    this.out = VOICE_OUT[0] = (this.delayLine.in = breath + (pressureDiff * reed), this.delayLine.run(), this.delayLine.out) * this.outputGain;
  }
}

export class StifKarp {
  constructor(rate, random, lowest = 10.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.delayLine = new DelayA(); this.combDelay = new DelayL(); this.filter = new OneZero();
    this.biquads = [new BiQuad(), new BiQuad(), new BiQuad(), new BiQuad()];
    const n = Math.trunc(rate / lowest);
    this.delayLine.setMaximumDelay(n + 1);
    this.combDelay.setMaximumDelay(n + 1);
    this.lastFrequency = 0; this.lastLength = 0;
    this.pluckAmplitude = 0.3; this.pickupPosition = 0.4; this.stretching = 0.9999; this.baseLoopGain = 0.995; this.loopGain = 0.999;
    this.delayLine.clear(); this.combDelay.clear(); this.filter.clear();
    this.setFrequency(220.0);
  }
  setFrequency(f) {
    this.lastFrequency = f;
    this.lastLength = this.sampleRate / this.lastFrequency;
    this.delayLine.setDelay(this.lastLength - 0.5);
    this.loopGain = this.baseLoopGain + (f * 0.000005);
    if (this.loopGain >= 1.0) this.loopGain = 0.99999;
    this.setStretch(this.stretching);
    this.combDelay.setDelay(0.5 * this.pickupPosition * this.lastLength);
  }
  // exact: the loop is read one sample late, and the loss filter and the four stiffness allpasses delay the note (PhysicalTuning)
  exactDelay() {
    let delay = this.lastLength - 1.0 - this.filter.phaseDelay(this.lastFrequency, this.sampleRate);
    for (const q of this.biquads) delay -= phaseDelay([q.b0, q.b1, q.b2], [1.0, q.a1, q.a2], 1.0, this.lastFrequency, this.sampleRate);
    this.delayLine.setDelay(delay);
  }
  setStretch(stretch) {
    this.stretching = stretch;
    let freq = this.lastFrequency * 2.0;
    const dFreq = ((0.5 * this.sampleRate) - freq) * 0.25;
    let temp = 0.5 + (stretch * 0.5);
    if (temp > 0.99999) temp = 0.99999;
    for (let i = 0; i < 4; i++) {
      let c = temp * temp;
      this.biquads[i].a2 = c; this.biquads[i].b0 = c; this.biquads[i].b2 = 1.0;
      c = -2.0 * temp * M.cos(TWO_PI * freq / this.sampleRate);
      this.biquads[i].a1 = c; this.biquads[i].b1 = c;
      freq += dFreq;
    }
    if (this.exact) this.exactDelay();
  }
  setPickupPosition(p) { if (p < 0.0 || p > 1.0) return; this.pickupPosition = p; this.combDelay.setDelay(0.5 * this.pickupPosition * this.lastLength); }
  setBaseLoopGain(g) { this.baseLoopGain = g; this.loopGain = this.baseLoopGain + (this.lastFrequency * 0.000005); if (this.loopGain > 0.99999) this.loopGain = 0.99999; }
  pluck(amplitude) {
    if (amplitude < 0.0 || amplitude > 1.0) return;
    this.pluckAmplitude = amplitude;
    for (let i = 0; i < this.lastLength; i++) {
      this.random.noiseRun();
      this.delayLine.in = (this.delayLine.last * 0.6) + (0.4 * this.random.out * this.pluckAmplitude); this.delayLine.run();
    }
  }
  noteOn(f, amplitude) { this.setFrequency(f); this.pluck(amplitude); }
  noteOff(amplitude) { if (amplitude < 0.0 || amplitude > 1.0) return; this.loopGain = (1.0 - amplitude) * 0.5; }
  controlChange(number, value) {
    const n = value * ONE_OVER_128;
    switch (number) {
      case 4: this.setPickupPosition(n); break;
      case 11: this.setBaseLoopGain(0.97 + (n * 0.03)); break;
      case 1: this.setStretch(0.9 + (0.1 * (1.0 - n))); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let temp = this.delayLine.last * this.loopGain;
    for (let i = 0; i < 4; i++) temp = (this.biquads[i].in = temp, this.biquads[i].run(), this.biquads[i].out);
    temp = (this.filter.in = temp, this.filter.run(), this.filter.out);
    const y = (this.delayLine.in = temp, this.delayLine.run(), this.delayLine.out);
    this.out = VOICE_OUT[0] = y - (this.combDelay.in = y, this.combDelay.run(), this.combDelay.out);
  }
}

const MAX_RES = 7, MIN_ENERGY = 0.001, WATER_SWEEP = 1.0001, MAX_SHAKE = 1.0;
const spec = (soundDecay, systemDecay, gain, objects, decayScale, varyFactor, eq, freqs, radii, gains, vary) =>
  ({ soundDecay, systemDecay, gain, objects, decayScale, varyFactor, eq, freqs, radii, gains, vary });
const all = (n, v) => new Array(n).fill(v);
const LOW_CUT = [1.0, -1.0, 0.0], BAND = [1.0, 0.0, -1.0];
const MUG = spec(0.97, 0.9995, 0.8, 3, 0.95, 0, BAND, [2123, 4518, 8856, 10753], [0.997, 0.997, 0.997, 0.997], [1.0, 0.8, 0.6, 0.4], all(4, false));
const coin = (f, r, g) => ({ ...MUG, freqs: [...MUG.freqs, ...f], radii: [...MUG.radii, ...r], gains: [...MUG.gains, ...g], vary: all(7, false) });
const SPECS = [
  spec(0.95, 0.999, 4.0, 25, 0.97, 0, LOW_CUT, [3200], [0.96], [1.0], all(1, false)),
  spec(0.96, 0.997, 8.0, 512, 0.97, 0, LOW_CUT, [3000], [0.7], [1.0], all(1, false)),
  spec(0.96, 0.999, 4.0, 64, 0.94, 0, BAND, [5500], [0.6], [1.0], all(1, false)),
  spec(0.95, 0.9985, 1.0, 32, 0.95, 0.05, BAND, [2300, 5600, 8100], [0.96, 0.99, 0.99], [0.1, 0.8, 1.0], [false, true, true]),
  spec(0.97, 0.9994, 1.0, 32, 0.9, 0.03, BAND, [2500, 5300, 6500, 8300, 9800], [0.99, 0.99, 0.99, 0.99, 0.99], [1.0, 1.0, 1.0, 0.5, 0.3], all(5, true)),
  spec(0.9, 0.9999, 0.4, 1.2, 0.7, 0.2, [1.0, 0.0, 0.0], [2800, 0.8 * 2800.0, 1.2 * 2800.0], [0.995, 0.995, 0.995], [1.0, 1.0, 1.0], all(3, true)),
  spec(0.999, 0.999, 0.5, 128, 0.97, 0, BAND, [4500], [0.6], [1.0], all(1, false)),
  spec(0.97, 0.999, 0.5, 48, 0.95, 0, BAND, [370, 1025, 1424, 2149, 3596], [0.99, 0.992, 0.992, 0.992, 0.992], [1.0, 1.8, 1.8, 1.8, 1.8], all(5, false)),
  spec(0.96, 0.998, 6.0, 2, 0.96, 0, BAND, [5500], [0.6], [1.0], all(1, false)),
  spec(0.95, 0.99806, 4.0, 7, 0.96, 0, LOW_CUT, [800], [0.95], [1.0], all(1, false)),
  spec(0.98, 0.9965, 4.0, 23, 0.95, 0.11, BAND, [6460], [0.932], [1.0], all(1, true)),
  spec(0.98, 0.99586, 4.0, 1600, 0.95, 0.18, BAND, [9000], [0.843], [1.0], all(1, true)),
  MUG,
  coin([11000, 5200, 3835], [0.999, 0.999, 0.999], [1.0, 0.8, 0.5]),
  coin([5583, 9255, 9805], [0.9992, 0.9992, 0.9992], [1.0, 0.8, 0.5]),
  coin([4450, 4974, 9945], [0.9993, 0.9993, 0.9993], [1.0, 0.8, 0.5]),
  coin([1708, 8863, 9045], [0.9995, 0.9995, 0.9995], [1.0, 0.8, 0.5]),
  coin([5583, 11010, 1917], [0.9995, 0.9995, 0.9995], [0.7, 0.4, 0.3]),
  coin([7250, 8150, 10060], [0.9996, 0.9996, 0.9996], [1.0, 1.2, 0.7]),
  spec(0.95, 0, 0.4, 128, 0, 0, BAND, [2500, 4000], [0.97, 0.97], [1.0, 1.0], all(2, false)),
  spec(0.95, 0, 0.4, 128, 0, 0, BAND, [3200, 8000], [0.99, 0.992], [1.0, 1.0], all(2, false)),
  spec(0.95, 0.996, 1.0, 10, 0.8, 0, [-1.0, 0.0, 1.0], [450, 600, 750], [0.9985, 0.9985, 0.9985], [1.0, 1.0, 1.0], all(3, false)),
  spec(0.95, 0.9999, 0.5, 1.2, 0.7, 0, BAND, [1046.6, 1174.8, 1397.0, 1568, 1760, 2093.3, 2350], all(7, 0.996), all(7, 1.0), all(7, false)),
];

/** The instruments of the shakers model, in the order of STK's types (PhysicalModels.ShakerInstruments). */
export const SHAKER_INSTRUMENTS = ['maracas', 'cabasa', 'sekere', 'tambourine', 'sleigh-bells', 'bamboo', 'sandpaper', 'coke-can', 'sticks', 'crunch',
  'big-rocks', 'little-rocks', 'mug', 'penny', 'nickel', 'dime', 'quarter', 'franc', 'peso', 'guiro', 'wrench', 'water', 'angklung'];
export const shakerType = (text) => Math.max(0, SHAKER_INSTRUMENTS.indexOf(text('instrument')));
export const typeNote = (type) => 64 + type;

const resonance = () => ({ gain: 0, a1: 0, a2: 0, y1: 0, y2: 0 });
export class Shakers {
  constructor(rate, random, type = 0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.filters = Array.from({ length: MAX_RES }, resonance);
    this.baseFrequencies = new Float64Array(MAX_RES); this.baseRadii = new Float64Array(MAX_RES);
    this.doVary = new Array(MAX_RES).fill(false); this.tempFrequencies = new Float64Array(MAX_RES);
    Object.assign(this, { nResonances: 0, shakeEnergy: 0, soundDecay: 0, systemDecay: 0, nObjects: 0, sndLevel: 0, baseGain: 0, currentGain: 0, baseDecay: 0,
      baseObjects: 0, decayScale: 0, ratchetCount: 0, ratchetDelta: 0, baseRatchetDelta: 0, varyFactor: 0, lastRatchetValue: 0, eqB0: 0, eqB1: 0, eqB2: 0,
      eqX1: 0, eqX2: 0, last: 0 });
    this.type = -1;
    this.setType(type);
  }
  noteOn(f, amplitude) {
    const note = Math.trunc((12 * M.log(f / 220.0) / M.log(2.0)) + 57.01) % 32;
    if (this.type !== note) this.setType(note);
    this.shakeEnergy += amplitude * MAX_SHAKE * 0.1;
    if (this.shakeEnergy > MAX_SHAKE) this.shakeEnergy = MAX_SHAKE;
    if (this.type === 19 || this.type === 20) this.ratchetCount += 1;
  }
  noteOff() { this.shakeEnergy = 0.0; if (this.type === 19 || this.type === 20) this.ratchetCount = 0; }
  controlChange(number, value) {
    const n = value * ONE_OVER_128;
    if (number === 2 || number === 128) {
      if (this.type === 19 || this.type === 20) {
        if (this.lastRatchetValue < 0.0) this.ratchetCount++;
        else this.ratchetCount = Math.trunc(Math.abs(value - this.lastRatchetValue));
        this.ratchetDelta = this.baseRatchetDelta * this.ratchetCount;
        this.lastRatchetValue = Math.trunc(value);
      } else {
        this.shakeEnergy += n * MAX_SHAKE * 0.1;
        if (this.shakeEnergy > MAX_SHAKE) this.shakeEnergy = MAX_SHAKE;
      }
    } else if (number === 11) {
      this.systemDecay = this.baseDecay + (2.0 * (n - 0.5) * this.decayScale * (1.0 - this.baseDecay));
    } else if (number === 4) {
      this.setObjects((2.0 * n * this.baseObjects) + 1.1);
    } else if (number === 1) {
      for (let i = 0; i < this.nResonances; i++) this.setResonance(this.filters[i], this.baseFrequencies[i] * M.pow(4.0, n - 0.5), this.baseRadii[i]);
    } else if (number === 1071) {
      this.setType(Math.trunc(value + 0.5) >>> 0);
    }
  }
  setObjects(objects) { this.nObjects = objects; this.currentGain = M.log(this.nObjects) * this.baseGain / this.nObjects; }
  tick() { this.run(); return this.out; }
  run() {
    let iTube = 0, input = 0.0;
    if (this.type === 19 || this.type === 20) {
      if (this.ratchetCount <= 0) { this.out = VOICE_OUT[0] = this.last = 0.0; return; }
      this.shakeEnergy -= this.ratchetDelta + (0.002 * this.shakeEnergy);
      if (this.shakeEnergy < 0.0) { this.shakeEnergy = 1.0; this.ratchetCount--; }
      if (this.randomFloat(1024) < this.nObjects) this.sndLevel += this.shakeEnergy * this.shakeEnergy;
      input = this.sndLevel * this.noise() * this.shakeEnergy;
    } else {
      if (this.shakeEnergy < MIN_ENERGY) { this.out = VOICE_OUT[0] = this.last = 0.0; return; }
      this.shakeEnergy *= this.systemDecay;
      if (this.type === 21) {
        this.waterDrop();
        input = this.sndLevel;
      } else if (this.randomFloat(1024.0) < this.nObjects) {
        this.sndLevel += this.shakeEnergy;
        input = this.sndLevel;
        for (let i = 0; i < this.nResonances; i++) {
          if (this.doVary[i]) {
            const r = this.baseFrequencies[i] * (1.0 + (this.varyFactor * this.noise()));
            this.filters[i].a1 = -2.0 * this.baseRadii[i] * M.cos(TWO_PI * r / this.sampleRate);
          }
        }
        if (this.type === 22) iTube = this.randomInt(7);
      }
    }
    this.sndLevel *= this.soundDecay;
    let y = 0.0;
    for (let i = 0; i < this.nResonances; i++) {
      const f = this.filters[i];
      let r = (this.type !== 22 || i === iTube ? input : 0.0) * f.gain * this.currentGain;
      r -= (f.a1 * f.y1) + (f.a2 * f.y2);
      f.y2 = f.y1; f.y1 = r;
      y += r;
    }
    const eq = (this.eqB0 * y) + (this.eqB1 * this.eqX1) + (this.eqB2 * this.eqX2);
    this.eqX2 = this.eqX1; this.eqX1 = y;
    this.out = VOICE_OUT[0] = this.last = eq;
  }
  setResonance(f, frequency, radius) { f.a1 = -2.0 * radius * M.cos(TWO_PI * frequency / this.sampleRate); f.a2 = radius * radius; }
  // (int)((float)max * rand() / (RAND_MAX + 1.0)): the product is a float in the source
  randomInt(max) { const p = Math.fround(Math.fround(max) * Math.fround(this.random.next())); return Math.trunc(p / (RAND_MAX + 1.0)); }
  randomFloat(max) { return max * this.random.next() / (RAND_MAX + 1.0); }
  noise() { return (2.0 * this.random.next() / (RAND_MAX + 1.0)) - 1.0; }
  waterDrop() {
    const f = this.filters;
    if (this.randomInt(32767) < this.nObjects) {
      this.sndLevel = this.shakeEnergy;
      const j = this.randomInt(3) >>> 0;
      if (j === 0 && f[0].gain === 0.0) { this.tempFrequencies[0] = this.baseFrequencies[1] * (0.75 + (0.25 * this.noise())); f[0].gain = Math.abs(this.noise()); }
      else if (j === 1 && f[1].gain === 0.0) { this.tempFrequencies[1] = this.baseFrequencies[1] * (1.0 + (0.25 * this.noise())); f[1].gain = Math.abs(this.noise()); }
      else if (f[2].gain === 0.0) { this.tempFrequencies[2] = this.baseFrequencies[1] * (1.25 + (0.25 * this.noise())); f[2].gain = Math.abs(this.noise()); }
    }
    for (let i = 0; i < 3; i++) {
      f[i].gain *= this.baseRadii[i];
      if (f[i].gain > 0.001) {
        this.tempFrequencies[i] *= WATER_SWEEP;
        f[i].a1 = -2.0 * this.baseRadii[i] * M.cos(TWO_PI * this.tempFrequencies[i] / this.sampleRate);
      } else {
        f[i].gain = 0.0;
      }
    }
  }
  setType(type) {
    if (this.type === type) return;
    this.varyFactor = 0.0;
    this.type = type;
    if (type < 0 || type > 22 || type === 0) this.type = 0;
    const s = SPECS[this.type];
    this.nResonances = s.freqs.length;
    for (let i = this.nResonances; i < MAX_RES; i++) this.filters[i] = resonance();
    this.baseObjects = s.objects;
    for (let i = 0; i < this.nResonances; i++) {
      this.baseRadii[i] = s.radii[i]; this.baseFrequencies[i] = s.freqs[i]; this.filters[i].gain = s.gains[i]; this.doVary[i] = s.vary[i];
      if (this.type === 21) this.tempFrequencies[i] = s.freqs[i];
    }
    if (this.type === 19 || this.type === 20) {
      this.ratchetCount = 0;
      this.baseRatchetDelta = this.type === 19 ? 0.0001 : 0.00015;
      this.ratchetDelta = this.baseRatchetDelta;
      this.lastRatchetValue = -1;
    } else {
      this.baseDecay = s.systemDecay; this.decayScale = s.decayScale; this.varyFactor = s.varyFactor;
    }
    this.baseGain = s.gain;
    this.soundDecay = s.soundDecay;
    [this.eqB0, this.eqB1, this.eqB2] = s.eq;
    this.shakeEnergy = 0.0;
    this.sndLevel = 0.0;
    this.nObjects = this.baseObjects;
    this.systemDecay = this.baseDecay;
    this.currentGain = M.log(this.nObjects) * this.baseGain / this.nObjects;
    for (let i = 0; i < this.nResonances; i++) this.setResonance(this.filters[i], this.baseFrequencies[i], this.baseRadii[i]);
  }
}

Clarinet.prototype.breath = true;   // IStkBreath of the C#

const P = (text, name, percent, max = 1.0) => percentOf(text, name, percent, max);

/** The pilot's models, as PhysicalModels.Make adds them. */
export function addPilot(models) {
  models.clarinet = {
    make(text, rate, random) {
      const c = new Clarinet(rate, random);
      c.controlChange(2, P(text, 'reed', 54) * 128);
      c.controlChange(4, P(text, 'noise', 50) * 128);
      c.controlChange(1, P(text, 'vibrato', 20) * 128);
      c.setVibratoFrequency(Math.min(20, Math.max(0, numberOf(text('vibrato-rate'), 5.735))));
      return c;
    },
  };
  models.stifkarp = {
    make(text, rate, random) {
      const s = new StifKarp(rate, random);
      s.exact = exactOf(text);
      s.controlChange(4, P(text, 'pickup', 40) * 128);
      s.controlChange(11, P(text, 'sustain', 83.3) * 128);
      s.controlChange(1, P(text, 'stiffness', 0) * 128);
      return s;
    },
  };
  models.shakers = {
    make(text, rate, random) {
      const s = new Shakers(rate, random, shakerType(text));
      s.controlChange(11, P(text, 'decay', 50) * 128);
      s.controlChange(1, P(text, 'tune', 50) * 128);
      const objects = text('objects');
      if (objects !== '' && objects !== 'auto') s.setObjects(Math.min(2000, Math.max(1, numberOf(objects, 25))));
      return s;
    },
    frequency: (text) => frequencyOf(typeNote(shakerType(text))),
    velocityScale: (text) => P(text, 'energy', 100, 10.0),
  };
}
