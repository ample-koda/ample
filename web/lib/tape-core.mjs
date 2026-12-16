// Twin of ToTape9Core and TapeDustCore (src/Ample.Audio/Engine/ExtraTape.cs), sample for sample: the Airwindows ToTape9 and TapeDust (MIT, Chris Johnson).
// Input gain, Dubly encode, flutter, bias, hysteresis, TapeHack2, head bump, Dubly decode, output gain and ClipOnly3; pow, sin, tan and log from
// engine-math.mjs as the engine takes them from EngineMath, so the doubles are the build's. @ample:tape
import { REGISTER, logCore, pow, sinCosCore, tan } from './engine-math.mjs';
import { GridScratch, gridClipped } from './sample-grid.mjs';
import { floatAll } from './float-all.mjs';

const PHI = 1.618033988749894848204586, TWO_PI = Math.PI * 2, UINT32_MAX = 4294967295;
const f32 = Math.fround;
/** The fixed start values of the plugin's two random generators (the plugin takes rand()). */
export const SEED_LEFT = 0x9E3779B9, SEED_RIGHT = 0x7F4A7C15, DUST_SEED = 0x2545F491;
/** The knobs in the plugin's order with their template defaults in percent (TapeRenderer.Knobs). */
export const TAPE_KNOBS = [['input', 50], ['tilt', 50], ['shape', 50], ['flutter', 50], ['flutter-speed', 50], ['bias', 50], ['head-bump', 50],
  ['head-frequency', 50], ['output', 50]];

/** xorshift32 as the plugin does it on its uint32 (a number 0 .. 2^32-1). */
export function xorshift(v) {
  v = (v ^ (v << 13)) >>> 0;
  v = (v ^ (v >>> 17)) >>> 0;
  return (v ^ (v << 5)) >>> 0;
}

// xorshift on state[i] in place: a uint32 above 2^30 is a boxed number when a call returns it, a Uint32Array holds it as it is (#2744)
function xorshiftAt(state, i) {
  let v = state[i];
  v ^= v << 13; v ^= v >>> 17; v ^= v << 5;
  state[i] = v;
}

/** A percent text as the engine reads it: the leading number, clamped to 0..100, as 0..1 (Unit in TapeRenderer). */
export function unit(value, fallback) {
  const match = /^[-+]?(?:\d+\.?\d*|\.\d+)/.exec(String(value ?? '').trim().replace(/^"|"$/g, ''));
  const parsed = match ? Number.parseFloat(match[0]) : fallback;
  return Math.min(100, Math.max(0, Number.isFinite(parsed) ? parsed : fallback)) / 100;
}

/** The nine knobs (0..1) and the dust of a block's parameters; a missing value is the template default. */
export function tapeSettings(params = {}) {
  return { knobs: TAPE_KNOBS.map(([name, fallback]) => unit(params[name], fallback)), dust: unit(params.dust, 0) };
}

const ring = () => [new Float64Array(33), new Float64Array(17), new Float64Array(9), new Float64Array(5), new Float64Array(3)];
const SIZES = [32, 16, 8, 4, 2];
// the values a knob sets (the rest is state, which a retune keeps)
const RETUNED = ['inputGain', 'dublyAmount', 'outlyAmount', 'iirEncFreq', 'iirDecFreq', 'flutDepth', 'flutFrequency', 'bias', 'underBias', 'gslew',
  'headBumpDrive', 'headBumpMix', 'hdbA', 'hdbB', 'outputGain'];

export class ToTape9Core {
  constructor(sampleRate, knobs) {
    const [a, b, c, dd, e, ff, g, h, i] = knobs.map(f32);
    let overallscale = 1.0;
    overallscale /= 44100.0;
    overallscale *= sampleRate;
    this.overallscale = overallscale;
    this.sampleRate = sampleRate;
    this.spacing = Math.min(16, Math.max(1, Math.floor(overallscale)));
    this.slewsing = Math.min(32, Math.max(2, Math.floor(overallscale * 2.0)));
    this.inputGain = pow(a * 2.0, 2.0);
    this.dublyAmount = b * 2.0;
    this.outlyAmount = Math.max(-1.0, (1.0 - b) * -2.0);
    this.iirEncFreq = (1.0 - c) / overallscale;
    this.iirDecFreq = c / overallscale;
    this.flutDepth = Math.min(498.0, pow(dd, 6) * overallscale * 50);
    this.flutFrequency = 0.02 * pow(e, 3) / overallscale;
    this.bias = (ff * 2.0) - 1.0;
    this.underBias = pow(Math.abs(this.bias), 4) * 0.25 / overallscale;
    let overBias = pow(1.0 - this.bias, 3) / overallscale;
    if (this.bias > 0.0) this.underBias = 0.0;
    if (this.bias < 0.0) overBias = 1.0 / overallscale;
    this.gslew = new Float64Array(27);
    for (let t = 8; t >= 0; t--) { this.gslew[t * 3 + 2] = overBias; overBias *= PHI; }
    this.headBumpDrive = g * 0.1 / overallscale;
    this.headBumpMix = g * 0.5;
    const freq = (f32(h * h) * 175.0 + 25.0) / sampleRate;
    this.hdbA = bandpass(freq);
    this.hdbB = bandpass(freq * 0.9375);
    this.outputGain = i * 2.0;
    this.iirEnc = [0, 0]; this.iirDec = [0, 0]; this.compEnc = [1, 1]; this.compDec = [1, 1]; this.avgEnc = [0, 0]; this.avgDec = [0, 0];
    this.d = [new Float64Array(1002), new Float64Array(1002)];
    this.sweep = [Math.PI, Math.PI]; this.nextmax = [0.5, 0.5]; this.fpd = Uint32Array.of(SEED_LEFT, SEED_RIGHT); this.gcount = 0;
    this.hysteresis = [0, 0]; this.headBump = [0, 0]; this.lastDark = [0, 0];
    this.stateA = [[0, 0], [0, 0]]; this.stateB = [[0, 0], [0, 0]];
    this.avg = [ring(), ring()]; this.post = [ring(), ring()]; this.avgPos = 0;
    this.lastSample = [0, 0]; this.wasPos = [false, false]; this.wasNeg = [false, false];
    this.intermediate = [new Float64Array(17), new Float64Array(17)]; this.slew = [new Float64Array(33), new Float64Array(33)];
    this.out = [0, 0]; this.slewNow = [0, 0]; this.bumpNow = [0, 0];
    this.inputs = new Float64Array(2);   // the frame in for run(): the worklet passes no number per frame (#2744)
    this.darkNow = new Float64Array(1);
  }

  /** New knobs at the same rate, every state kept (ToTape9Core.Retune of the engine's twin). */
  retune(knobs) {
    const fresh = new ToTape9Core(this.sampleRate, knobs);
    for (const name of RETUNED) this[name] = fresh[name];
    return this;
  }

  /** One frame in (full scale 1.0), one frame out; the array is reused by the next call. */
  next(inLeft, inRight) { this.inputs[0] = inLeft; this.inputs[1] = inRight; return this.run(); }

  /** next() with the frame in this.inputs. The stages write into x and return nothing: a double returned or passed is boxed (#2744). */
  run() {
    const x = this.out;
    x[0] = this.inputs[0]; x[1] = this.inputs[1];
    if (this.inputGain !== 1.0) { x[0] *= this.inputGain; x[1] *= this.inputGain; }
    for (let c = 0; c < 2; c++) dubly(this, x, c, true);
    if (this.flutDepth > 0.0) this.flutter(x);
    if (Math.abs(this.bias) > 0.001) this.biasStage(x);
    for (let c = 0; c < 2; c++) {
      const apply = (1.0 - Math.abs(x[c])) * (1.0 - Math.abs(x[c])) * 0.012;
      this.hysteresis[c] = Math.max(Math.min(this.hysteresis[c] + (x[c] * Math.abs(x[c])), 0.011449), -0.011449) * 0.999;
      x[c] += this.hysteresis[c] * apply;
    }
    if (this.avgPos > 31) this.avgPos = 0;
    const avgSlew = this.slewNow;
    for (let c = 0; c < 2; c++) {
      this.average(this.avg[c], x, c);
      const dark = this.darkNow[0];
      let s = Math.min(Math.abs(this.lastDark[c] - x[c]) * 0.12 * this.overallscale, 1.0);
      s = 1.0 - (1.0 - (s * 1.0) - s);
      avgSlew[c] = s;
      x[c] = (x[c] * (1.0 - s)) + (dark * s);
      this.lastDark[c] = dark;
    }
    for (let c = 0; c < 2; c++) tapeHack(x, c);
    if (this.avgPos > 31) this.avgPos = 0;
    this.average(this.post[0], x, 0);
    const darkL = this.darkNow[0];
    this.average(this.post[1], x, 1);
    const darkR = this.darkNow[0];
    this.avgPos++;
    x[0] = (x[0] * (1.0 - avgSlew[0])) + (darkL * avgSlew[0]);
    x[1] = (x[1] * (1.0 - avgSlew[1])) + (darkR * avgSlew[1]);
    const bump = this.bumpNow;
    bump[0] = 0; bump[1] = 0;
    if (this.headBumpMix > 0.0) {
      for (let c = 0; c < 2; c++) {
        this.headBump[c] += x[c] * this.headBumpDrive;
        this.headBump[c] -= this.headBump[c] * this.headBump[c] * this.headBump[c] * (0.0618 / Math.sqrt(this.overallscale));
      }
      for (let c = 0; c < 2; c++) {
        const A = this.hdbA, B = this.hdbB, sa = this.stateA[c], sb = this.stateB[c], hb = this.headBump[c];
        const biq = (hb * A.a0) + sa[0];
        sa[0] = (hb * A.a1) - (biq * A.b1) + sa[1];
        sa[1] = (hb * A.a2) - (biq * A.b2);
        bump[c] = (biq * B.a0) + sb[0];
        sb[0] = (biq * B.a1) - (bump[c] * B.b1) + sb[1];
        sb[1] = (biq * B.a2) - (bump[c] * B.b2);
      }
    }
    for (let c = 0; c < 2; c++) x[c] += bump[c] * this.headBumpMix;
    for (let c = 0; c < 2; c++) dubly(this, x, c, false);
    if (this.outputGain !== 1.0) { x[0] *= this.outputGain; x[1] *= this.outputGain; }
    for (let c = 0; c < 2; c++) this.clipOnly3(c, x);
    // the plugin moves both generators on at the end of every frame (its dither, which is off in the double path)
    xorshiftAt(this.fpd, 0); xorshiftAt(this.fpd, 1);
    return x;
  }

  flutter(x) {
    if (this.gcount < 0 || this.gcount > 999) this.gcount = 999;
    for (let c = 0; c < 2; c++) {
      const other = 1 - c, line = this.d[c];
      line[this.gcount] = x[c];
      let count = this.gcount;
      REGISTER[0] = this.sweep[c]; sinCosCore();   // sin through the core: no number passed or returned (#2744)
      const offset = this.flutDepth + (this.flutDepth * REGISTER[0]);
      this.sweep[c] += this.nextmax[c] * this.flutFrequency;
      if (this.sweep[c] > TWO_PI) {
        this.sweep[c] -= TWO_PI;
        const flutA = 0.24 + (this.fpd[c] / UINT32_MAX * 0.74);
        xorshiftAt(this.fpd, c);
        const flutB = 0.24 + (this.fpd[c] / UINT32_MAX * 0.74);
        REGISTER[0] = this.sweep[other] + this.nextmax[other]; sinCosCore();
        const target = REGISTER[0];
        this.nextmax[c] = Math.abs(flutA - target) < Math.abs(flutB - target) ? flutA : flutB;
      }
      count += Math.floor(offset);
      const fraction = offset - Math.floor(offset);
      x[c] = line[count - (count > 999 ? 1000 : 0)] * (1 - fraction);
      x[c] += line[count + 1 - (count + 1 > 999 ? 1000 : 0)] * fraction;
    }
    this.gcount--;
  }

  biasStage(x) {
    const g = this.gslew;
    for (let k = 0; k < 27; k += 3) {
      if (this.underBias > 0.0) {
        for (let c = 0; c < 2; c++) {
          const stuck = Math.abs(x[c] - (g[k + c] / 0.975)) / this.underBias;
          if (stuck < 1.0) x[c] = (x[c] * stuck) + (g[k + c] / 0.975 * (1.0 - stuck));
        }
      }
      for (let c = 0; c < 2; c++) {
        if (x[c] - g[k + c] > g[k + 2]) x[c] = g[k + c] + g[k + 2];
        if (-(x[c] - g[k + c]) > g[k + 2]) x[c] = g[k + c] - g[k + 2];
        g[k + c] = x[c] * 0.975;
      }
    }
  }

  average(rings, frame, c) {   // the average of frame[c] lands in this.darkNow[0]
    let dark = frame[c];
    for (let s = 0; s < 5; s++) {
      const size = SIZES[s];
      if (this.slewsing <= size - 1) continue;
      rings[s][this.avgPos % size] = dark;
      dark = 0.0;
      for (let k = 0; k < size; k++) dark += rings[s][k];
      dark /= size;
    }
    this.darkNow[0] = dark;
  }

  clipOnly3(c, frame) {   // frame[c] in and out
    let x = frame[c];
    const noise = 1.0 - (this.fpd[c] / UINT32_MAX * 0.076), spacing = this.spacing;
    if (this.wasPos[c]) this.lastSample[c] = x < this.lastSample[c] ? (0.9085097 * noise) + (x * (1.0 - noise)) : 0.94;
    this.wasPos[c] = false;
    if (x > 0.9085097) { this.wasPos[c] = true; x = (0.9085097 * noise) + (this.lastSample[c] * (1.0 - noise)); }
    if (this.wasNeg[c]) this.lastSample[c] = x > this.lastSample[c] ? (-0.9085097 * noise) + (x * (1.0 - noise)) : -0.94;
    this.wasNeg[c] = false;
    if (x < -0.9085097) { this.wasNeg[c] = true; x = (-0.9085097 * noise) + (this.lastSample[c] * (1.0 - noise)); }
    const sl = this.slew[c], inter = this.intermediate[c];
    sl[spacing * 2] = Math.abs(this.lastSample[c] - x);
    for (let k = spacing * 2; k > 0; k--) sl[k - 1] = sl[k];
    inter[spacing] = x;
    x = this.lastSample[c];
    for (let k = spacing; k > 0; k--) inter[k - 1] = inter[k];
    this.lastSample[c] = inter[0];
    if (this.wasPos[c] || this.wasNeg[c]) {
      for (let k = spacing; k > 0; k--) this.lastSample[c] += inter[k];
      this.lastSample[c] /= spacing;
    }
    let finalSlew = 0.0;
    for (let k = spacing * 2; k >= 0; k--) if (finalSlew < sl[k]) finalSlew = sl[k];
    const postclip = 0.94 / (1.0 + (finalSlew * 1.3986013));
    if (x > postclip) x = postclip;
    if (x < -postclip) x = -postclip;
    frame[c] = x;
  }
}

function bandpass(freq) {
  const reso = 0.618033988749894848204586, k = tan(Math.PI * freq), norm = 1.0 / (1.0 + (k / reso) + (k * k));
  const a0 = k / reso * norm;
  return { a0, a1: 0.0, a2: -a0, b1: 2.0 * ((k * k) - 1.0) * norm, b2: (1.0 - (k / reso) + (k * k)) * norm };
}

// Dubly encode (2.848, 1.152, the tilt) and decode (2.628, 1.372, the outly amount); frame[c] in and out
function dubly(core, frame, c, encode) {
  let x = frame[c];
  const freq = encode ? core.iirEncFreq : core.iirDecFreq, iir = encode ? core.iirEnc : core.iirDec, avg = encode ? core.avgEnc : core.avgDec;
  const comp = encode ? core.compEnc : core.compDec, amount = encode ? core.dublyAmount : core.outlyAmount;
  iir[c] = (iir[c] * (1.0 - freq)) + (x * freq);
  let highPart = (x - iir[c]) * (encode ? 2.848 : 2.628);
  highPart += avg[c];
  avg[c] = (x - iir[c]) * (encode ? 1.152 : 1.372);
  if (highPart > 1.0) highPart = 1.0;
  if (highPart < -1.0) highPart = -1.0;
  let d = Math.abs(highPart);
  if (d > 0.0) {
    REGISTER[0] = 1.0 + (255.0 * d); logCore();   // log through the core: no number passed or returned (#2744)
    const adjust = REGISTER[0] / 2.40823996531;
    if (adjust > 0.0) d /= adjust;
    comp[c] = (comp[c] * (1.0 - freq)) + (d * freq);
    x += highPart * comp[c] * amount;
  }
  frame[c] = x;
}

// TapeHack: a degenerate Taylor series of sin() on the clamped sample, frame[c] in place (#2744: a number passed to or from a call that V8 does
// not inline is a box)
function tapeHack(frame, c) {
  let x = Math.max(Math.min(frame[c], 2.305929007734908), -2.305929007734908);
  const addtwo = x * x;
  let empower = x * addtwo;
  x -= empower / 6.0;
  empower *= addtwo;
  x += empower / 69.0;
  empower *= addtwo;
  x -= empower / 2530.08;
  empower *= addtwo;
  x += empower / 224985.6;
  empower *= addtwo;
  x -= empower / 9979200.0;
  frame[c] = x;
}

/** TapeDust (twin of TapeDustCore): a random gain per sample and a little noise, from a fixed xorshift instead of rand(). */
export class TapeDustCore {
  constructor(dust) {
    const a = f32(dust);
    this.rRange = a * a * 5.0;
    this.xfuzz = this.rRange * 0.002;
    this.rOffset = (this.rRange * 0.4) + 1.0;
    this.flip = true;
    this.state = Uint32Array.of(DUST_SEED);   // the generator (xorshiftAt)
    this.out = [0, 0]; this.inputs = new Float64Array(2);
  }

  /** A new dust, the place of the grain kept. */
  retune(dust) {
    const fresh = new TapeDustCore(dust);
    this.rRange = fresh.rRange; this.xfuzz = fresh.xfuzz; this.rOffset = fresh.rOffset;
    return this;
  }

  rand() { xorshiftAt(this.state, 0); return this.state[0] / 4294967295.0; }

  next(inLeft, inRight) { this.inputs[0] = inLeft; this.inputs[1] = inRight; return this.run(); }

  /** next() with the frame in this.inputs. */
  run() {
    const inLeft = this.inputs[0], inRight = this.inputs[1];
    const state = this.state;   // rand() twice, here so no number is returned
    xorshiftAt(state, 0);
    let left = state[0] / 4294967295.0;
    xorshiftAt(state, 0);
    let right = state[0] / 4294967295.0;
    const depthL = (left * this.rRange) + this.rOffset, depthR = (right * this.rRange) + this.rOffset;
    left *= (1.0 - Math.abs(inLeft - 0.0)) * this.xfuzz;
    right *= (1.0 - Math.abs(inRight - 0.0)) * this.xfuzz;
    if (this.flip) { left = -left; right = -right; }
    this.flip = !this.flip;
    SPREAD[0] = left; SPREAD[1] = inLeft; SPREAD[2] = depthL; spread(); this.out[0] = SPREAD[0];
    SPREAD[0] = right; SPREAD[1] = inRight; SPREAD[2] = depthR; spread(); this.out[1] = SPREAD[0];
    return this.out;
  }
}

// spread of [noise, input, depth] in SPREAD, the result in SPREAD[0] (#2744: no number into or out of the call)
const SPREAD = new Float64Array(3);
function spread() {
  const noise = SPREAD[0], input = SPREAD[1], depth = SPREAD[2];
  let gain = depth;
  const f0 = gain > 1.0 ? 1.0 : gain;
  let y = noise + (input * (f0 / depth));
  gain = gain > 1.0 ? gain - 1.0 : 0.0;
  for (let count = 1; count < 9; count++) {
    const f = gain > 1.0 ? 1.0 : gain;
    gain = gain > 1.0 ? gain - 1.0 : 0.0;
    y += 0.0 * (f / depth);
  }
  SPREAD[0] = y;
}

// Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip; and a float sample put on the grid of a 16-bit take
export function to16(value) {
  if (floatAll()) return value;   // float-all: no 16-bit step
  const scaled = value * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  return Math.max(-32768, Math.min(32767, rounded)) / 32768;
}
// to16 in place (frame[c] in and out): the live path returns no number (#2744)
function toGrid(frame, c) {
  if (floatAll()) return;
  const scaled = frame[c] * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  frame[c] = Math.max(-32768, Math.min(32767, rounded)) / 32768;
}
export const grid16 = (value) => floatAll() ? value : Math.max(-32768, Math.min(32767, Math.round(value * 32768))) / 32768;

/** The tape of a block, dust in front (TapeStream of the engine: the dust runs also at 0, where it hands the sound on as it is). */
export class TapeStage {
  constructor(rate, params = {}) {
    const { knobs, dust } = tapeSettings(params);
    this.tape = new ToTape9Core(rate, knobs);
    this.dust = new TapeDustCore(dust);
  }

  /** New values: the tape and the grain go on where they are. */
  configure(params = {}) {
    const { knobs, dust } = tapeSettings(params);
    this.tape.retune(knobs);
    this.dust.retune(dust);
  }

  /** One frame on the 16-bit grid in, one out (reused array). */
  next(left, right) { this.dust.inputs[0] = left; this.dust.inputs[1] = right; return this.run(); }

  /** next() with the frame in this.dust.inputs: no number is passed per frame (#2744). */
  run() {
    const dust = this.dust, tape = this.tape;
    const grain = dust.run();
    tape.inputs[0] = grain[0]; tape.inputs[1] = grain[1];
    const out = tape.run();
    toGrid(out, 0);
    toGrid(out, 1);
    return out;
  }

  /** One block: `ins` has one or two channels (a mono source is heard on both sides, as the build's mono input), `outs` two. */
  process(ins, outs, start, end) {
    const outLeft = outs[0], outRight = outs[1], inputs = this.dust.inputs;
    // the input grid over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    const s = (this.scratch ??= new GridScratch()).of(end), inL = s.inL, inR = s.inR;
    gridClipped(ins[0], inL, start, end); gridClipped(ins[ins.length - 1], inR, start, end);
    for (let i = start; i < end; i++) {
      inputs[0] = inL[i]; inputs[1] = inR[i];
      const out = this.run();
      outLeft[i] = out[0];
      outRight[i] = out[1];
    }
  }
}
