// Twin of src/Ample.Audio/Mutable/Marbles (MarblesRandom.cs, MarblesQuantizer.cs, MarblesGenerator.cs): the random section of Mutable Instruments
// Marbles (MIT, Emilie Gillet; github.com/pichenettes/eurorack, marbles/random), on a step clock. A modification; not endorsed by the author.
// Single-precision arithmetic as the C# does it: every float operation is rounded with f (Math.fround), which gives the bits of the C# float
// operation for +, -, * and / (one rounding from double is exact for these).
import { f, trunc, constrain, interpolate, semitonesToRatio, HysteresisQuantizer, HysteresisQuantizer2 } from './macro-stmlib.mjs';
import { logit as LOGIT, icdf as ICDF, cells as CELLS, FAST_BETA_TABLE } from './marbles-tables.mjs';

const TABLE_LENGTH = 387;
const MAX_UINT32 = 4294967296;
const lcg = (word) => (Math.imul(word, 1664525) + 1013904223) >>> 0;

/** MarblesRandomStream: the linear congruential generator of random_generator.h, seeded. */
export class MarblesRandomStream {
  constructor(seed) { this.state = seed >>> 0; }
  getWord() { this.state = lcg(this.state); return this.state; }
  getFloat() { return f(f(this.getWord()) / MAX_UINT32); }
}

/** MarblesSequence: RandomSequence of random_sequence.h with the deja-vu loop (no register mode, no replay). */
export class MarblesSequence {
  constructor(stream) {
    this.stream = stream;
    this.loop = new Float32Array(16);
    this.history = new Float32Array(16);
    for (let i = 0; i < 16; i++) this.loop[i] = stream.getFloat();
    this.loopWriteHead = 0; this.length = 8; this.step = 0; this.recordHead = 0; this.dejaVu = 0;
  }
  setDejaVu(value) { this.dejaVu = f(value); }
  setLength(value) { if (value < 1 || value > 16) return; this.length = value; this.step %= value; }
  reset() { this.step = this.length - 1; }
  nextValue() {
    const pSqrt = f(f(2 * this.dejaVu) - 1), p = f(pSqrt * pSqrt);
    const mutate = this.stream.getFloat() < p;
    if (mutate && this.dejaVu <= 0.5) {
      this.loop[this.loopWriteHead] = this.stream.getFloat();
      this.loopWriteHead = (this.loopWriteHead + 1) % 16;
      this.step = this.length - 1;
    } else if (mutate) {
      this.step = trunc(f(this.stream.getFloat() * this.length));
    } else {
      this.step += 1;
      if (this.step >= this.length) this.step = 0;
    }
    let result = this.loop[(this.loopWriteHead + 16 - this.length + this.step) % 16];
    if (result >= 1) result = f(result - 1);
    this.history[this.recordHead] = result;
    this.recordHead = (this.recordHead + 1) % 16;
    return result;
  }
  nextVector(destination) {
    const seed = this.nextValue();
    let word = trunc(f(seed * MAX_UINT32)) >>> 0;
    for (let i = 0; i < destination.length; i++) {
      destination[i] = f(f(word) / MAX_UINT32);
      word = lcg(word);
    }
  }
}

const read = (cell, offset, uniform) => interpolate(ICDF, uniform, 128, (CELLS[cell] * TABLE_LENGTH) + offset);

/** BetaDistributionSample of distributions.h. */
export function betaDistributionSample(uniform, spread, bias) {
  uniform = f(uniform); spread = f(spread); bias = f(bias);
  const flip = bias > 0.5;
  if (flip) { uniform = f(1 - uniform); bias = f(1 - bias); }
  bias = f(bias * 8);
  spread = f(spread * 8);
  const biasIntegral = trunc(bias), biasFractional = f(bias - biasIntegral);
  const spreadIntegral = trunc(spread), spreadFractional = f(spread - spreadIntegral);
  const cell = (biasIntegral * 10) + spreadIntegral;
  let offset = 0;
  if (uniform <= f(0.05)) { offset = 129; uniform = f(uniform * 20); }
  else if (uniform >= f(0.95)) { offset = 258; uniform = f(f(uniform - f(0.95)) * 20); }
  const x1y1 = read(cell, offset, uniform), x2y1 = read(cell + 1, offset, uniform);
  const x1y2 = read(cell + 10, offset, uniform), x2y2 = read(cell + 11, offset, uniform);
  const y1 = f(x1y1 + f(f(x2y1 - x1y1) * spreadFractional));
  const y2 = f(x1y2 + f(f(x2y2 - x1y2) * spreadFractional));
  let y = f(y1 + f(f(y2 - y1) * biasFractional));
  if (flip) y = f(1 - y);
  return y;
}

/** FastBetaDistributionSample of distributions.h. */
export const fastBetaDistributionSample = (uniform) => interpolate(ICDF, f(uniform), 128, FAST_BETA_TABLE * TABLE_LENGTH);

const V = (values) => Float32Array.from(values);
const TWELVE = V([0.0000, 0.0833, 0.1667, 0.2500, 0.3333, 0.4167, 0.5000, 0.5833, 0.6667, 0.7500, 0.8333, 0.9167]);
const RAAG = V([0.0000, 0.0752, 0.1699, 0.2630, 0.3219, 0.4150, 0.4918, 0.5850, 0.6601, 0.7549, 0.8479, 0.9069]);
/** The six preset scales of marbles/settings.cc (MarblesScale.Presets). */
export const SCALES = {
  major: { voltages: TWELVE, weights: [255, 16, 96, 24, 128, 64, 8, 192, 16, 96, 24, 128] },
  minor: { voltages: TWELVE, weights: [255, 16, 96, 128, 8, 64, 4, 192, 96, 16, 128, 16] },
  pentatonic: { voltages: TWELVE, weights: [255, 4, 96, 4, 4, 140, 4, 192, 4, 96, 4, 4] },
  pelog: { voltages: V([0.0000, 0.1275, 0.2625, 0.4600, 0.5883, 0.7067, 0.8817]), weights: [255, 128, 32, 8, 192, 64, 16] },
  bhairav: { voltages: RAAG, weights: [255, 128, 4, 4, 128, 64, 4, 192, 64, 4, 4, 64] },
  shri: { voltages: RAAG, weights: [255, 4, 128, 64, 4, 128, 4, 192, 4, 64, 128, 4] },
};

/** MarblesQuantizer: Quantizer of quantizer.cc, base interval 1 V, no hysteresis feedback. */
export class MarblesQuantizer {
  constructor(scale) {
    const n = scale.voltages.length;
    this.n = n; this.voltage = scale.voltages;
    let second = 0;
    for (let i = 0; i < n; i++) if (scale.weights[i] !== 255 && scale.weights[i] >= second) second = scale.weights[i];
    const thresholds = [0, 16, 32, 64, 128, 192, 255];
    if (second > 192) thresholds[5] = second;
    this.levels = thresholds.map((threshold) => {
      let bitmask = 0, first = 0xff, last = 0;
      for (let i = 0; i < n; i++) {
        if (scale.weights[i] >= threshold) { bitmask |= 1 << i; if (first === 0xff) first = i; last = i; }
      }
      return { bitmask, first, last };
    });
    this.levelQuantizer = new HysteresisQuantizer();
  }
  process(value, amount) {
    let level = this.levelQuantizer.process(f(amount), 8);
    let quantized = value;
    if (level > 0) {
      level -= 1;
      const note = value;   // value * 1 / base interval (1)
      let integral = trunc(note), fractional = f(note - integral);
      if (value < 0) { integral -= 1; fractional = f(fractional + 1); }
      const l = this.levels[level];
      let a = f(this.voltage[l.last] - 1), b = f(this.voltage[l.first] + 1), mask = l.bitmask;
      for (let i = 0; i < this.n; i++) {
        if (mask & 1) {
          const v = this.voltage[i];
          if (fractional > v) a = v;
          else { b = v; break; }
        }
        mask >>= 1;
      }
      quantized = fractional < f(f(a + b) * 0.5) ? a : b;
      quantized = f(quantized + f(integral));
    }
    return quantized;
  }
}

export const MODELS = ['coin', 'clusters', 'drums', 'independent', 'divider', 'three-states', 'markov'];
export const MAX_EVENTS = 20000;
const DIVIDER_PATTERNS = [
  [1, 1, 1, 1, 1], [1, 1, 2, 1, 1], [1, 2, 1, 1, 2], [1, 1, 4, 1, 1], [1, 2, 2, 1, 2], [1, 1, 3, 2, 2], [1, 4, 4, 1, 4], [1, 4, 2, 1, 4],
  [1, 2, 3, 2, 2], [1, 1, 8, 1, 1], [1, 1, 3, 1, 1], [1, 3, 1, 1, 3], [1, 1, 5, 4, 4], [1, 2, 5, 4, 4], [1, 1, 6, 1, 1], [1, 3, 2, 1, 3],
  [1, 1, 16, 1, 1],
];
const FIXED_DIVIDER_PATTERNS = [
  [8, 1, 1, 8, 8], [6, 1, 1, 6, 6], [4, 1, 1, 4, 4], [3, 1, 1, 3, 3], [2, 1, 1, 2, 2], [3, 2, 2, 3, 6], [4, 3, 3, 4, 12], [5, 4, 4, 5, 20],
  [1, 1, 1, 1, 1], [4, 5, 5, 4, 20], [3, 4, 4, 3, 12], [2, 2, 3, 2, 6], [1, 2, 2, 1, 2], [1, 3, 3, 1, 3], [1, 4, 4, 1, 4], [1, 6, 6, 1, 6],
  [1, 8, 8, 1, 8],
];
const DRUM_PATTERNS = [
  [1, 0, 0, 0, 2, 0, 0, 0], [0, 0, 1, 0, 2, 0, 0, 0], [1, 0, 1, 0, 2, 0, 0, 0], [0, 0, 1, 0, 2, 0, 0, 2], [1, 0, 1, 0, 2, 0, 1, 0],
  [0, 2, 1, 0, 2, 0, 0, 2], [1, 0, 0, 0, 2, 0, 1, 0], [0, 2, 1, 0, 2, 0, 1, 2], [1, 0, 0, 1, 2, 0, 0, 0], [0, 2, 1, 1, 2, 0, 1, 2],
  [1, 0, 0, 1, 2, 0, 1, 0], [0, 2, 1, 1, 2, 2, 1, 2], [1, 0, 0, 1, 2, 0, 1, 2], [0, 2, 0, 1, 2, 0, 1, 2], [1, 0, 1, 1, 2, 0, 1, 2],
  [2, 0, 1, 2, 0, 1, 2, 0], [1, 2, 1, 1, 2, 0, 1, 2], [2, 0, 1, 2, 0, 1, 2, 2],
];

/** MarblesGenerator.DejaVuOfKnob: the dead band of marbles.cc around the middle of the knob. */
export function dejaVuOfKnob(knob) {
  knob = f(knob);
  if (knob < f(0.47)) return f(knob * f(1.06382978723));
  return knob > f(0.53) ? f(0.5 + f(f(knob - f(0.53)) * f(1.06382978723))) : 0.5;
}

/** TGenerator at the step level (MarblesGenerator.TSection). */
class TSection {
  constructor(s, stream) {
    this.s = s;
    this.sequence = new MarblesSequence(stream);
    this.biasQuantizer = new HysteresisQuantizer2();
    this.biasQuantizer.init(17, 0.1, false);
    this.sequence.setDejaVu(s.tDejaVu);
    this.sequence.setLength(s.length);
    this.streak = new Int32Array(16); this.history = new Int32Array(16); this.mustComplete = [false, false];
    this.vector = new Float32Array(6);
    this.historyPtr = 0; this.drumStep = 0; this.drumIndex = 0; this.dividerLength = 0; this.jitterMultiplier = 1; this.phaseDifference = 0;
    this.patternEnd = 0;
  }
  reset(pulses) {
    this.sequence.reset();
    this.dividerLength = 0;
    this.drumStep = 8;
    if (this.s.model !== 'divider') { this.sequence.nextVector(this.vector); this.configure(-1, pulses); }
  }
  step(tick, pulses) {
    const s = this.s;
    this.sequence.nextVector(this.vector);
    const jitterAmount = f(f(f(f(s.jitter * s.jitter) * s.jitter) * s.jitter) * 36);
    const x = fastBetaDistributionSample(this.vector[5]);
    let multiplier = semitonesToRatio(f(f(f(x * 2) - 1) * jitterAmount));
    const pd = this.phaseDifference;
    multiplier = f(multiplier * (pd > 0 ? f(1 + pd) : f(1 / f(1 - pd))));
    this.jitterMultiplier = multiplier;
    this.configure(tick, pulses);
    const duration = f(1 / this.jitterMultiplier);
    this.phaseDifference = f(this.phaseDifference + f(duration - 1));
    return duration;
  }
  configure(tick, pulses) {
    const model = this.s.model;
    if (model === 'coin') this.schedule(tick, pulses, this.complementary());
    else if (model === 'independent') this.schedule(tick, pulses, this.independent());
    else if (model === 'three-states') this.schedule(tick, pulses, this.threeStates());
    else if (model === 'drums') this.schedule(tick, pulses, this.drums());
    else if (model === 'markov') this.schedule(tick, pulses, this.markov());
    else this.divide(tick, pulses);
    if (tick >= 0) pulses.push([1, tick, 0, 1]);
  }
  schedule(tick, pulses, bitmask) {
    for (let i = 0; i < 2; i++) {
      if (this.mustComplete[i]) pulses.push([i === 0 ? 0 : 2, tick, 0, 1]);
      this.mustComplete[i] = (bitmask & (1 << i)) !== 0;
    }
  }
  complementary() {
    let bitmask = 0;
    for (let i = 0; i < 2; i++) if ((this.vector[2] > this.s.tBias) !== ((i & 1) !== 0)) bitmask |= 1 << i;
    return bitmask;
  }
  independent() {
    let bitmask = 0;
    for (let i = 0; i < 2; i++) if ((this.vector[2 + i] > this.s.tBias) !== ((i & 1) !== 0)) bitmask |= 1 << i;
    return bitmask;
  }
  threeStates() {
    const bias = this.s.tBias, pNone = f(0.75 - Math.abs(f(bias - 0.5)));
    const threshold = f(pNone + f(f(1 - pNone) * f(0.25 + f(bias * 0.5))));
    let bitmask = 0;
    for (let i = 0; i < 2; i++) {
      const u = this.vector[2];
      if (u > pNone && ((u > threshold) !== ((i & 1) !== 0))) bitmask |= 1 << i;
    }
    return bitmask;
  }
  drums() {
    const bias = this.s.tBias;
    if (++this.drumStep >= 8) {
      this.drumStep = 0;
      const u = f(f(this.vector[2] * 2) * Math.abs(f(bias - 0.5)));
      this.drumIndex = trunc(f(18 * u));
      if (bias <= 0.5) this.drumIndex -= this.drumIndex % 2;
    }
    return DRUM_PATTERNS[this.drumIndex][this.drumStep];
  }
  markov() {
    const h = this.history, b = f(f(1.5 * this.s.tBias) - 0.5);
    h[this.historyPtr] = 0;
    const p = this.historyPtr;
    let bitmask = 0;
    for (let i = 0; i < 2; i++) {
      const mask = 1 << i;
      const periodic = (h[(p + 8) % 16] & mask) !== 0, simultaneous = (h[(p + 8) % 16] & ~mask) !== 0;
      const dense = (h[(p + 1) % 16] & mask) !== 0, alternate = (h[(p + 4) % 16] & ~mask) !== 0;
      let logit = -1.5;
      logit = f(logit + (this.streak[i] > 24 ? 10 : 0));
      logit = f(logit + f(f(8 * Math.abs(b)) * (periodic ? b : -b)));
      logit = f(logit - f(2 * (simultaneous ? b : -b)));
      logit = f(logit - (dense ? b : 0));
      logit = f(logit + (alternate ? b : 0));
      logit = constrain(logit, -10, 10);
      const probability = LOGIT[trunc(f(f(logit * f(12.8)) + 128))];
      let state = this.vector[2 + i] < probability;
      if (this.sequence.dejaVu >= this.vector[4]) state = (h[(p + this.sequence.length) % 16] & mask) !== 0;
      if (state) { bitmask |= mask; this.streak[i] = 0; } else this.streak[i]++;
    }
    h[p] |= bitmask;
    this.historyPtr = (p + 15) % 16;
    return bitmask;
  }
  divide(tick, pulses) {
    if (--this.dividerLength > 0) return;
    const bias = this.s.tBias;
    let pattern;
    if (this.s.model === 'divider') pattern = FIXED_DIVIDER_PATTERNS[this.biasQuantizer.process(bias)];
    else {
      const strength = f(Math.abs(f(bias - 0.5)) * 2);
      let u = this.vector[2];
      u = f(u * f(u + f(f(strength * strength) * f(1 - u))));
      u = f(u * strength);
      pattern = DIVIDER_PATTERNS[trunc(f(u * 17))];
      if (bias < 0.5) pattern = [pattern[2], pattern[3], pattern[0], pattern[1], pattern[4]];
    }
    const length = pattern[4];
    for (let i = 0; i < 2; i++) {
      const rp = pattern[2 * i], rq = pattern[(2 * i) + 1];
      for (let j = 0; j * rq < length * rp; j++) pulses.push([i === 0 ? 0 : 2, tick, j * rq / rp, rq / rp]);
    }
    this.dividerLength = length;
    this.patternEnd = tick + length;
  }
}

/** OutputChannel of output_channel.cc (MarblesGenerator.XChannel). */
class XChannel {
  constructor(s, stream) {
    this.sequence = new MarblesSequence(stream);
    this.quantizer = new MarblesQuantizer(s.scale);
    this.spread = f(0.5 + f(f(s.spread - 0.5) * 1));
    this.bias = f(0.5 + f(f(s.xBias - 0.5) * 1));
    this.steps = f(0.5 + f(f(s.steps - 0.5) * 1));
    [this.scale, this.offset] = s.range === 'positive' ? [5, 0] : s.range === 'full' ? [10, -5] : [2, 0];
    this.sequence.setLength(s.length);
    this.sequence.setDejaVu(s.xDejaVu);
    this.sequence.reset();
  }
  next() {
    const u = this.sequence.nextValue(), spread = this.spread, bias = this.bias;
    const degenerate = constrain(f(1.25 - f(spread * 25)), 0, 1), bernoulli = constrain(f(f(spread * 25) - 23.75), 0, 1);
    let value = betaDistributionSample(u, spread, bias);
    const bernoulliValue = u >= f(1 - bias) ? f(0.999999) : 0;
    value = f(value + f(degenerate * f(bias - value)));
    value = f(value + f(bernoulli * f(bernoulliValue - value)));
    const voltage = f(f(value * this.scale) + this.offset);
    return [voltage, this.quantizer.process(voltage, f(f(2 * this.steps) - 1))];
  }
}

/**
 * MarblesGenerator.Run: the pulses of the channels asked for (0: t1/X1, 1: t2/X2, 2: t3/X3) over `steps` clock steps, channel by channel, each
 * { channel, position, spacing, voltage, quantized, pitch }. settings: { model, tBias, jitter, tDejaVu, xDejaVu, length, spread, xBias, steps,
 * scale: SCALES entry, range }, the knobs as floats from 0 to 1. durationsOut gets the length of every step from the reset step on.
 */
export function runMarbles(settings, seeds, steps, channels, durationsOut = null) {
  const s = { ...settings, tBias: f(settings.tBias), jitter: f(settings.jitter), tDejaVu: f(settings.tDejaVu), xDejaVu: f(settings.xDejaVu),
    spread: f(settings.spread), xBias: f(settings.xBias), steps: f(settings.steps) };
  const pulses = [], durations = [1];
  const t = new TSection(s, new MarblesRandomStream(seeds[0]));
  t.reset(pulses);
  let start = 0;
  for (let tick = 0; start < steps || tick < t.patternEnd; tick++) {
    const duration = t.step(tick, pulses);
    durations.push(duration);
    start += duration;
    if (tick > steps + 64 && start >= steps) break;
  }
  if (durationsOut) durationsOut.push(...durations);
  const starts = new Float64Array(durations.length + 1);
  starts[0] = -1;
  for (let i = 0; i < durations.length; i++) starts[i + 1] = starts[i] + durations[i];
  const events = [];
  for (let channel = 0; channel < 3; channel++) {
    if (!channels[channel]) continue;
    const x = new XChannel(s, new MarblesRandomStream(seeds[channel + 1]));
    for (const [c, tick, offset, spacing] of pulses) {
      if (c !== channel) continue;
      const whole = Math.floor(offset), at = tick + whole + 1;
      if (at + 1 >= starts.length) break;
      const position = starts[at] + ((offset - whole) * (starts[at + 1] - starts[at]));
      if (tick === -1 && offset === 0) continue;
      const [voltage, quantized] = x.next();
      if (position < 0) continue;
      if (position >= steps || events.length >= MAX_EVENTS) break;
      events.push({ channel, position, step: tick + whole, fraction: offset - whole, spacing, voltage, quantized, pitch: s.steps >= 0.5 ? quantized : voltage });
    }
  }
  return events;
}
