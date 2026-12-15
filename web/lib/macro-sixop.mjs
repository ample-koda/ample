// Twin of src/Ample.Audio/Mutable/Plaits/SixOpEngine.cs and SixOpFm.cs (engines 2-4: the six-operator FM voice with DX7 patches; Plaits by
// Emilie Gillet, MIT; ported for the macro block). Single-precision steps as in macro-stmlib.mjs.
import { f, trunc, interpolate, semitonesToRatioSafe, softClip, HysteresisQuantizer2, STM, interpolateCore, Views, semitonesToRatioCore } from './macro-stmlib.mjs';
import { sine, sinePM, toUint, MAX_BLOCK_SIZE, sineCore } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED, T_HIGH } from './macro-trigger.mjs';

export const SYX_SIZE = 128;
const bitsView = new DataView(new ArrayBuffer(4));
const intBitsToFloat = (i) => { bitsView.setInt32(0, i | 0); return bitsView.getFloat32(0); };
const floatToIntBits = (x) => { bitsView.setFloat32(0, x); return bitsView.getInt32(0); };

class FmOperatorPatch {
  constructor() {
    this.rate = new Uint8Array(4); this.level = new Uint8Array(4);
    this.breakPoint = 0; this.leftDepth = 0; this.rightDepth = 0; this.leftCurve = 0; this.rightCurve = 0; this.rateScaling = 0;
    this.ampModSensitivity = 0; this.velocitySensitivity = 0; this.outputLevel = 0; this.mode = 0; this.coarse = 0; this.fine = 0; this.detune = 0;
  }
}
export class FmPatch {
  constructor() {
    this.op = Array.from({ length: 6 }, () => new FmOperatorPatch()); this.pitchRate = new Uint8Array(4); this.pitchLevel = new Uint8Array(4);
    this.algorithm = 0; this.feedback = 0; this.resetPhase = false; this.lfoRate = 0; this.lfoDelay = 0; this.lfoPitchModDepth = 0;
    this.lfoAmpModDepth = 0; this.lfoWaveform = 0; this.lfoPitchModSensitivity = 0; this.lfoResetPhase = false; this.transpose = 0;
  }
  unpack(data, at) {
    for (let i = 0; i < 6; i++) {
      const o = this.op[i], d = (k) => data[at + i * 17 + k];
      for (let j = 0; j < 4; j++) { o.rate[j] = Math.min(d(j) & 0x7f, 99); o.level[j] = Math.min(d(4 + j) & 0x7f, 99); }
      o.breakPoint = Math.min(d(8) & 0x7f, 99); o.leftDepth = Math.min(d(9) & 0x7f, 99); o.rightDepth = Math.min(d(10) & 0x7f, 99);
      o.leftCurve = d(11) & 0x3; o.rightCurve = (d(11) >> 2) & 0x3; o.rateScaling = d(12) & 0x7; o.ampModSensitivity = d(13) & 0x3;
      o.velocitySensitivity = (d(13) >> 2) & 0x7; o.outputLevel = Math.min(d(14) & 0x7f, 99); o.mode = d(15) & 0x1; o.coarse = (d(15) >> 1) & 0x1f;
      o.fine = Math.min(d(16) & 0x7f, 99); o.detune = Math.min((d(12) >> 3) & 0xf, 14);
    }
    for (let j = 0; j < 4; j++) { this.pitchRate[j] = Math.min(data[at + 102 + j] & 0x7f, 99); this.pitchLevel[j] = Math.min(data[at + 106 + j] & 0x7f, 99); }
    this.algorithm = data[at + 110] & 0x1f;
    this.feedback = data[at + 111] & 0x7;
    this.resetPhase = ((data[at + 111] >> 3) & 0x1) !== 0;
    this.lfoRate = Math.min(data[at + 112] & 0x7f, 99);
    this.lfoDelay = Math.min(data[at + 113] & 0x7f, 99);
    this.lfoPitchModDepth = Math.min(data[at + 114] & 0x7f, 99);
    this.lfoAmpModDepth = Math.min(data[at + 115] & 0x7f, 99);
    this.lfoResetPhase = (data[at + 116] & 0x1) !== 0;
    this.lfoWaveform = Math.min((data[at + 116] >> 1) & 0x7, 5);
    this.lfoPitchModSensitivity = data[at + 116] >> 4;
    this.transpose = Math.min(data[at + 117] & 0x7f, 48);
  }
}

const MIN_LFO = f(0.005865);
const COARSE = Float32Array.from([
  -12.000000, 0.000000, 12.000000, 19.019550, 24.000000, 27.863137, 31.019550, 33.688259, 36.000000, 38.039100, 39.863137,
  41.513180, 43.019550, 44.405276, 45.688259, 46.882687, 48.000000, 49.049554, 50.039100, 50.975130, 51.863137, 52.707809,
  53.513180, 54.282743, 55.019550, 55.726274, 56.405276, 57.058650, 57.688259, 58.295772, 58.882687, 59.450356,
]);
const AMS = Float32Array.from([0.0, 0.2588, 0.4274, 1.0]);
const PMS = Float32Array.from([0.0, 0.0781250, 0.1562500, 0.2578125, 0.4296875, 0.7187500, 1.1953125, 2.0]);
const CUBE_ROOT = Float32Array.from([
  0.0, 0.39685062976, 0.50000000000, 0.57235744065, 0.62996081605, 0.67860466725, 0.72112502092, 0.75914745216, 0.79370070937,
  0.82548197054, 0.85498810729, 0.88258719406, 0.90856038354, 0.93312785379, 0.95646563396, 0.97871693135, 1.0,
]);
// the bit casts of the hot path: an Int32Array and a Float32Array on one buffer give the same bits as the DataView (#2744)
const BITS_I = new Int32Array(1), BITS_F = new Float32Array(BITS_I.buffer);
export const pow2Fast1 = (x) => intBitsToFloat(((f(8388608 * f(127 + x))) | 0));
export function pow2Fast2(x) {
  let xi = ((x) | 0);
  if (x < 0) --xi;
  x = f(x - xi);
  const v = f(1 + f(x * f(f(0.6565) + f(x * f(0.3435)))));
  return intBitsToFloat((floatToIntBits(v) + (xi << 23)) | 0);
}
export function operatorLevel(level) {
  let tlc = level;
  if (level < 20) tlc = tlc < 15 ? (tlc * (36 - tlc)) >> 3 : 27 + tlc;
  else tlc += 28;
  return tlc;
}
function pitchEnvelopeLevel(level) {
  const l = f(f(level - 50) / 32);
  const tail = Math.max(f(Math.abs(f(l + f(0.02))) - 1), 0);
  return f(l * f(1 + f(f(tail * tail) * f(5.3056))));
}
function operatorEnvelopeIncrement(rate) {
  const scaled = (rate * 41) >> 6, mantissa = 4 + (scaled & 3), exponent = 2 + (scaled >> 2);
  return f(f(mantissa << exponent) / 16777216);
}
const PITCH_INC_DENOMINATOR = f(f(21.3) * 44100);
function pitchEnvelopeIncrement(rate) {
  const r = f(rate * f(0.01));
  return f(f(1 + f(f(192 * r) * f(f(f(f(r * r) * r) * r) + f(0.3333)))) / PITCH_INC_DENOMINATOR);
}
function lfoFrequency(rate) {
  let scaled = rate === 0 ? 1 : (rate * 165) >> 6;
  scaled *= scaled < 160 ? 11 : 11 + ((scaled - 160) >> 4);
  return f(scaled * MIN_LFO);
}
function lfoDelay(delay, increments) {
  if (delay === 0) { increments[0] = 100000; increments[1] = 100000; return; }
  let d = 99 - delay;
  d = (16 + (d & 15)) << (1 + (d >> 4));
  increments[0] = f(d * MIN_LFO);
  increments[1] = f(Math.max(0x80, d & 0xff80) * MIN_LFO);
}
const normalizeVelocity = (velocity) => f(16 * f((STM[0] = velocity, interpolateCore(CUBE_ROOT, 16, 0), STM[0]) - f(0.918)));
const rateScalingOf = (note, rs) => pow2Fast1(f(f(rs * f(f(note * f(0.33333)) - 7)) * 0.03125));
function keyboardScaling(note, op) {
  const x = f(f(note - op.breakPoint) - 15);
  const curve = x > 0 ? op.rightCurve : op.leftCurve;
  let t = Math.abs(x);
  if (curve === 1 || curve === 2) { t = Math.min(f(t * f(0.010467)), 1); t = f(f(t * t) * t); t = f(t * 96); }
  if (curve < 2) t = -t;
  const depth = x > 0 ? op.rightDepth : op.leftDepth;
  return f(f(t * depth) * f(0.02677));
}
function frequencyRatio(op) {
  const detune = op.mode === 0 && op.fine !== 0 ? f(1 + f(f(0.01) * op.fine)) : 1;
  let b = op.mode === 0 ? COARSE[op.coarse] : f(((op.coarse & 3) * 100 + op.fine) * f(0.39864));
  b = f(b + f(f(op.detune - 7) * f(0.015)));
  return f(semitonesToRatioSafe(b) * detune);
}

const PREVIOUS = -100;
class FmEnvelope {
  constructor(reshape) {
    this.reshape = reshape; this.increment = new Float32Array(4); this.level = new Float32Array(4); this.stage = 3; this.phase = 1; this.start = 0; this.scale = 0;
    this.out = NaN; this.tIn = NaN; this.gdIn = NaN; this.rateIn = NaN; this.adIn = NaN; this.relIn = NaN; this.vP = NaN; this.vStart = NaN;   // the registers (#2744)
    // NaN, not 0: a field that starts as a small integer changes its shape when a double first lands in it, and tIn and gdIn get theirs only when a
    // voice plays sustained; in one worklet scope that came after the code was compiled for the old shape and six-op made 2 MB/s from then on (#2774)
  }
  init(scale) {
    this.scale = scale; this.stage = 3; this.phase = 1; this.start = 0;
    for (let i = 0; i < 4; i++) { this.increment[i] = f(0.001); this.level[i] = f(1 / (1 << i)); }
    this.level[3] = 0;
  }
  renderAtSample(t, gateDuration) {
    if (t > gateDuration) {
      const p = f(f(t - gateDuration) * this.increment[3]);
      return p >= 1 ? this.level[3] : this.value(3, p, this.renderAtSample(gateDuration, gateDuration));
    }
    let s = 0;
    for (; s < 3; ++s) {
      const duration = f(1 / this.increment[s]);
      if (t < duration) break;
      t = f(t - duration);
    }
    if (s === 3) {
      t = f(t - gateDuration);
      if (t <= 0) return this.level[2];
      if (f(t * this.increment[3]) > 1) return this.level[3];
    }
    return this.value(s, f(t * this.increment[s]), PREVIOUS);
  }
  render(gate, rate, adScale, releaseScale) {
    if (gate) {
      if (this.stage === 3) { this.start = this.value(this.stage, this.phase, this.start); this.stage = 0; this.phase = 0; }
    } else if (this.stage !== 3) { this.start = this.value(this.stage, this.phase, this.start); this.stage = 3; this.phase = 0; }
    this.phase = f(this.phase + f(f(this.increment[this.stage] * rate) * (this.stage === 3 ? releaseScale : adScale)));
    if (this.phase >= 1) {
      if (this.stage >= 2) this.phase = 1;
      else { this.phase = 0; ++this.stage; }
      this.start = PREVIOUS;
    }
    return this.value(this.stage, this.phase, this.start);
  }
  // renderAtSample, render and value with their numbers in fields and the result in this.out (#2744: a number into or out of a call that is not
  // inlined is a box); the same float steps
  renderAtSampleIn() {
    let t = this.tIn;
    const gateDuration = this.gdIn;
    if (t > gateDuration) {
      const p = f(f(t - gateDuration) * this.increment[3]);
      if (p >= 1) { this.out = this.level[3]; return; }
      this.tIn = gateDuration; this.renderAtSampleIn();   // renderAtSample(gateDuration, gateDuration): t is not past it, so no deeper call
      this.vP = p; this.vStart = this.out; this.valueIn(3);
      return;
    }
    let s = 0;
    for (; s < 3; ++s) {
      const duration = f(1 / this.increment[s]);
      if (t < duration) break;
      t = f(t - duration);
    }
    if (s === 3) {
      t = f(t - gateDuration);
      if (t <= 0) { this.out = this.level[2]; return; }
      if (f(t * this.increment[3]) > 1) { this.out = this.level[3]; return; }
    }
    this.vP = f(t * this.increment[s]); this.vStart = PREVIOUS; this.valueIn(s);
  }
  renderIn(gate) {
    const rate = this.rateIn, adScale = this.adIn, releaseScale = this.relIn;
    if (gate) {
      if (this.stage === 3) { this.vP = this.phase; this.vStart = this.start; this.valueIn(this.stage); this.start = this.out; this.stage = 0; this.phase = 0; }
    } else if (this.stage !== 3) { this.vP = this.phase; this.vStart = this.start; this.valueIn(this.stage); this.start = this.out; this.stage = 3; this.phase = 0; }
    this.phase = f(this.phase + f(f(this.increment[this.stage] * rate) * (this.stage === 3 ? releaseScale : adScale)));
    if (this.phase >= 1) {
      if (this.stage >= 2) this.phase = 1;
      else { this.phase = 0; ++this.stage; }
      this.start = PREVIOUS;
    }
    this.vP = this.phase; this.vStart = this.start; this.valueIn(this.stage);
  }
  valueIn(s) {
    let p = this.vP, from = this.vStart === PREVIOUS ? this.level[(s - 1 + 4) % 4] : this.vStart, to = this.level[s];
    if (this.reshape && from < to) {
      from = Math.max(f(6.7), from); to = Math.max(f(6.7), to);
      p = f(p * f(f(2.5 - p) * f(0.666667)));
    }
    this.out = f(f(p * f(to - from)) + from);
  }
  value(s, p, startLevel) {
    let from = startLevel === PREVIOUS ? this.level[(s - 1 + 4) % 4] : startLevel, to = this.level[s];
    if (this.reshape && from < to) {
      from = Math.max(f(6.7), from); to = Math.max(f(6.7), to);
      p = f(p * f(f(2.5 - p) * f(0.666667)));
    }
    return f(f(p * f(to - from)) + from);
  }
}
class FmOperatorEnvelope extends FmEnvelope {
  constructor() { super(true); }
  set(rate, lvl, globalLevel) {
    for (let i = 0; i < 4; i++) {
      let scaled = operatorLevel(lvl[i]);
      scaled = (scaled & ~1) + globalLevel - 133;
      this.level[i] = f(0.125 * (scaled < 1 ? 0.5 : scaled));
    }
    for (let i = 0; i < 4; i++) {
      let inc = operatorEnvelopeIncrement(rate[i]);
      let from = this.level[(i - 1 + 4) % 4], to = this.level[i];
      if (from === to) {
        inc = f(inc * f(0.6));
        if (i === 0 && lvl[i] === 0) inc = f(inc * 20);
      } else if (from < to) {
        from = Math.max(f(6.7), from); to = Math.max(f(6.7), to);
        if (from === to) inc = 1;
        else inc = f(inc * f(f(7.2) / f(to - from)));
      } else inc = f(inc * f(1 / f(from - to)));
      this.increment[i] = f(inc * this.scale);
    }
  }
}
class FmPitchEnvelope extends FmEnvelope {
  constructor() { super(false); }
  set(rate, lvl) {
    for (let i = 0; i < 4; i++) this.level[i] = pitchEnvelopeLevel(lvl[i]);
    for (let i = 0; i < 4; i++) {
      const from = this.level[(i - 1 + 4) % 4], to = this.level[i];
      let inc = pitchEnvelopeIncrement(rate[i]);
      if (from !== to) inc = f(inc * f(1 / Math.abs(f(from - to))));
      else if (i !== 3) inc = f(0.2);
      this.increment[i] = f(inc * this.scale);
    }
  }
}

export class FmLfo {
  constructor() { this.delayIncrement = new Float32Array(2); }
  get pitchMod() { return f(f(f(this.value - 0.5) * this.delayRamp) * this.pitchModDepth); }
  get ampMod() { return f(f(f(1 - this.value) * this.delayRamp) * this.ampModDepth); }
  get delayRamp() { return this.delayPhase < 0.5 ? 0 : f(f(this.delayPhase - 0.5) * 2); }
  init(sampleRate) {
    this.phase = 0; this.frequency = f(0.1); this.delayPhase = 0; this.delayIncrement[0] = f(0.1); this.delayIncrement[1] = f(0.1);
    this.randomValue = 0; this.value = 0; this.oneHz = f(1 / sampleRate); this.ampModDepth = 0; this.pitchModDepth = 0; this.waveform = 0;
    this.resetPhase = false; this.phaseIntegral = 0;
  }
  set(patch) {
    this.frequency = f(lfoFrequency(patch.lfoRate) * this.oneHz);
    lfoDelay(patch.lfoDelay, this.delayIncrement);
    this.delayIncrement[0] = f(this.delayIncrement[0] * this.oneHz);
    this.delayIncrement[1] = f(this.delayIncrement[1] * this.oneHz);
    this.waveform = patch.lfoWaveform;
    this.resetPhase = patch.lfoResetPhase;
    this.ampModDepth = f(patch.lfoAmpModDepth * f(0.01));
    this.pitchModDepth = f(f(patch.lfoPitchModDepth * f(0.01)) * PMS[patch.lfoPitchModSensitivity]);
  }
  reset() { if (this.resetPhase) this.phase = 0; this.delayPhase = 0; }
  step(scale, random) {
    this.phase = f(this.phase + f(scale * this.frequency));
    if (this.phase >= 1) { this.phase = f(this.phase - 1); this.randomValue = (random.nextFloat(), random.float); }
    this.valueIn();
    this.delayPhase = f(this.delayPhase + f(scale * this.delayIncrement[this.delayPhase < 0.5 ? 0 : 1]));
    if (this.delayPhase >= 1) this.delayPhase = 1;
  }
  scrub(sample, random) {
    const p = f(sample * this.frequency), pi = ((p) | 0);
    this.phase = f(p - pi);
    if (pi !== this.phaseIntegral) { this.phaseIntegral = pi; this.randomValue = (random.nextFloat(), random.float); }
    this.valueIn();
    this.delayPhase = f(sample * this.delayIncrement[0]);
    if (this.delayPhase > 0.5) {
      sample = f(sample - f(0.5 / this.delayIncrement[0]));
      this.delayPhase = f(0.5 + f(sample * this.delayIncrement[1]));
      if (this.delayPhase >= 1) this.delayPhase = 1;
    }
  }
  // valueOf into this.value (#2744: a number out of a call that is not inlined is a box)
  valueIn() {
    const ph = this.phase;
    switch (this.waveform) {
      case 0: this.value = f(2 * (ph < 0.5 ? f(0.5 - ph) : f(ph - 0.5))); return;
      case 1: this.value = f(1 - ph); return;
      case 2: this.value = ph; return;
      case 3: this.value = ph < 0.5 ? 0 : 1; return;
      case 4: this.value = f(0.5 + f(0.5 * (STM[0] = f(ph + 0.5), sineCore(), STM[0]))); return;
      case 5: this.value = this.randomValue; return;
      default: this.value = 0;
    }
  }
  valueOf() {
    const ph = this.phase;
    switch (this.waveform) {
      case 0: return f(2 * (ph < 0.5 ? f(0.5 - ph) : f(ph - 0.5)));
      case 1: return f(1 - ph);
      case 2: return ph;
      case 3: return ph < 0.5 ? 0 : 1;
      case 4: return f(0.5 + f(0.5 * (STM[0] = f(ph + 0.5), sineCore(), STM[0])));
      case 5: return this.randomValue;
      default: return 0;
    }
  }
}

const OPCODES = [
  [0x71, 0x11, 0x11, 0x14, 0x01, 0x14], [0x01, 0x11, 0x11, 0x14, 0x71, 0x14], [0x71, 0x11, 0x14, 0x01, 0x11, 0x14], [0x31, 0x11, 0x54, 0x01, 0x11, 0x14],
  [0x71, 0x14, 0x01, 0x14, 0x01, 0x14], [0x31, 0x54, 0x01, 0x14, 0x01, 0x14], [0x71, 0x11, 0x05, 0x14, 0x01, 0x14], [0x01, 0x11, 0x75, 0x14, 0x01, 0x14],
  [0x01, 0x11, 0x05, 0x14, 0x71, 0x14], [0x01, 0x05, 0x14, 0x71, 0x11, 0x14], [0x71, 0x05, 0x14, 0x01, 0x11, 0x14], [0x01, 0x05, 0x05, 0x14, 0x71, 0x14],
  [0x71, 0x05, 0x05, 0x14, 0x01, 0x14], [0x71, 0x05, 0x11, 0x14, 0x01, 0x14], [0x01, 0x05, 0x11, 0x14, 0x71, 0x14], [0x71, 0x11, 0x02, 0x25, 0x05, 0x14],
  [0x01, 0x11, 0x02, 0x25, 0x75, 0x14], [0x01, 0x11, 0x11, 0x75, 0x05, 0x14], [0x71, 0x14, 0x14, 0x01, 0x11, 0x14], [0x01, 0x05, 0x14, 0x71, 0x14, 0x14],
  [0x01, 0x14, 0x14, 0x71, 0x14, 0x14], [0x71, 0x14, 0x14, 0x14, 0x01, 0x14], [0x71, 0x14, 0x14, 0x01, 0x14, 0x04], [0x71, 0x14, 0x14, 0x14, 0x04, 0x04],
  [0x71, 0x14, 0x14, 0x04, 0x04, 0x04], [0x71, 0x05, 0x14, 0x01, 0x14, 0x04], [0x01, 0x05, 0x14, 0x71, 0x14, 0x04], [0x04, 0x71, 0x11, 0x14, 0x01, 0x14],
  [0x71, 0x14, 0x01, 0x14, 0x04, 0x04], [0x04, 0x71, 0x11, 0x14, 0x04, 0x04], [0x71, 0x14, 0x04, 0x04, 0x04, 0x04], [0x74, 0x04, 0x04, 0x04, 0x04, 0x04],
];
const RENDERERS = [[1, -2, false], [1, -2, true], [1, -1, false], [1, -1, true], [1, 0, false], [1, 0, true], [3, 2, true], [2, 1, true]];

export class FmAlgorithms {
  constructor() { this.calls = Array.from({ length: 32 }, () => new Array(6).fill(null)); for (let i = 0; i < 32; i++) this.compile(i); }
  call(algorithm, op) { return this.calls[algorithm][op]; }
  static isModulator(algorithm, op) { return (OPCODES[algorithm][op] & 0x03) !== 0; }
  compile(algorithm) {
    const opcodes = OPCODES[algorithm];
    for (let i = 0; i < 6;) {
      const opcode = opcodes[i];
      let n = 1;
      while (i + n < 6) {
        const from = opcodes[i + n - 1], to = (opcodes[i + n] & 0x30) >> 4;
        if ((from & 0x04) !== 0 || (from & 0x03) !== to) { if (to === (opcode & 0x03)) n = 1; break; }
        ++n;
      }
      for (let attempt = 0; attempt < 2; attempt++) {
        const outOpcode = opcodes[i + n - 1], additive = (outOpcode & 0x04) !== 0;
        let source = -3;
        if ((opcode & 0x30) === 0) source = -1;
        else if ((opcode & 0x30) !== 0x30) source = -2;
        else for (let j = 0; j < n; j++) if ((opcodes[i + j] & 0x40) !== 0) source = j;
        if (RENDERERS.some(([rn, rs, ra]) => rn === n && rs === source && ra === additive)) {
          this.calls[algorithm][i] = { n, source, additive, inputIndex: (opcode & 0x30) >> 4, outputIndex: outOpcode & 0x03 };
          break;
        }
        n = 1;
      }
      i += n;
    }
  }
  static renderOperators(call, opPhase, opAmplitude, first, fr, a, fbState, fbAmount, buffer, modulation, output, size) {
    const n = call.n, source = call.source;
    let p0 = 0, p1 = 0;
    if (source >= 0) { p0 = fbState[0]; p1 = fbState[1]; }
    const frequency = OP_FREQUENCY, phase = OP_PHASE, amplitude = OP_AMPLITUDE, increment = OP_INCREMENT;   // kept arrays (#2744), only [0, n) is used
    const scale = f(1 / size);
    for (let i = 0; i < n; i++) {
      frequency[i] = (STM[0] = f(Math.min(fr[first + i], 0.5) * 4294967296), !(STM[0] > 0) ? 0 : STM[0] >= 4294967296 ? 4294967295 : Math.floor(STM[0]) >>> 0);
      phase[i] = opPhase[first + i];
      amplitude[i] = opAmplitude[first + i];
      increment[i] = f(f(Math.min(a[first + i], 4) - amplitude[i]) * scale);
    }
    const fbScale = fbAmount !== 0 ? f((1 << fbAmount) / 512) : 0;
    const sineTable = tables().sine;
    for (let s = 0; s < size; s++) {
      let pm = 0;
      if (source >= 0) pm = f(f(p0 + p1) * fbScale);
      else if (source === -2) pm = buffer[modulation + s];
      for (let i = 0; i < n; i++) {
        phase[i] += frequency[i];
        // sinePM, written out (#2744: once a voice had run sustained, it was no longer inlined and boxed a number an operator a sample)
        const q = f(f(pm + 32) * 67108864), pp = (phase[i] + Math.imul(!(q > 0) ? 0 : q >= 4294967296 ? 4294967295 : Math.floor(q) >>> 0, 64)) >>> 0;
        const si = pp >>> 23, sf = f(f((pp << 9) >>> 0) / 4294967296), sa = sineTable[si];
        pm = f(f(sa + f(f(sineTable[si + 1] - sa) * sf)) * amplitude[i]);
        amplitude[i] = f(amplitude[i] + increment[i]);
        if (i === source) { p1 = p0; p0 = pm; }
      }
      if (call.additive) buffer[output + s] = f(buffer[output + s] + pm);
      else buffer[output + s] = pm;
    }
    for (let i = 0; i < n; i++) { opPhase[first + i] = phase[i]; opAmplitude[first + i] = amplitude[i]; }
    if (source >= 0) { fbState[0] = p0; fbState[1] = p1; }
  }
}

// the registers of renderOperators: arrays of 6 kept for the module, as a block made four new arrays before (#2744); the same element types, so the
// same uint32 wrap and float rounding
const OP_FREQUENCY = new Uint32Array(6), OP_PHASE = new Uint32Array(6), OP_AMPLITUDE = new Float32Array(6), OP_INCREMENT = new Float32Array(6);

class FmVoice6 {
  constructor() {
    this.opPhase = new Uint32Array(6); this.opAmplitude = new Float32Array(6);
    this.operatorEnvelope = Array.from({ length: 6 }, () => new FmOperatorEnvelope()); this.pitchEnvelope = new FmPitchEnvelope();
    this.ratios = new Float32Array(6); this.levelHeadroom = new Float32Array(6); this.level = new Float32Array(6); this.feedbackState = new Float32Array(2);
    this.f = new Float32Array(6); this.a = new Float32Array(6); this.buffers = [0, 0, 0, 0];
  }
  init(algorithms, rate) {
    this.algorithms = algorithms; this.sampleRate = rate; this.oneHz = f(1 / rate); this.a0 = f(55 / rate);
    const envelopeScale = f(44100 * this.oneHz);
    for (let i = 0; i < 6; i++) { this.opPhase[i] = 0; this.opAmplitude[i] = 0; this.operatorEnvelope[i].init(envelopeScale); }
    this.pitchEnvelope.init(envelopeScale);
    this.feedbackState.fill(0);
    this.patch = null; this.gate = false; this.note = 48; this.normalizedVelocity = 10; this.dirty = true;
  }
  setPatch(p) { this.patch = p; this.dirty = true; }
  setup() {
    if (!this.dirty) return false;
    const p = this.patch;
    this.pitchEnvelope.set(p.pitchRate, p.pitchLevel);
    for (let i = 0; i < 6; i++) {
      const op = p.op[i], lvl = operatorLevel(op.outputLevel);
      this.operatorEnvelope[i].set(op.rate, op.level, lvl);
      this.levelHeadroom[i] = 127 - lvl;
      const sign = op.mode === 0 ? 1 : -1;
      this.ratios[i] = f(sign * frequencyRatio(op));
    }
    this.dirty = false;
    return true;
  }
  render(prm, temp, size) {
    const b = this.buffers;
    b[0] = 0; b[1] = size; b[2] = 2 * size; b[3] = 2 * size;
    if (this.setup()) return;
    const p = this.patch, envelopeRate = size;
    // pow2Fast1, pow2Fast2, semitonesToRatioSafe, rateScalingOf, keyboardScaling and normalizeVelocity written out, the envelopes through their
    // registers (#2744: a number into or out of a call that is not inlined is a box); the same float steps, the bit casts through BITS_I/BITS_F
    BITS_I[0] = f(8388608 * f(127 + f(f(0.5 - prm.envelopeControl) * 8))) | 0;
    const adScale = BITS_F[0];
    BITS_I[0] = f(8388608 * f(127 + f(-Math.abs(f(prm.envelopeControl - f(0.3))) * 8))) | 0;
    const rScale = BITS_F[0];
    const gateDuration = f(1.5 * this.sampleRate);
    const envelopeSample = f(gateDuration * prm.envelopeControl);
    const pe = this.pitchEnvelope;
    if (prm.sustain) { pe.tIn = envelopeSample; pe.gdIn = gateDuration; pe.renderAtSampleIn(); }
    else { pe.rateIn = envelopeRate; pe.adIn = adScale; pe.relIn = rScale; pe.renderIn(prm.gate); }
    const pitchEnv = pe.out;
    const pitchMod = f(pitchEnv + prm.pitchMod);
    let semitones = f(f(prm.note - 9) + f(pitchMod * 12)), ratioScale = 1;
    while (semitones > 120) { semitones = f(semitones - 120); ratioScale = f(ratioScale * 1024); }
    while (semitones < -120) { semitones = f(semitones + 120); ratioScale = f(ratioScale * f(1 / 1024)); }
    const f0 = f(f(this.a0 * 0.25) * f(ratioScale * (STM[0] = semitones, semitonesToRatioCore(), STM[0])));
    const noteOn = prm.gate && !this.gate;
    this.gate = prm.gate;
    if (noteOn || prm.sustain) {
      this.normalizedVelocity = f(16 * f((STM[0] = prm.velocity, interpolateCore(CUBE_ROOT, 16, 0), STM[0]) - f(0.918)));
      this.note = prm.note;
    }
    if (noteOn && p.resetPhase) this.opPhase.fill(0);
    for (let i = 0; i < 6; i++) {
      const op = p.op[i], note = this.note;
      this.f[i] = f(this.ratios[i] * (this.ratios[i] < 0 ? -this.oneHz : f0));
      BITS_I[0] = f(8388608 * f(127 + f(f(op.rateScaling * f(f(note * f(0.33333)) - 7)) * 0.03125))) | 0;
      const rs = BITS_F[0];
      const oe = this.operatorEnvelope[i];
      if (prm.sustain) { oe.tIn = envelopeSample; oe.gdIn = gateDuration; oe.renderAtSampleIn(); }
      else { oe.rateIn = f(envelopeRate * rs); oe.adIn = adScale; oe.relIn = rScale; oe.renderIn(prm.gate); }
      let lvl = oe.out;
      const x = f(f(note - op.breakPoint) - 15);
      const curve = x > 0 ? op.rightCurve : op.leftCurve;
      let t = Math.abs(x);
      if (curve === 1 || curve === 2) { t = Math.min(f(t * f(0.010467)), 1); t = f(f(t * t) * t); t = f(t * 96); }
      if (curve < 2) t = -t;
      const kb = f(f(t * (x > 0 ? op.rightDepth : op.leftDepth)) * f(0.02677));
      const vs = f(this.normalizedVelocity * op.velocitySensitivity);
      const br = FmAlgorithms.isModulator(p.algorithm, i) ? f(f(prm.brightness - 0.5) * 32) : 0;
      lvl = f(lvl + f(0.125 * Math.min(f(f(kb + vs) + br), this.levelHeadroom[i])));
      this.level[i] = lvl;
      const sensitivity = AMS[op.ampModSensitivity];
      const logLevelMod = f(f(sensitivity * prm.ampMod) - 1);
      let px = f(f(6.4) * logLevelMod), xi = px | 0;   // pow2Fast2, written out twice
      if (px < 0) --xi;
      px = f(px - xi);
      BITS_F[0] = f(1 + f(px * f(f(0.6565) + f(px * f(0.3435)))));
      BITS_I[0] = (BITS_I[0] + (xi << 23)) | 0;
      const levelMod = f(1 - BITS_F[0]);
      px = f(-14 + f(lvl * levelMod)); xi = px | 0;
      if (px < 0) --xi;
      px = f(px - xi);
      BITS_F[0] = f(1 + f(px * f(f(0.6565) + f(px * f(0.3435)))));
      BITS_I[0] = (BITS_I[0] + (xi << 23)) | 0;
      this.a[i] = BITS_F[0];
    }
    for (let i = 0; i < 6;) {
      const call = this.algorithms.call(p.algorithm, i);
      FmAlgorithms.renderOperators(call, this.opPhase, this.opAmplitude, i, this.f, this.a, this.feedbackState, p.feedback, temp, b[call.inputIndex], b[call.outputIndex], size);
      i += call.n;
    }
  }
}

// the parameters of a voice, written every block: an instance of a class of its own, never an object literal (a literal shares its shape with
// every literal of the same keys in the scope, and one that stores another kind of value there makes each write a box, #2744); the numbers start
// as NaN, so their fields hold doubles from the start (#2774)
class FmParameters {
  constructor() {
    this.sustain = false; this.gate = false;
    this.note = NaN; this.velocity = NaN; this.brightness = NaN; this.envelopeControl = NaN; this.pitchMod = NaN; this.ampMod = NaN;
    this.reset();
  }
  reset() {
    this.sustain = false; this.gate = false;
    this.note = 48; this.velocity = 0.5; this.brightness = 0.5; this.envelopeControl = 0.5; this.pitchMod = 0; this.ampMod = 0;
  }
}

class SixOpVoice {
  constructor() {
    this.fmVoice = new FmVoice6(); this.patch = null; this.lfo = new FmLfo();
    this.parameters = new FmParameters();
  }
  init(algorithms, rate) {
    this.fmVoice.init(algorithms, rate); this.lfo.init(rate);
    this.parameters.reset();
    this.patch = null;
  }
  loadPatch(patch) { if (patch === this.patch) return; this.patch = patch; this.fmVoice.setPatch(patch); this.lfo.set(patch); }
  setModulations(lfo) {   // the getters pitchMod, ampMod and delayRamp written out (#2744)
    const ramp = lfo.delayPhase < 0.5 ? 0 : f(f(lfo.delayPhase - 0.5) * 2);
    this.parameters.pitchMod = f(f(f(lfo.value - 0.5) * ramp) * lfo.pitchModDepth);
    this.parameters.ampMod = f(f(f(1 - lfo.value) * ramp) * lfo.ampModDepth);
  }
  render(buffer, size) { if (this.patch) this.fmVoice.render(this.parameters, buffer, size); }
}

export class SixOpEngine extends Engine {
  constructor() {
    super();
    this.quantizer = new HysteresisQuantizer2(); this.algorithms = new FmAlgorithms(); this.patches = [];
    this.voice = [new SixOpVoice(), new SixOpVoice()]; this.temp = new Float32Array(MAX_BLOCK_SIZE * 2 * 3); this.acc = new Float32Array(MAX_BLOCK_SIZE * 2);
  }
  init(random) {
    this.random = random;
    this.quantizer.init(32, f(0.005), false);
    this.patches = Array.from({ length: 32 }, () => new FmPatch());
    for (const v of this.voice) v.init(this.algorithms, 48000);
    this.activeVoice = 1; this.renderedVoice = 0;
  }
  loadUserData(data) {
    if (!data || data.length < 32 * SYX_SIZE) return;
    for (let i = 0; i < 32; i++) this.patches[i].unpack(data, i * SYX_SIZE);
    for (const v of this.voice) v.patch = null;
  }
  render(p, output, aux, enveloped) {
    const size = output.length;
    // process() of the quantizer with its number in a field (#2744: a number passed to a call that is not inlined is a box)
    this.quantizer.value = f(p.harmonics * f(1.02));
    const patchIndex = this.quantizer.processCore();
    if (p.trigger & T_UNPATCHED) {
      const t = p.morph;
      this.voice[0].lfo.scrub(f(96000 * t), this.random);
      for (let i = 0; i < 2; i++) {
        this.voice[i].loadPatch(this.patches[patchIndex]);
        const vp = this.voice[i].parameters;   // field by field, not Object.assign of a new object (#2744)
        vp.sustain = i === 0; vp.gate = false; vp.note = p.note; vp.velocity = p.accent; vp.brightness = p.timbre; vp.envelopeControl = t;
        this.voice[i].setModulations(this.voice[0].lfo);
      }
    } else {
      if (p.trigger & T_RISING) {
        this.activeVoice = (this.activeVoice + 1) % 2;
        this.voice[this.activeVoice].loadPatch(this.patches[patchIndex]);
        this.voice[this.activeVoice].lfo.reset();
      }
      const active = this.voice[this.activeVoice];
      const ap = active.parameters;
      ap.note = p.note; ap.velocity = p.accent; ap.envelopeControl = p.morph;
      active.lfo.step(size, this.random);
      for (let i = 0; i < 2; i++) {
        const v = this.voice[i];
        const vp = v.parameters;
        vp.brightness = p.timbre; vp.sustain = false; vp.gate = (p.trigger & T_HIGH) !== 0 && i === this.activeVoice;
        if (v.patch !== active.patch) { v.lfo.step(size, this.random); v.setModulations(v.lfo); }
        else v.setModulations(active.lfo);
      }
    }
    this.temp.set((this.accViews ??= new Views(this.acc)).at(0, size));
    this.temp.fill(0, size, 2 * size);
    this.renderedVoice = (this.renderedVoice + 1) % 2;
    this.voice[this.renderedVoice].render(this.temp, size * 2);
    for (let i = 0; i < size; i++) aux[i] = output[i] = (STM[0] = f(this.temp[i] * 0.25),
      STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0]))));
    this.acc.set((this.tempViews ??= new Views(this.temp)).at(size, 2 * size));
    return enveloped;
  }
}
