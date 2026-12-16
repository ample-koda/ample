// Twin of StereoEnsembleCore (src/Ample.Audio/Engine/ChorusStereoEnsemble.cs), sample for sample: the Airwindows StereoEnsemble (MIT, Chris Johnson),
// twelve fixed delay lines of prime lengths, panned and weighted; the chorus model stereo-ensemble (voices { model stereo-ensemble }). @ample:chorus
import { GridScratch, gridClipped, to16Block } from './sample-grid.mjs';
const LENGTHS = [7481, 7523, 5779, 5737, 4831, 4861, 3109, 3079, 2203, 2213, 1327, 1321];
const SIZES = [7491, 7533, 5789, 5747, 4841, 4871, 3119, 3089, 2213, 2223, 1337, 1331];
const LEVELS = [0.75, 0.15, 0.15, 0.75, 0.63, 0.27, 0.27, 0.63, 0.48, 0.32, 0.32, 0.48];
const f32 = Math.fround;

export class StereoEnsembleCore {
  /** depth and level are the plugin's two knobs, 0..1 (kept as float as in the plugin). */
  constructor(sampleRate, depth = 0.5, level = 1) {
    let overallscale = 1.0;
    overallscale /= 44100.0;
    overallscale *= sampleRate;
    this.cycleEnd = Math.min(4, Math.max(1, Math.floor(overallscale)));
    this.lines = SIZES.map((n) => new Float64Array(n));
    this.one = new Int32Array(12).fill(1);
    this.maxDelay = new Int32Array(12);
    this.lastL = new Float64Array(7);
    this.lastR = new Float64Array(7);
    this.cycle = 0;
    this.out = [0, 0];
    this.inputs = new Float64Array(2);   // the frame in for run(): the live block passes no number per frame (#2744: a double passed to a call that is not inlined is boxed)
    this.retune(depth, level);
  }

  /** New knobs; the lines and their places keep going. */
  retune(depth, level) {
    const delayFactor = 0.66 + (f32(depth) / 3.0);
    this.outLevel = f32(level);
    this.dry = 1.0 - (this.outLevel * 0.65);
    for (let i = 0; i < 12; i++) this.maxDelay[i] = Math.trunc(LENGTHS[i] * delayFactor);
    return this;
  }

  /** Empty lines, as a new core (a seek). */
  reset() {
    for (let i = 0; i < 12; i++) { this.lines[i].fill(0); this.one[i] = 1; }
    this.lastL.fill(0); this.lastR.fill(0); this.cycle = 0;
  }

  /** One frame in (full scale 1.0), one out; the array is reused by the next call. */
  next(inL, inR) { this.inputs[0] = inL; this.inputs[1] = inR; return this.run(); }

  /** next() with the frame in this.inputs. */
  run() {
    const inL = this.inputs[0], inR = this.inputs[1];
    if (this.cycle > this.cycleEnd - 1) this.cycle = this.cycleEnd - 1;
    this.cycle++;
    if (this.cycle === this.cycleEnd) {
      let outL = 0.0, outR = 0.0, temp = 0.0;
      // tap() written out and spread's number through a register: a number passed to or from a call that V8 does not inline is boxed, and
      // which calls it inlines depends on the order it compiles them in (#2744: the ensemble gate went red in 7 runs of 40 that way)
      const lines = this.lines, one = this.one, maxDelay = this.maxDelay;
      for (let i = 0; i < 12; i += 2) {
        let d = lines[i];
        d[one[i]] = inL;
        one[i]--;
        if (one[i] < 0 || one[i] > maxDelay[i]) one[i] = maxDelay[i];
        temp = d[one[i]];
        outL += temp * LEVELS[i];
        d = lines[i + 1];
        d[one[i + 1]] = inR;
        one[i + 1]--;
        if (one[i + 1] < 0 || one[i + 1] > maxDelay[i + 1]) one[i + 1] = maxDelay[i + 1];
        temp += d[one[i + 1]];
        outR += temp * LEVELS[i + 1];
      }
      SPREAD[0] = (outL * this.outLevel) + (inL * this.dry); spread(this.lastL, this.cycleEnd);
      SPREAD[0] = (outR * this.outLevel) + (inR * this.dry); spread(this.lastR, this.cycleEnd);
      this.cycle = 0;
    }
    this.out[0] = this.lastL[this.cycle];
    this.out[1] = this.lastR[this.cycle];
    return this.out;
  }
}

// the register of spread: x in SPREAD[0]
const SPREAD = new Float64Array(1);
function spread(last, cycleEnd) {
  const x = SPREAD[0];
  if (cycleEnd === 4) {
    last[0] = last[4]; last[2] = (last[0] + x) / 2; last[1] = (last[0] + last[2]) / 2; last[3] = (last[2] + x) / 2; last[4] = x;
  } else if (cycleEnd === 3) {
    last[0] = last[3]; last[2] = (last[0] + last[0] + x) / 3; last[1] = (last[0] + x + x) / 3; last[3] = x;
  } else if (cycleEnd === 2) {
    last[0] = last[2]; last[1] = (last[0] + x) / 2; last[2] = x;
  } else last[0] = x;
}


/** The model of a block: { depth, level } (0..1); configure keeps the lines (StereoEnsembleStream of the engine). */
export class StereoEnsembleStage {
  constructor(rate, { depth = 0.5, level = 1 } = {}) { this.core = new StereoEnsembleCore(rate, depth, level); }

  configure({ depth = 0.5, level = 1 } = {}) { this.core.retune(depth, level); }

  /** One block: `ins` has one or two channels (a mono source on both sides), `outs` two. */
  process(ins, outs, start, end) {
    // the grid at both ends over the whole block (sample-grid.mjs; #2744: when V8 had inlined run() here it had no budget left for the second
    // grid16, which then boxed a number a sample)
    const core = this.core, inputs = core.inputs, s = (this.scratch ??= new GridScratch()).of(end);
    const inL = s.inL, inR = s.inR, outL = s.outL, outR = s.outR;
    gridClipped(ins[0], inL, start, end); gridClipped(ins[ins.length - 1], inR, start, end);
    for (let i = start; i < end; i++) {
      inputs[0] = inL[i]; inputs[1] = inR[i];
      const out = core.run();
      outL[i] = out[0]; outR[i] = out[1];
    }
    to16Block(outL, outs[0], start, end); to16Block(outR, outs[1], start, end);
  }
}
