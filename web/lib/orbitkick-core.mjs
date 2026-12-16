// Twin of OrbitKickCore (src/Ample.Audio/Engine/ExtraOrbitKick.cs): the Airwindows OrbitKick (MIT, Chris Johnson), the plugin's 64 bit path.
// A loud positive peak of the input sets a speed; the speed turns a phase whose cosine drives a damped oscillator, and the speed falls away every frame, so the
// oscillator sweeps down from a high pitch to nothing: a kick made from the peaks of the sound. @ample:orbitkick
// The arithmetic is the engine's, in the same order. Math.cos and Math.cbrt of a browser can differ from the C library of the engine in the last place; the
// difference stays far below the 16-bit grid (the vectors measure it).
import { REGISTER, mathOf, PLATFORM } from './sample-math.mjs';
import { GridScratch, gridRound, to16Block } from './sample-grid.mjs';
import { floatAll } from './float-all.mjs';
const SEED_LEFT = 0x9E3779B9, SEED_RIGHT = 0x85EBCA6B;

/** A percent text as the engine reads it: the leading number, clamped, as the plugin's float 0..1 value (OrbitKickRenderer.Unit). */
const leading = (value, fallback) => {
  const match = /^[-+]?(?:\d+\.?\d*|\.\d+)/.exec(String(value ?? '').trim().replace(/^"|"$/g, ''));
  const parsed = match ? Number.parseFloat(match[0]) : fallback;
  return Number.isFinite(parsed) ? parsed : fallback;
};
const unit = (value, fallback) => Math.fround(Math.min(100, Math.max(0, leading(value, fallback))) / 100);

/** The block's parameters (text values as in the song) as the plugin's 0..1 settings; a missing value is the template default. */
export function orbitkickSettings(params = {}) {
  return {
    drop: unit(params.drop, 50), shape: unit(params.shape, 50), start: unit(params.start, 50),
    finish: unit(params.finish, 50), threshold: unit(params.threshold, 50), mix: unit(params.mix, 100), math: mathOf(params),
  };
}

export class OrbitKickCore {
  constructor(sampleRate, settings) {
    this.outLeft = 0; this.outRight = 0;
    this.inputs = new Float64Array(2);   // the frame in for run(): the live block passes no number per frame (#2744: a double passed to a call that is not inlined is boxed)
    this.retune(sampleRate, settings);
    this.reset();
  }

  /** New settings, the state goes on. */
  retune(sampleRate, { drop, shape, start, finish, threshold, mix, math = PLATFORM }) {
    this.math = math;   // the block's maths (#2515)
    const overallscale = 1 / 44100 * sampleRate;
    this.drop = 1 + (drop * (0.001 / overallscale));
    this.zone = shape * 0.01;
    this.start = start;
    this.envelope = (9 - ((1 - math.pow(1 - finish, 2)) * 4)) * ((start * 0.4) + 0.6);
    this.threshold = math.pow(threshold, 3);
    let wet = mix * 2, dry = 2 - wet;
    if (wet > 1) wet = 1;
    if (dry > 1) dry = 1;
    this.wet = wet; this.dry = dry;
  }

  reset() {
    this.orbit = 0; this.position = 0; this.speed = 0;
    this.fpdL = SEED_LEFT; this.fpdR = SEED_RIGHT;
  }

  /** One frame in (full scale 1.0); the output is in outLeft and outRight. */
  next(left, right) { this.inputs[0] = left; this.inputs[1] = right; this.run(); }

  /** next() with the frame in this.inputs. */
  run() {
    const left = this.inputs[0], right = this.inputs[1];
    let inL = left, inR = right;
    if (Math.abs(inL) < 1.18e-23) inL = this.fpdL * 1.18e-17;
    if (Math.abs(inR) < 1.18e-23) inR = this.fpdR * 1.18e-17;
    const dryL = inL, dryR = inR, start = this.start;

    if (inL > this.speed * start * 2 && inL > this.threshold) this.speed = inL * start;
    if (inR > this.speed * start * 2 && inR > this.threshold) this.speed = inR * start;
    this.position += this.speed * start;
    this.speed /= this.drop + (this.speed * this.zone * start);
    if (this.position > 31415.92653589793) this.position -= 31415.92653589793;
    // cos and cbrt on the register of the block's maths: no number passed or returned, and one call site for both maths (#2744)
    const cores = this.math.cores;
    REGISTER[0] = this.position; cores.cos();
    this.orbit += REGISTER[0] * 0.001;
    this.orbit *= 0.998272;
    REGISTER[0] = this.speed; cores.cbrt();
    const applySpeed = REGISTER[0] * this.envelope;
    if (applySpeed < 1) this.orbit *= applySpeed;
    const kick = this.orbit * 2;

    this.outLeft = (kick * this.wet) + (dryL * this.dry);
    this.outRight = (kick * this.wet) + (dryR * this.dry);

    let f = this.fpdL; f ^= f << 13; f ^= f >>> 17; f ^= f << 5; this.fpdL = f >>> 0;
    f = this.fpdR; f ^= f << 13; f ^= f >>> 17; f ^= f << 5; this.fpdR = f >>> 0;
  }
}
/** The 16-bit grid of the build: the sample as the engine reads it in. */
export const grid16 = (value) => (floatAll() ? value : Math.round(value * 32768) / 32768);   // ample 3: no 16-bit grid

/** Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip: what the build writes for one output sample. */
export function to16(value) {
  if (floatAll()) return value;   // ample 3: the output is not rounded or clipped (ProcessFloat)
  const scaled = value * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  return Math.max(-32768, Math.min(32767, rounded)) / 32768;
}

/** The live block: the core in blocks of the audio thread, with the sound on the 16-bit grid of the build at both ends (orbitkick-worklet.mjs runs it). */
export class OrbitKickStage {
  // float: ample 3 (float-all), the sound in and out as floats, no grid at either end (twin of OrbitKickRenderer.ProcessFloat)
  constructor(rate, params = {}, float = false) { this.rate = rate; this.float = float; this.core = new OrbitKickCore(rate, orbitkickSettings(params)); }

  /** New values: the same state goes on. */
  configure(params = {}) { this.core.retune(this.rate, orbitkickSettings(params)); }

  /** One block: `ins` has one or two channels (a mono source stays mono: the left output is the output), `outs` one or two. */
  process(ins, outs, start, end) {
    // the grid at both ends over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    const core = this.core, inputs = core.inputs, mono = ins.length === 1, s = (this.scratch ??= new GridScratch()).of(end);
    const inL = s.inL, inR = s.inR, outL = s.outL, outR = s.outR;
    if (this.float) { for (let i = start; i < end; i++) { inL[i] = ins[0][i]; inR[i] = ins[ins.length - 1][i]; } }
    else { gridRound(ins[0], inL, start, end); gridRound(ins[ins.length - 1], inR, start, end); }
    for (let i = start; i < end; i++) {
      inputs[0] = inL[i]; inputs[1] = inR[i];
      core.run();
      outL[i] = core.outLeft; outR[i] = mono ? core.outLeft : core.outRight;
    }
    if (this.float) {
      outs[0].set(outL.subarray(start, end), start);
      if (outs.length > 1) outs[1].set(outR.subarray(start, end), start);
      return;
    }
    to16Block(outL, outs[0], start, end);
    if (outs.length > 1) to16Block(outR, outs[1], start, end);
  }
}
