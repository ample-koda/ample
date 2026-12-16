import { floatAll } from './float-all.mjs';
// Twin of GalacticCore (src/Ample.Audio/Engine/ExtraGalactic.cs), sample for sample: the Airwindows Galactic reverb (MIT, Chris Johnson). A vibrato pre-delay, a low pass,
// three blocks of four delay lines mixed by a Householder-style matrix, the last block fed back crossed into the first. @ample:galactic
import { REGISTER, sinCosCore } from './engine-math.mjs';
import { GridScratch, gridRound, to16Block } from './sample-grid.mjs';

const LENGTHS = [3407, 1823, 859, 331, 4801, 2909, 1153, 461, 7607, 4217, 2269, 1597];   // samples at 44.1 kHz: I J K L, A B C D, E F G H
const MAX_SIZE = 1.87, PRE_DELAY = 256, SEED = 0x9E3779B9;

/** A percent text as the engine reads it: the leading number, clamped to 0..100, as a 0..1 value (Unit in GalacticRenderer). */
export function unit(value, fallback) {
  const match = /^[-+]?(?:\d+\.?\d*|\.\d+)/.exec(String(value ?? '').trim().replace(/^"|"$/g, ''));
  const parsed = match ? Number.parseFloat(match[0]) : fallback;
  return Math.min(100, Math.max(0, Number.isFinite(parsed) ? parsed : fallback)) / 100;
}

/** The block's parameters (text values as in the song) as the plugin's 0..1 settings; a missing value is the template default. */
export function galacticSettings(params = {}) {
  return {
    replace: unit(params.replace, 50), brightness: unit(params.brightness, 50), detune: unit(params.detune, 50),
    bigness: unit(params.bigness, 100), mix: unit(params.mix, 100),
  };
}

export class GalacticCore {
  constructor(sampleRate, { replace, brightness, detune, bigness, mix }, valuesOnly = false) {
    this.rate = sampleRate;
    const overallscale = sampleRate / 44100;
    this.cycleEnd = Math.min(4, Math.max(1, Math.floor(overallscale)));
    this.regen = 0.0625 + ((1 - replace) * 0.0625);
    this.attenuate = (1 - (this.regen / 0.125)) * 1.333;
    const b = 1.00001 - (1 - brightness);
    this.lowpass = b * b / Math.sqrt(overallscale);
    this.drift = detune * detune * detune * 0.001;
    const size = (bigness * 1.77) + 0.1, inv = 1 - mix, timeScale = Math.min(1, overallscale);
    this.wet = 1 - (inv * inv * inv);
    this.delay = new Int32Array(12);
    this.count = new Int32Array(12).fill(1);
    this.line = [];
    for (let i = 0; i < 12; i++) {
      this.delay[i] = Math.trunc(LENGTHS[i] * size * timeScale);
      const length = valuesOnly ? 0 : Math.trunc(LENGTHS[i] * MAX_SIZE) + 8;
      this.line.push([new Float64Array(length), new Float64Array(length)]);
    }

    this.feedback = [[0, 0], [0, 0], [0, 0], [0, 0]];
    this.lastRef = [new Float64Array(7), new Float64Array(7)];
    this.pre = [new Float64Array(3111), new Float64Array(3111)];
    this.iirA = [0, 0];
    this.iirB = [0, 0];
    this.cycle = 0;
    this.countM = 1;
    this.vibM = 3;
    this.oldfpd = 429496.7295;
    this.fpd = SEED >>> 0;
    // scratch for one frame, so the live worklet allocates nothing per sample
    this.x = new Float64Array(2); this.dry = new Float64Array(2); this.stepIn = new Float64Array(2); this.out = [0, 0]; this.stepOut = [0, 0];
    this.inputs = new Float64Array(2);   // the frame in for run(): the worklet passes no number per frame (#2744)
    this.outsA = [new Float64Array(4), new Float64Array(4)]; this.outsB = [new Float64Array(4), new Float64Array(4)];
  }

  /** Takes the settings of a new set of values and keeps the lines, the filters and the drift (GalacticCore.Retune): a knob that turns does not cut the tail. */
  retune(settings) {
    const fresh = new GalacticCore(this.rate, settings, true);
    this.regen = fresh.regen; this.attenuate = fresh.attenuate; this.lowpass = fresh.lowpass; this.drift = fresh.drift; this.wet = fresh.wet;
    this.delay.set(fresh.delay);
  }

  /** One frame in (full scale 1.0), one frame out as [left, right]. */
  next(inLeft, inRight) { this.inputs[0] = inLeft; this.inputs[1] = inRight; return this.run(); }

  /** next() with the frame in this.inputs; no number is passed, returned or boxed (the sines through engine-math's core, #2744). */
  run() {
    const x = this.x, dry = this.dry, inLeft = this.inputs[0], inRight = this.inputs[1];
    x[0] = inLeft; x[1] = inRight; dry[0] = inLeft; dry[1] = inRight;
    this.vibM += this.oldfpd * this.drift;
    if (this.vibM > Math.PI * 2) {
      this.vibM = 0;
      this.oldfpd = 0.4294967295 + (this.fpd * 0.0000000000618);
    }

    for (let c = 0; c < 2; c++) this.pre[c][this.countM] = x[c] * this.attenuate;
    this.countM++;
    if (this.countM > PRE_DELAY) this.countM = 0;
    REGISTER[0] = this.vibM; sinCosCore();
    const offsetL = (REGISTER[0] + 1) * 127;   // sin(vibM)
    REGISTER[0] = this.vibM + (Math.PI / 2); sinCosCore();
    const offsetR = (REGISTER[0] + 1) * 127;
    // tap(), reference() and mixed() take or give numbers: they run through registers, and the 16-bit grid is done over the block (sample-grid.mjs) (#2744: a
    // number passed to or from a call that V8 does not inline is boxed, and which calls it inlines depends on its budget; under a smaller
    // one the gate went red)
    TAP[0] = offsetL; this.tapIn(this.pre[0]); x[0] = TAP[0];
    TAP[0] = offsetR; this.tapIn(this.pre[1]); x[1] = TAP[0];
    for (let c = 0; c < 2; c++) {
      this.iirA[c] = (this.iirA[c] * (1 - this.lowpass)) + (x[c] * this.lowpass);
      x[c] = this.iirA[c];
    }

    this.cycle++;
    if (this.cycle === this.cycleEnd) {
      this.stepIn[0] = x[0]; this.stepIn[1] = x[1];
      const stepped = this.step();
      this.referenceOf(0, stepped);
      this.referenceOf(1, stepped);
      this.cycle = 0;
    }

    for (let c = 0; c < 2; c++) {
      this.iirB[c] = (this.iirB[c] * (1 - this.lowpass)) + (this.lastRef[c][this.cycle] * this.lowpass);
      x[c] = this.iirB[c];
    }

    if (this.wet < 1) for (let c = 0; c < 2; c++) x[c] = (x[c] * this.wet) + (dry[c] * (1 - this.wet));
    // the plugin's noise generator runs on every frame; its state feeds the drift
    let f = this.fpd;
    f = (f ^ (f << 13)) >>> 0;
    f = (f ^ (f >>> 17)) >>> 0;
    f = (f ^ (f << 5)) >>> 0;
    this.fpd = f;
    const out = this.out;
    out[0] = x[0]; out[1] = x[1];
    return out;   // the same array on every call: read it before the next frame
  }

  /** tap() of the offset in TAP[0], into TAP[0]. */
  tapIn(buffer) {
    const offset = TAP[0], working = this.countM + Math.trunc(offset), fraction = offset - Math.floor(offset);
    let value = buffer[working - (working > PRE_DELAY ? PRE_DELAY + 1 : 0)] * (1 - fraction);
    value += buffer[working + 1 - (working + 1 > PRE_DELAY ? PRE_DELAY + 1 : 0)] * fraction;
    TAP[0] = value;
  }

  tap(buffer, offset) { TAP[0] = offset; this.tapIn(buffer); return TAP[0]; }

  advance(stage) {
    this.count[stage]++;
    if (this.count[stage] > this.delay[stage]) this.count[stage] = 0;
  }

  step() {   // the frame in this.stepIn
    const input = this.stepIn;
    let outs = this.outsA, next = this.outsB;
    for (let k = 0; k < 4; k++) {
      for (let c = 0; c < 2; c++) this.line[k][c][this.count[k]] = input[c] + (this.feedback[k][1 - c] * this.regen);
      this.advance(k);
      for (let c = 0; c < 2; c++) outs[c][k] = this.line[k][c][this.count[k]];
    }

    for (let block = 1; block < 3; block++) {
      for (let k = 0; k < 4; k++) {
        const stage = (block * 4) + k;
        const a = k === 0 ? 1 : 0, b = k <= 1 ? 2 : 1, d = k <= 2 ? 3 : 2;   // mixed(outs[c], k)
        for (let c = 0; c < 2; c++) { const o = outs[c]; this.line[stage][c][this.count[stage]] = o[k] - (o[a] + o[b] + o[d]); }
        this.advance(stage);
        for (let c = 0; c < 2; c++) next[c][k] = this.line[stage][c][this.count[stage]];
      }

      const spare = outs; outs = next; next = spare;   // no array made per frame
    }

    for (let k = 0; k < 4; k++) {
      const a = k === 0 ? 1 : 0, b = k <= 1 ? 2 : 1, d = k <= 2 ? 3 : 2;   // mixed(outs[c], k)
      for (let c = 0; c < 2; c++) { const o = outs[c]; this.feedback[k][c] = o[k] - (o[a] + o[b] + o[d]); }
    }
    const result = this.stepOut;
    result[0] = (outs[0][0] + outs[0][1] + outs[0][2] + outs[0][3]) / 8;
    result[1] = (outs[1][0] + outs[1][1] + outs[1][2] + outs[1][3]) / 8;
    return result;
  }

  // the reverb ran once per cycleEnd samples: the samples between are a straight line from the last value
  reference(c, v) { REF[0] = v; this.referenceOf(c, REF); }
  /** reference(c, from[c]): the value read from an array, so no number is passed. */
  referenceOf(c, from) {
    const v = from[c], r = this.lastRef[c];
    switch (this.cycleEnd) {
      case 4:
        r[0] = r[4]; r[2] = (r[0] + v) / 2; r[1] = (r[0] + r[2]) / 2; r[3] = (r[2] + v) / 2; r[4] = v;
        break;
      case 3:
        r[0] = r[3]; r[2] = (r[0] + r[0] + v) / 3; r[1] = (r[0] + v + v) / 3; r[3] = v;
        break;
      case 2:
        r[0] = r[2]; r[1] = (r[0] + v) / 2; r[2] = v;
        break;
      default:
        r[0] = v;
    }
  }
}

// the registers of tapIn and reference
const TAP = new Float64Array(1), REF = new Float64Array(1);

/** A sample on the 16-bit grid of the build's input (FixedAudio: short / 32768). */
export const grid16 = (value) => (floatAll() ? value : Math.round(value * 32768) / 32768);   // float mode (ample 3): no 16-bit grid

/** Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip: what the build writes for one output sample. */
export function to16(value) {
  if (floatAll()) return value;   // float mode (ample 3): the output is not rounded or clipped
  const scaled = value * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  return Math.max(-32768, Math.min(32767, rounded)) / 32768;
}

/** The live block: the core in blocks of the audio thread, with the sound on the 16-bit grid of the build at both ends (galactic-worklet.mjs runs it). */
export class GalacticStage {
  constructor(rate, params = {}) { this.core = new GalacticCore(rate, galacticSettings(params)); }

  /** New values: the same lines go on (GalacticCore.Retune of the engine's twin). */
  configure(params = {}) { this.core.retune(galacticSettings(params)); }

  /** One block: `ins` has one or two channels (a mono source is heard on both sides, as the build's mono input), `outs` two. */
  process(ins, outs, start, end) {
    // the grid at both ends over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    const core = this.core, s = (this.scratch ??= new GridScratch()).of(end), inL = s.inL, inR = s.inR, outL = s.outL, outR = s.outR;
    gridRound(ins[0], inL, start, end); gridRound(ins[ins.length - 1], inR, start, end);
    for (let i = start; i < end; i++) {
      core.inputs[0] = inL[i]; core.inputs[1] = inR[i];
      const out = core.run();
      outL[i] = out[0]; outR[i] = out[1];
    }
    to16Block(outL, outs[0], start, end); to16Block(outR, outs[1], start, end);
  }
}

