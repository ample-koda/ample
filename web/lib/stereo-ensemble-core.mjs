// Twin of StereoEnsembleCore (src/Ample.Audio/Engine/ChorusStereoEnsemble.cs), sample for sample: the Airwindows StereoEnsemble (MIT, Chris Johnson),
// twelve fixed delay lines of prime lengths, panned and weighted; the chorus model stereo-ensemble (voices { model stereo-ensemble }). @ample:chorus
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

  tap(i, input) {
    const d = this.lines[i];
    d[this.one[i]] = input;
    this.one[i]--;
    if (this.one[i] < 0 || this.one[i] > this.maxDelay[i]) this.one[i] = this.maxDelay[i];
    return d[this.one[i]];
  }

  /** One frame in (full scale 1.0), one out; the array is reused by the next call. */
  next(inL, inR) {
    if (this.cycle > this.cycleEnd - 1) this.cycle = this.cycleEnd - 1;
    this.cycle++;
    if (this.cycle === this.cycleEnd) {
      let outL = 0.0, outR = 0.0, temp = 0.0;
      for (let i = 0; i < 12; i += 2) {
        temp = this.tap(i, inL);
        outL += temp * LEVELS[i];
        temp += this.tap(i + 1, inR);
        outR += temp * LEVELS[i + 1];
      }
      spread(this.lastL, (outL * this.outLevel) + (inL * this.dry), this.cycleEnd);
      spread(this.lastR, (outR * this.outLevel) + (inR * this.dry), this.cycleEnd);
      this.cycle = 0;
    }
    this.out[0] = this.lastL[this.cycle];
    this.out[1] = this.lastR[this.cycle];
    return this.out;
  }
}

function spread(last, x, cycleEnd) {
  if (cycleEnd === 4) {
    last[0] = last[4]; last[2] = (last[0] + x) / 2; last[1] = (last[0] + last[2]) / 2; last[3] = (last[2] + x) / 2; last[4] = x;
  } else if (cycleEnd === 3) {
    last[0] = last[3]; last[2] = (last[0] + last[0] + x) / 3; last[1] = (last[0] + x + x) / 3; last[3] = x;
  } else if (cycleEnd === 2) {
    last[0] = last[2]; last[1] = (last[0] + x) / 2; last[2] = x;
  } else last[0] = x;
}

// Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip; and a float sample put on the grid of a 16-bit take
const to16 = (value) => {
  const scaled = value * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  return Math.max(-32768, Math.min(32767, rounded)) / 32768;
};
const grid16 = (value) => Math.max(-32768, Math.min(32767, Math.round(value * 32768))) / 32768;

/** The model of a block: { depth, level } (0..1); configure keeps the lines (StereoEnsembleStream of the engine). */
export class StereoEnsembleStage {
  constructor(rate, { depth = 0.5, level = 1 } = {}) { this.core = new StereoEnsembleCore(rate, depth, level); }

  configure({ depth = 0.5, level = 1 } = {}) { this.core.retune(depth, level); }

  /** One block: `ins` has one or two channels (a mono source on both sides), `outs` two. */
  process(ins, outs, start, end) {
    const left = ins[0], right = ins[ins.length - 1], core = this.core;
    for (let i = start; i < end; i++) {
      const out = core.next(grid16(left[i]), grid16(right[i]));
      outs[0][i] = to16(out[0]);
      outs[1][i] = to16(out[1]);
    }
  }
}
