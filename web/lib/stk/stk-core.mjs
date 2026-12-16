// Twin of src/Ample.Audio/Stk/StkCore.cs, StkVoicer.cs and the helper classes of StkWinds.cs: the Synthesis ToolKit (STK) in the browser, step for step as
// the C# port, so the live preview of the physical block gives the build's samples. Sine, cosine, log, pow, exp and tanh come from engine-math.mjs (the
// same bits on every machine); atan2 is made of + - * / and the square root, as in the C#. @ample:physical
//
// Ported from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35; a modification, see THIRD-PARTY-NOTICES.md.
// The Synthesis ToolKit in C++ (STK), Copyright (c) 1995-2023 Perry R. Cook and Gary P. Scavone. Permission is hereby granted, free of charge, to any
// person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including
// without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to
// whom the Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software. Any person wishing to distribute modifications to the Software is asked to send the modifications to
// the original developer so that they can be incorporated into the canonical version. This is, however, not a binding provision of this license.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
// FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
// WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
import { sin as eSin, cos as eCos, log as eLog, pow as ePow, exp as eExp, tanh, REGISTER, expCore, sinCosCore, tanhCore, powCore } from '../engine-math.mjs';

// the cores of engine-math for the sample path (#2744): a number in REGISTER, the result in REGISTER[0] (sinCosCore: sine in [0], cosine in [1])
export { REGISTER, expCore, sinCosCore, tanhCore, powCore };

export const PI = 3.14159265358979, TWO_PI = 2 * PI, ONE_OVER_128 = 0.0078125, RAND_MAX = 32767;

// atan of 0..1: two halvings of the angle and the series up to t^23
function atanSmall(t) {
  for (let i = 0; i < 2; i++) t /= 1 + Math.sqrt(1 + (t * t));
  const t2 = t * t;
  let sum = 0;
  for (let k = 23; k >= 1; k -= 2) sum = (1.0 / k) - (t2 * sum);
  return 4 * t * sum;
}

/** EngineMath.Tanh (one function, in engine-math.mjs). */
export { tanh };

/** M.atan2(REGISTER[0], REGISTER[1]) into REGISTER[0], with no number boxed (the sample path, #2744). */
export function atan2Core() {
  const y = REGISTER[0], x = REGISTER[1];
  if (x === 0 && y === 0) { REGISTER[0] = 0; return; }
  const ay = Math.abs(y), ax = Math.abs(x), swap = ay > ax;
  let t = swap ? ax / ay : ay / ax;   // atanSmall(t)
  for (let i = 0; i < 2; i++) t /= 1 + Math.sqrt(1 + (t * t));
  const t2 = t * t;
  let sum = 0;
  for (let k = 23; k >= 1; k -= 2) sum = (1.0 / k) - (t2 * sum);
  let a = 4 * t * sum;
  if (swap) a = (Math.PI / 2) - a;
  if (x < 0) a = Math.PI - a;
  REGISTER[0] = y < 0 ? -a : a;
}

/**
 * Each instrument's run() also leaves its sample here, and the Voicer sums it from here: the Voicer's loop meets every instrument class, and V8 boxes a
 * double field read from that many shapes, so one shared slot keeps the sample path free of garbage (#2744).
 */
export const VOICE_OUT = new Float64Array(1);

export const M = {
  sin: eSin, cos: eCos, log: eLog, pow: ePow, exp: eExp, tanh,
  atan2(y, x) {
    if (x === 0 && y === 0) return 0;
    const ay = Math.abs(y), ax = Math.abs(x), swap = ay > ax;
    let a = atanSmall(swap ? ax / ay : ay / ax);
    if (swap) a = (Math.PI / 2) - a;
    if (x < 0) a = Math.PI - a;
    return y < 0 ? -a : a;
  },
};

/** The C library rand() of Windows: state x 214013 + 2531011, bits 16..30. */
export class StkRandom {
  constructor(seed) { this.state = seed >>> 0; this.out = 0; }
  next() { this.state = (Math.imul(this.state, 214013) + 2531011) >>> 0; return (this.state >>> 16) & 0x7fff; }
  noise() { this.noiseRun(); return this.out; }
  noiseRun() { this.out = (2.0 * this.next() / (RAND_MAX + 1.0)) - 1.0; }
}

export class Envelope {
  constructor() { this.value = 0; this.target = 0; this.rate = 0.001; this.state = 0; this.out = 0; }
  setTarget(t) { this.target = t; if (this.value !== this.target) this.state = 1; }
  setValue(v) { this.state = 0; this.target = v; this.value = v; }
  tick() { this.run(); return this.out; }
  run() {
    if (this.state !== 0) {
      if (this.target > this.value) { this.value += this.rate; if (this.value >= this.target) { this.value = this.target; this.state = 0; } }
      else { this.value -= this.rate; if (this.value <= this.target) { this.value = this.target; this.state = 0; } }
    }
    this.out = this.value;
  }
}

const SINE_SIZE = 2048;
const SINE = (() => { const t = new Float64Array(SINE_SIZE + 1), step = 1.0 / SINE_SIZE; for (let i = 0; i <= SINE_SIZE; i++) t[i] = eSin(TWO_PI * i * step); return t; })();
export class SineWave {
  constructor(rate) { this.sampleRate = rate; this.time = 0.0; this.rate = 1.0; this.out = 0; this.wanted = 0; }
  setFrequency(f) { this.wanted = f; this.retune(); }
  retune() { this.rate = SINE_SIZE * this.wanted / this.sampleRate; }   // setFrequency(f) with f in this.wanted (no number argument, #2744)
  tick() { this.run(); return this.out; }
  run() {
    while (this.time < 0.0) this.time += SINE_SIZE;
    while (this.time >= SINE_SIZE) this.time -= SINE_SIZE;
    const index = Math.trunc(this.time), alpha = this.time - index;
    let tmp = SINE[index];
    tmp += alpha * (SINE[index + 1] - tmp);
    this.time += this.rate;
    this.out = tmp;
  }
}

export class OneZero {
  constructor(zero = -1.0) { this.b0 = 0; this.b1 = 0; this.x1 = 0; this.in = 0; this.out = 0; this.setZero(zero); }
  setZero(zero) { this.b0 = zero > 0.0 ? 1.0 / (1.0 + zero) : 1.0 / (1.0 - zero); this.b1 = -zero * this.b0; }
  clear() { this.x1 = 0; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const input = this.in, y = (this.b1 * this.x1) + (this.b0 * input); this.x1 = input; this.out = y; }
  phaseDelay(frequency, sampleRate) {
    const omegaT = 2 * PI * frequency / sampleRate;
    let real = 0.0, imag = 0.0;
    real += this.b0 * eCos(0 * omegaT);
    imag -= this.b0 * eSin(0 * omegaT);
    real += this.b1 * eCos(1 * omegaT);
    imag -= this.b1 * eSin(1 * omegaT);
    let phase = M.atan2(imag, real);
    phase -= M.atan2(0.0, 0.0);
    phase = -phase % (2 * PI);
    return phase / omegaT;
  }
}

export class OnePole {
  constructor() { this.b0 = 0; this.a1 = 0; this.y1 = 0; this.in = 0; this.out = 0; }
  setCoefficients(b0, a1) { this.b0 = b0; this.a1 = a1; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const y = (this.b0 * this.in) - (this.a1 * this.y1); this.y1 = y; this.out = y; }
}

export class BiQuad {
  constructor() { this.x1 = 0; this.x2 = 0; this.y1 = 0; this.y2 = 0; this.b0 = 1.0; this.b1 = 0; this.b2 = 0; this.a1 = 0; this.a2 = 0; this.in = 0;
    this.out = 0;
  }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() {
    const input = this.in;
    let y = (this.b0 * input) + (this.b1 * this.x1) + (this.b2 * this.x2);
    y -= (this.a2 * this.y2) + (this.a1 * this.y1);
    this.x2 = this.x1; this.x1 = input; this.y2 = this.y1; this.y1 = y;
    this.out = y;
  }
}

const grow = (a, delay) => { if (delay < a.length) return a; const b = new Float64Array(delay + 1); b.set(a); return b; };

export class Delay {
  constructor(delay = 0, maxDelay = 4095) {
    this.inputs = new Float64Array(maxDelay + 1); this.inPoint = 0; this.outPoint = 0; this.last = 0; this.in = 0; this.out = 0; this.wanted = 0;
    this.setDelay(delay);
  }
  setMaximumDelay(d) { this.inputs = grow(this.inputs, d); }
  setDelay(d) { this.wanted = d; this.retune(); }
  retune() {   // setDelay(d) with d in this.wanted: the sample path calls it with no number argument (#2744)
    const d = this.wanted;
    this.outPoint = this.inPoint >= d ? this.inPoint - d : this.inputs.length + this.inPoint - d;
  }
  nextOut() { return this.inputs[this.outPoint]; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() {
    this.inputs[this.inPoint++] = this.in;
    if (this.inPoint === this.inputs.length) this.inPoint = 0;
    this.last = this.inputs[this.outPoint++];
    if (this.outPoint === this.inputs.length) this.outPoint = 0;
    this.out = this.last;
  }
}

export class DelayL {
  constructor(delay = 0.0, maxDelay = 4095) {
    this.inputs = new Float64Array(maxDelay + 1); this.inPoint = 0; this.outPoint = 0; this.alpha = 0; this.omAlpha = 0; this.nextOutput = 0; this.doNextOut = true; this.last = 0;
    this.in = 0; this.out = 0; this.wanted = 0;
    this.setDelay(delay);
  }
  setMaximumDelay(d) { this.inputs = grow(this.inputs, d); }
  clear() { this.inputs.fill(0); this.last = 0; }
  setDelay(delay) { this.wanted = delay; this.retune(); }
  retune() {   // setDelay(d) with d in this.wanted: the sample path calls it with no number argument (#2744)
    const delay = this.wanted;
    let outPointer = this.inPoint - delay;
    while (outPointer < 0) outPointer += this.inputs.length;
    this.outPoint = Math.trunc(outPointer);
    this.alpha = outPointer - this.outPoint;
    this.omAlpha = 1.0 - this.alpha;
    if (this.outPoint === this.inputs.length) this.outPoint = 0;
    this.doNextOut = true;
  }
  nextOut() { this.peek(); return this.nextOutput; }
  peek() {   // the output is this.nextOutput
    if (this.doNextOut) {
      this.nextOutput = this.inputs[this.outPoint] * this.omAlpha;
      this.nextOutput += this.outPoint + 1 < this.inputs.length ? this.inputs[this.outPoint + 1] * this.alpha : this.inputs[0] * this.alpha;
      this.doNextOut = false;
    }
  }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() {
    this.inputs[this.inPoint++] = this.in;
    if (this.inPoint === this.inputs.length) this.inPoint = 0;
    this.peek();
    this.last = this.nextOutput;
    this.doNextOut = true;
    if (++this.outPoint === this.inputs.length) this.outPoint = 0;
    this.out = this.last;
  }
}

export class DelayA {
  constructor(delay = 0.5, maxDelay = 4095) {
    this.inputs = new Float64Array(maxDelay + 1); this.inPoint = 0; this.outPoint = 0; this.alpha = 0; this.coeff = 0; this.apInput = 0; this.nextOutput = 0;
    this.doNextOut = true; this.last = 0; this.in = 0; this.out = 0; this.wanted = 0;
    this.setDelay(delay);
  }
  setMaximumDelay(d) { this.inputs = grow(this.inputs, d); }
  clear() { this.inputs.fill(0); this.last = 0; this.apInput = 0; }
  setDelay(delay) { this.wanted = delay; this.retune(); }
  retune() {   // setDelay(d) with d in this.wanted: the sample path calls it with no number argument (#2744)
    const delay = this.wanted;
    const length = this.inputs.length;
    let outPointer = this.inPoint - delay + 1.0;
    while (outPointer < 0) outPointer += length;
    this.outPoint = Math.trunc(outPointer);
    if (this.outPoint === length) this.outPoint = 0;
    this.alpha = 1.0 + this.outPoint - outPointer;
    if (this.alpha < 0.5) { this.outPoint += 1; if (this.outPoint >= length) this.outPoint -= length; this.alpha += 1.0; }
    this.coeff = (1.0 - this.alpha) / (1.0 + this.alpha);
  }
  nextOut() { this.peek(); return this.nextOutput; }
  peek() {   // the output is this.nextOutput
    if (this.doNextOut) {
      this.nextOutput = -this.coeff * this.last;
      this.nextOutput += this.apInput + (this.coeff * this.inputs[this.outPoint]);
      this.doNextOut = false;
    }
  }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() {
    this.inputs[this.inPoint++] = this.in;
    if (this.inPoint === this.inputs.length) this.inPoint = 0;
    this.peek();
    this.last = this.nextOutput;
    this.doNextOut = true;
    this.apInput = this.inputs[this.outPoint++];
    if (this.outPoint === this.inputs.length) this.outPoint = 0;
    this.out = this.last;
  }
}

const ATTACK = 0, DECAY = 1, SUSTAIN = 2, RELEASE = 3, IDLE = 4;
export class Adsr {
  constructor(rate) {
    this.sampleRate = rate; this.state = IDLE; this.value = 0; this.target = 0;
    this.attackRate = 0.001; this.decayRate = 0.001; this.releaseRate = 0.005; this.releaseTime = -1.0; this.sustainLevel = 0.5; this.out = 0;
  }
  keyOn() { if (this.target <= 0.0) this.target = 1.0; this.state = ATTACK; }
  keyOff() { this.target = 0.0; this.state = RELEASE; if (this.releaseTime > 0.0) this.releaseRate = this.value / (this.releaseTime * this.sampleRate); }
  setAttackRate(r) { if (r < 0.0) return; this.attackRate = r; }
  setReleaseRate(r) { if (r < 0.0) return; this.releaseRate = r; this.releaseTime = -1.0; }
  setSustainLevel(l) { if (l < 0.0) return; this.sustainLevel = l; }
  setAllTimes(attackTime, decayTime, level, releaseTime) {
    if (attackTime > 0.0) this.attackRate = 1.0 / (attackTime * this.sampleRate);
    this.setSustainLevel(level);
    if (decayTime > 0.0) this.decayRate = (1.0 - this.sustainLevel) / (decayTime * this.sampleRate);
    if (releaseTime > 0.0) { this.releaseRate = this.sustainLevel / (releaseTime * this.sampleRate); this.releaseTime = releaseTime; }
  }
  hold() { this.target = this.sustainLevel; this.state = this.value < this.sustainLevel ? ATTACK : DECAY; }
  setTarget(v) {
    if (v < 0.0) return;
    this.target = v;
    this.setSustainLevel(this.target);
    if (this.value < this.target) this.state = ATTACK;
    if (this.value > this.target) this.state = DECAY;
  }
  tick() { this.run(); return this.out; }
  run() {
    switch (this.state) {
      case ATTACK:
        this.value += this.attackRate;
        if (this.value >= this.target) { this.value = this.target; this.target = this.sustainLevel; this.state = DECAY; }
        break;
      case DECAY:
        if (this.value > this.sustainLevel) {
          this.value -= this.decayRate;
          if (this.value <= this.sustainLevel) { this.value = this.sustainLevel; this.state = SUSTAIN; }
        } else {
          this.value += this.decayRate;
          if (this.value >= this.sustainLevel) { this.value = this.sustainLevel; this.state = SUSTAIN; }
        }
        break;
      case RELEASE:
        this.value -= this.releaseRate;
        if (this.value <= 0.0) { this.value = 0.0; this.state = IDLE; }
        break;
    }
    this.out = this.value;
  }
}

export class PoleZero {
  constructor() { this.x1 = 0; this.b0 = 1.0; this.b1 = 0; this.a1 = 0; this.gain = 1.0; this.last = 0; this.in = 0; this.out = 0; }
  setBlockZero(pole = 0.99) { this.b0 = 1.0; this.b1 = -1.0; this.a1 = -pole; }
  clear() { this.x1 = 0; this.last = 0; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const x = this.gain * this.in; this.last = (this.b0 * x) + (this.b1 * this.x1) - (this.a1 * this.last); this.x1 = x; this.out = this.last; }
}

/** STK's Filter::phaseDelay of b and a with a gain. */
export function phaseDelay(b, a, gain, frequency, sampleRate) {
  if (frequency <= 0.0 || frequency > 0.5 * sampleRate) return 0.0;
  const omegaT = 2 * PI * frequency / sampleRate;
  let real = 0.0, imag = 0.0;
  for (let i = 0; i < b.length; i++) { real += b[i] * eCos(i * omegaT); imag -= b[i] * eSin(i * omegaT); }
  real *= gain; imag *= gain;
  let phase = M.atan2(imag, real);
  real = 0.0; imag = 0.0;
  for (let i = 0; i < a.length; i++) { real += a[i] * eCos(i * omegaT); imag -= a[i] * eSin(i * omegaT); }
  phase -= M.atan2(imag, real);
  phase = -phase % (2 * PI);
  return phase / omegaT;
}

export class OnePoleGain {
  constructor(pole = 0.9) { this.b0 = 0; this.a1 = 0; this.gain = 1.0; this.last = 0; this.in = 0; this.out = 0; this.setPole(pole); }
  setPole(pole) { if (Math.abs(pole) >= 1.0) return; this.b0 = pole > 0.0 ? 1.0 - pole : 1.0 + pole; this.a1 = -pole; }
  clear() { this.last = 0; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { this.last = (this.b0 * (this.gain * this.in)) - (this.a1 * this.last); this.out = this.last; }
  phaseDelay(frequency, sampleRate) { return phaseDelay([this.b0], [1.0, this.a1], this.gain, frequency, sampleRate); }
}

const IIR_MOST = 8;
export class Iir {
  constructor() {
    this.b = new Float64Array(IIR_MOST); this.a = new Float64Array(IIR_MOST); this.inputs = new Float64Array(IIR_MOST); this.outputs = new Float64Array(IIR_MOST);
    this.nb = 1; this.na = 1; this.b[0] = this.a[0] = 1.0; this.last = 0; this.in = 0; this.out = 0;
  }
  setCoefficients(numerator, denominator) {
    if (this.nb !== numerator.length) { this.nb = numerator.length; this.inputs.fill(0); }
    for (let i = 0; i < numerator.length; i++) this.b[i] = numerator[i];
    if (this.na !== denominator.length) { this.na = denominator.length; this.outputs.fill(0); }
    for (let i = 0; i < denominator.length; i++) this.a[i] = denominator[i];
    if (this.a[0] !== 1.0) {
      for (let i = 0; i < this.nb; i++) this.b[i] /= this.a[0];
      for (let i = 1; i < this.na; i++) this.a[i] /= this.a[0];
    }
  }
  clear() { this.inputs.fill(0); this.outputs.fill(0); this.last = 0; }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() {
    const b = this.b, a = this.a, x = this.inputs, y = this.outputs;
    y[0] = 0.0;
    x[0] = this.in;
    for (let i = this.nb - 1; i > 0; i--) { y[0] += b[i] * x[i]; x[i] = x[i - 1]; }
    y[0] += b[0] * x[0];
    for (let i = this.na - 1; i > 0; i--) { y[0] += -a[i] * y[i]; y[i] = y[i - 1]; }
    this.last = y[0];
    this.out = this.last;
  }
}

export function jetTable(input) { let y = input * ((input * input) - 1.0); if (y > 1.0) y = 1.0; if (y < -1.0) y = -1.0; return y; }
export function reedTable(offset, slope, input) { let y = offset + (slope * input); if (y > 1.0) y = 1.0; if (y < -1.0) y = -1.0; return y; }

/** 220 x 2^((note - 57) / 12), as STK's Voicer. */
export const frequencyOf = (noteNumber) => 220.0 * ePow(2.0, (noteNumber - 57.0) / 12.0);

// The tuning of the physical block (PhysicalTuning of src/Ample.Language): `tuning exact` (ample 3) takes every delay of the loop off the length of a
// string or bore, so the note sounds at its pitch; `tuning ample-legacy-v0.2.2` plays the lengths of STK 5.0.1 (ample 1 and 2), flat or sharp.
export const TUNING_EXACT = 'exact', TUNING_LEGACY = 'ample-legacy-v0.2.2', TUNING_EXACT_SINCE = 3;

/** Whether a tuning word as written (empty when not written) plays the exact tuning in a block of blockVersion (blockVersion of drum-grid.mjs). */
export function tuningExact(written, blockVersion) {
  const word = String(written ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();
  if (word) return word !== TUNING_LEGACY;
  if (!Number.isInteger(blockVersion)) throw new Error('tuningExact: the version of the block is needed');
  return blockVersion >= TUNING_EXACT_SINCE;
}

/** The exact tuning as a model reads it: the caller (physical-song, the live callers) has put the decided word into `tuning`. */
export const exactOf = (text) => text('tuning') === TUNING_EXACT;

/** STK's Voicer: a free voice or the one started longest ago; a released voice sounds on for decayTime. */
export class Voicer {
  constructor(instruments, sampleRate, decayTime = 0.2) {
    this.instruments = instruments;
    this.tags = new Array(instruments.length).fill(0);
    this.noteNumbers = new Float64Array(instruments.length).fill(-1);
    this.sounding = new Int32Array(instruments.length);
    this.muteTime = Math.trunc(decayTime * sampleRate);
    this.nextTag = 23456;
    this.out = 0;
  }
  get count() { return this.instruments.length; }
  isHeld(v) { return this.sounding[v] > 0; }
  voice(v) { return this.instruments[v]; }
  tag(v) { return this.tags[v]; }
  noteOn(noteNumber, frequency, amplitude) {
    let voice = -1;
    for (let i = 0; i < this.instruments.length; i++) if (this.noteNumbers[i] < 0) { voice = i; break; }
    if (voice < 0) for (let i = 0; i < this.instruments.length; i++) if (voice === -1 || this.tags[i] < this.tags[voice]) voice = i;
    if (voice < 0) return -1;
    this.tags[voice] = this.nextTag++;
    this.noteNumbers[voice] = noteNumber;
    this.instruments[voice].noteOn(frequency, amplitude * ONE_OVER_128);
    this.sounding[voice] = 1;
    return this.tags[voice];
  }
  noteOff(tag, amplitude) {
    for (let i = 0; i < this.instruments.length; i++) {
      if (this.tags[i] === tag) { this.instruments[i].noteOff(amplitude * ONE_OVER_128); this.sounding[i] = -this.muteTime; break; }
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let sum = 0.0;
    for (let i = 0; i < this.instruments.length; i++) {
      if (this.sounding[i] !== 0) { const instrument = this.instruments[i]; instrument.run(); sum += VOICE_OUT[0]; }
      if (this.sounding[i] < 0) this.sounding[i]++;
      if (this.sounding[i] === 0) this.noteNumbers[i] = -1;
    }
    this.out = sum;
  }
}

/** PhysicalRenderer.Number: the number of an option, a unit (dB, %, Hz) after it allowed, or the fallback. */
export function numberOf(text, fallback) {
  let t = String(text ?? '').trim();
  for (const unit of ['dB', '%', 'Hz']) if (t.endsWith(unit)) { t = t.slice(0, -unit.length).trim(); break; }
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(t)) return fallback;
  const v = Number(t);
  return Number.isFinite(v) ? v : fallback;
}

/** PhysicalRenderer.Percent: a percent option as 0..max. */
export const percentOf = (text, name, percent, max = 1.0) => Math.min(max, Math.max(0.0, numberOf(text(name), percent) / 100.0));
