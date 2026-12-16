// Twin of src/Ample.Audio/Mutable/Elements/ElementsEnvelope.cs, ElementsExciter.cs and ElementsTube.cs (Elements by Emilie Gillet, MIT): the
// envelope, the bow, blow and strike exciters and the tube of the modal block. Float32 steps as the C# code, so the same bits.
import { f, Svf, LP, semitonesToRatio, semitonesToRatioCore, STM, StmRandom } from './macro-stmlib.mjs';
import * as T from './modal-tables.mjs';

export const RISING = 1, FALLING = 2, GATE = 4;
export const GRANULAR = 0, SAMPLE_PLAYER = 1, MALLET = 2, PLECTRUM = 3, PARTICLES = 4, FLOW = 5, NOISE = 6;

/** C# (int) of a float or double (.NET 9 saturates; NaN is 0). */
export function toInt(x) {
  if (Number.isNaN(x)) return 0;
  if (x >= 2147483647) return 2147483647;
  if (x <= -2147483648) return -2147483648;
  return Math.trunc(x);
}
/** C# (uint) of a float or double (.NET 9 saturates; NaN and negatives are 0). */
export function toUint(x) {
  if (!(x > 0)) return 0;
  if (x >= 4294967295) return 4294967295;
  return Math.trunc(x) >>> 0;
}
export const clampF = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
// toUint and toInt of CAST[0], the same steps: the live block passes no number into a call (#2744: such a number is a box when V8 does not inline
// the call); the results it asks for are small integers
const CAST = new Float64Array(1);
function toUintCast() { const x = CAST[0]; if (!(x > 0)) return 0; if (x >= 4294967295) return 4294967295; return Math.trunc(x) >>> 0; }
function toIntCast() {
  const x = CAST[0];
  if (Number.isNaN(x)) return 0;
  if (x >= 2147483647) return 2147483647;
  if (x <= -2147483648) return -2147483648;
  return Math.trunc(x);
}

let samples = null;
/** Sets smp_sample_data and smp_noise_sample from the bytes of ModalSamples.bin (little-endian int16, the data then the noise). */
export function setSamples(bytes) {
  const all = new Int16Array(bytes.byteLength >> 1), view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  for (let i = 0; i < all.length; i++) all[i] = view.getInt16(2 * i, true);
  if (all.length !== 128013 + 40963) throw new Error('ModalSamples.bin: not the samples of the modal block');
  samples = { data: all.subarray(0, 128013), noise: all.subarray(128013) };
  return samples;
}
/** Node: reads src/Ample.Audio/Instruments/ModalSamples.bin from the repository. */
export async function loadNodeSamples() {
  if (samples) return samples;
  const { readFileSync } = await import('node:fs');
  return setSamples(new Uint8Array(readFileSync(new URL('../../src/Ample.Audio/Instruments/ModalSamples.bin', import.meta.url))));
}
function sampleTables() {
  if (!samples) throw new Error('modal: the samples are not loaded (setSamples or loadNodeSamples first)');
  return samples;
}

function interpolate8(table, index) {
  index = f(index * 256);
  const integral = toInt(index), fractional = f(index - integral);
  const a = table[integral], b = table[integral + 1];
  return f(a + f(f(b - a) * fractional));
}

export class Envelope {
  constructor() {
    this.level = new Float32Array(6); this.time = new Float32Array(6); this.shape = new Int32Array(6);
    this.segment = 0; this.startValue = 0; this.value = 0; this.phase = 0; this.segments = 0; this.sustainPoint = 0;
    this.loopStart = 0; this.loopEnd = 0; this.hardReset = false;
  }
  init() {
    this.setAdsr(0, f(0.25), f(0.25), 0.5);
    this.segment = this.segments; this.phase = 0; this.startValue = 0; this.value = 0; this.hardReset = false;
  }
  setAdsr(attack, decay, sustain, release) {
    this.segments = 3; this.sustainPoint = 2;
    this.level[0] = 0; this.level[1] = 1; this.level[2] = sustain; this.level[3] = 0;
    this.time[0] = attack; this.time[1] = decay; this.time[2] = release;
    this.shape[0] = 2; this.shape[1] = 1; this.shape[2] = 1;
    this.loopStart = this.loopEnd = 0;
  }
  process(flags) { this.step(flags); return this.value; }
  // process without the return (a number given back from a call that is not inlined is a box, #2744): the new value is in this.value
  step(flags) {
    if (flags & RISING) {
      this.startValue = this.segment === this.segments || this.hardReset ? this.level[0] : this.value;
      this.segment = 0; this.phase = 0;
    } else if ((flags & FALLING) && this.sustainPoint !== 0) {
      this.startValue = this.value; this.segment = this.sustainPoint; this.phase = 0;
    } else if (this.phase >= 1) {
      this.startValue = this.level[this.segment + 1];
      ++this.segment; this.phase = 0;
      if (this.segment === this.loopEnd) this.segment = this.loopStart;
    }
    const done = this.segment === this.segments;
    const sustained = this.sustainPoint !== 0 && this.segment === this.sustainPoint && (flags & GATE) !== 0;
    let phaseIncrement = 0;
    if (!sustained && !done) phaseIncrement = interpolate8(T.envIncrements, this.time[this.segment]);
    const s = this.shape[this.segment], table = s === 1 ? T.envExpo : s === 2 ? T.envQuartic : T.envLinear;
    const t = interpolate8(table, this.phase);
    this.phase = f(this.phase + phaseIncrement);
    this.value = f(this.startValue + f(f(this.level[this.segment + 1] - this.startValue) * t));
  }
}

const RESTART_PROBABILITY = toUint(f(f(0.01) * 4294967296));
const UP_PROBABILITY = toUint(f(f(0.7) * 4294967296));
const DOWN_PROBABILITY = toUint(f(f(0.3) * 4294967296));
const pulseAmplitude = (cutoff) => T.approxSvfGain[toUint(f(cutoff * 256))];

export class Exciter {
  /** @param {StmRandom} random */
  constructor(random) {
    this.random = random; this.lp = new Svf();
    this.model = MALLET; this.parameter = 0; this.timbre = 0; this.dampState = 0; this.particleState = 0; this.particleRange = 0;
    this.damping = 0; this.signature = 0; this.phase = 0; this.delay = 0; this.plectrumDelay = 0;
  }
  init() {
    this.model = MALLET; this.parameter = 0; this.timbre = f(0.99);
    this.lp.init();
    this.dampState = 0; this.delay = 0; this.plectrumDelay = 0; this.particleState = 0.5; this.particleRange = 0; this.damping = 0;
    this.signature = 0; this.phase = 0;
  }
  setMeta(meta, first, last) {
    meta = f(meta * (last - first + 1));
    const integral = toInt(meta);
    this.parameter = f(meta - integral);
    this.model = first + integral;
    if (this.model > NOISE) this.model = NOISE;
  }
  process(flags, output) {
    this.damping = 0;
    switch (this.model) {
      case GRANULAR: this.granular(output); break;
      case SAMPLE_PLAYER: this.samplePlayer(flags, output); break;
      case MALLET: this.mallet(flags, output); break;
      case PLECTRUM: this.plectrum(flags, output); break;
      case PARTICLES: this.particles(flags, output); break;
      case FLOW: this.flow(flags, output); break;
      default: this.noise(output); break;
    }
    if (this.model !== GRANULAR && this.model !== SAMPLE_PLAYER) {
      const cutoffIndex = toUint(f(this.timbre * 256));
      if (this.model === NOISE) this.lp.setGR(T.approxSvfG[cutoffIndex], T.approxSvfR[toUint(f(this.parameter * 256))]);
      else this.lp.setGRH(T.approxSvfG[cutoffIndex], 2, T.approxSvfH[cutoffIndex]);
      this.lp.processBuffer(LP, output, output);
    }
  }
  granular(output) {
    CAST[0] = f(this.parameter * 32767);
    const restartPoint = (toUintCast() << 17) >>> 0;
    STM[0] = f(f(72 * this.timbre) - 60); semitonesToRatioCore();   // semitonesToRatio on the register
    CAST[0] = f(131072 * STM[0]);
    const phaseIncrement = toUintCast();
    CAST[0] = f(this.signature * 8192);
    const noise = sampleTables().noise, base = toIntCast();
    let p = this.phase;
    for (let i = 0; i < output.length; i++) {
      const integral = p >>> 17, fractional = f((p & 0x1ffff) / 131072);
      const a = noise[base + integral], b = noise[base + integral + 1];
      output[i] = f(f(a + f(f(b - a) * fractional)) / 32768);
      p = (p + phaseIncrement) >>> 0;
      if ((this.random.nextWord(), this.random.state) < RESTART_PROBABILITY) p = restartPoint;
    }
    this.phase = p;
    this.damping = 0;
  }
  samplePlayer(flags, output) {
    const index = f(f(1 - this.parameter) * 8);
    let indexIntegral = toInt(index), indexFractional = f(index - indexIntegral);
    if (indexIntegral === 8) { indexIntegral = 7; indexFractional = 1; }
    const bounds = T.sampleBoundaries, data = sampleTables().data;
    const offset1 = bounds[indexIntegral], offset2 = bounds[indexIntegral + 1];
    const length1 = (offset2 - offset1 - 1) >>> 0, length2 = (bounds[indexIntegral + 2] - offset2 - 1) >>> 0;
    const phaseIncrement = toUint(f(65536 * semitonesToRatio(f(f(f(72 * this.timbre) - 36) + 7))));
    let damp = this.dampState, p = this.phase;
    if (flags & RISING) { damp = 0; p = 0; }
    if ((flags & GATE) === 0) damp = f(1 - f(f(0.95) * f(1 - damp)));
    for (let i = 0; i < output.length; i++) {
      const integral = p >>> 16, fractional = f((p & 0xffff) / 65536);
      let sample1 = 0, sample2 = 0, step = false;
      if (integral < length1) {
        const a = data[offset1 + integral], b = data[offset1 + integral + 1];
        sample1 = f(a + f(f(b - a) * fractional)); step = true;
      }
      if (integral < length2) {
        const a = data[offset2 + integral], b = data[offset2 + integral + 1];
        sample2 = f(a + f(f(b - a) * fractional)); step = true;
      }
      if (step) p = (p + phaseIncrement) >>> 0;
      output[i] = f(f(sample1 + f(f(sample2 - sample1) * indexFractional)) / 65536);
    }
    this.phase = p;
    this.damping = f(damp * (this.parameter >= f(0.8) ? f(f(this.parameter * 5) - 4) : 0));
    this.dampState = damp;
  }
  mallet(flags, output) {
    output.fill(0);
    if (flags & RISING) { this.dampState = 0; output[0] = pulseAmplitude(this.timbre); }
    if ((flags & GATE) === 0) this.dampState = f(1 - f(f(0.95) * f(1 - this.dampState)));
    this.damping = f(this.dampState * f(1 - this.parameter));
  }
  plectrum(flags, output) {
    const amplitude = pulseAmplitude(this.timbre);
    let damp = this.dampState, impulse = 0;
    if (flags & RISING) {
      impulse = f(-amplitude * f(f(0.05) + f(this.signature * f(0.2))));
      this.plectrumDelay = (toUint(f(f(4096 * this.parameter) * this.parameter)) + 64) >>> 0;
    }
    for (let i = 0; i < output.length; i++) {
      if (this.plectrumDelay !== 0) {
        --this.plectrumDelay;
        if (this.plectrumDelay === 0) impulse = amplitude;
        damp = f(1 - f(f(0.997) * f(1 - damp)));
      } else {
        damp = f(f(0.9) * damp);
      }
      output[i] = impulse;
      impulse = 0;
    }
    this.damping = f(damp * 0.5);
    this.dampState = damp;
  }
  particles(flags, output) {
    if (flags & RISING) {
      this.particleState = (this.random.nextFloat(), this.random.float);
      this.particleState = f(1 - f(f(f(0.6) * this.particleState) * this.particleState));
      this.delay = 0;
      this.particleRange = 1;
    }
    output.fill(0);
    if ((flags & GATE) === 0) return;
    const amplitude = pulseAmplitude(this.timbre);
    for (let i = 0; i < output.length; i++) {
      if (this.delay === 0) {
        let amount = (this.random.nextFloat(), this.random.float);
        amount = f(f(1.05) + f(f(0.5 * amount) * amount));
        if ((this.random.nextWord(), this.random.state) > UP_PROBABILITY) {
          this.particleState = f(this.particleState * amount);
          if (this.particleState >= f(this.particleRange + 0.25)) this.particleState = f(this.particleRange + 0.25);
        } else if ((this.random.nextWord(), this.random.state) < DOWN_PROBABILITY) {
          this.particleState = f(this.particleState / amount);
          if (this.particleState <= f(0.02)) this.particleState = f(0.02);
        }
        this.delay = toUint(f(f(this.particleState * f(0.15)) * 32000));
        let gain = f(1 - this.particleRange);
        gain = f(gain * gain);
        output[i] = f(f(this.particleState * amplitude) * f(1 - gain));
        const decayFactor = f(1 - this.parameter);
        this.particleRange = f(this.particleRange * f(1 - f(f(decayFactor * decayFactor) * 0.5)));
      } else {
        --this.delay;
      }
    }
  }
  flow(flags, output) {
    const p = this.parameter, scale = f(f(f(p * p) * p) * p);
    const threshold = f(f(0.0001) + f(scale * 0.125));
    if (flags & RISING) this.particleState = 0.5;
    for (let i = 0; i < output.length; i++) {
      const sample = (this.random.nextFloat(), this.random.float);
      if (sample < threshold) this.particleState = -this.particleState;
      output[i] = f(this.particleState + f(f(f(sample - 0.5) - this.particleState) * scale));
    }
  }
  noise(output) {
    for (let i = 0; i < output.length; i++) output[i] = f((this.random.nextFloat(), this.random.float) - 0.5);
  }
}

const TUBE_SIZE = 2048;
export class Tube {
  constructor() { this.delayLine = new Float32Array(TUBE_SIZE); this.delayPtr = 0; this.zeroState = 0; this.poleState = 0; this.inputs = new Float64Array(5); }
  init() { this.zeroState = 0; this.poleState = 0; this.delayPtr = 0; }
  process(frequency, envelope, damping, timbre, io, gain) {
    const i = this.inputs;
    i[0] = frequency; i[1] = envelope; i[2] = damping; i[3] = timbre; i[4] = gain;
    this.run(io);
  }
  // process with its numbers in this.inputs [frequency, envelope, damping, timbre, gain], so none goes into a call in a box (#2744)
  run(io) {
    const inputs = this.inputs, frequency = inputs[0], timbre = inputs[3], gain = inputs[4];
    let envelope = inputs[1], damping = inputs[2];
    let delay = f(1 / frequency);
    while (delay >= TUBE_SIZE) delay = f(delay * 0.5);
    const delayIntegral = toInt(delay), delayFractional = f(delay - delayIntegral);
    if (envelope >= 1) envelope = 1;
    damping = f(f(3.6) - f(damping * f(1.8)));
    let lpf = f(frequency * f(1 + f(f(timbre * timbre) * 256)));
    if (lpf >= f(0.995)) lpf = f(0.995);
    let d = this.delayPtr;
    const line = this.delayLine;
    for (let i = 0; i < io.length; i++) {
      const breath = f(f(io[i] * damping) + f(0.8));
      const a = line[(d + delayIntegral) % TUBE_SIZE], b = line[(d + delayIntegral + 1) % TUBE_SIZE];
      const input = f(a + f(f(b - a) * delayFractional));
      const pressureDelta = f(f(f(-0.95) * f(f(input * envelope) + this.zeroState)) - breath);
      this.zeroState = input;
      const reed = f(f(pressureDelta * f(-0.2)) + f(0.8));
      let output = f(f(pressureDelta * reed) + breath);
      output = clampF(output, -5, 5);
      line[d] = f(output * 0.5);
      --d;
      if (d < 0) d = TUBE_SIZE - 1;
      this.poleState = f(this.poleState + f(lpf * f(output - this.poleState)));
      io[i] = f(io[i] + f(f(gain * envelope) * this.poleState));
    }
    this.delayPtr = d;
  }
}

export { StmRandom };
