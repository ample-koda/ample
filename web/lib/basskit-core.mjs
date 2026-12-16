// Twin of BassKitCore (src/Ample.Audio/Engine/ExtraBassKit.cs), bit for bit: the Airwindows BassKit bass enhancer (MIT, Chris Johnson), the plugin's 64 bit path.
// The two channels are summed and run through a 22-stage subtracting low pass; the rest becomes a head bump (a soft-saturating integrator that rotates through three
// states) and a sub-octave bump (rectified, its sign turned at every second zero crossing). Both are added back to both channels. @ample:basskit
import { GridScratch, gridRound, to16Block } from './sample-grid.mjs';
import { floatAll } from './float-all.mjs';
const SEED_LEFT = 0x9E3779B9, SEED_RIGHT = 0x85EBCA6B, FUZZ = 0.111, UINT_MAX = 4294967295;

/** A percent text as the engine reads it: the leading number, clamped, as the plugin's float 0..1 value (BassKitRenderer.Unit / Signed). */
const leading = (value, fallback) => {
  const match = /^[-+]?(?:\d+\.?\d*|\.\d+)/.exec(String(value ?? '').trim().replace(/^"|"$/g, ''));
  const parsed = match ? Number.parseFloat(match[0]) : fallback;
  return Number.isFinite(parsed) ? parsed : fallback;
};
const unit = (value, fallback) => Math.fround(Math.min(100, Math.max(0, leading(value, fallback))) / 100);
const signed = (value, fallback) => Math.fround((Math.min(100, Math.max(-100, leading(value, fallback))) / 200) + 0.5);

/** The block's parameters (text values as in the song) as the plugin's 0..1 settings; a missing value is the template default. */
export function basskitSettings(params = {}) {
  return { drive: unit(params.drive, 50), voicing: unit(params.voicing, 50), bass: signed(params.bass, 50), sub: signed(params.sub, 25) };
}

export class BassKitCore {
  constructor(sampleRate, settings) {
    this.stage = new Float64Array(22); this.drive = new Float64Array(6); this.head = new Float64Array(3); this.sub = new Float64Array(3);
    this.outLeft = 0; this.outRight = 0;
    this.inputs = new Float64Array(2);   // the frame in for run(): the live block passes no number per frame (#2744: a double passed to a call that is not inlined is boxed)
    this.retune(sampleRate, settings);
    this.reset();
  }

  /** New settings, the state goes on. */
  retune(sampleRate, { drive, voicing, bass, sub }) {
    const overallscale = 1 / 44100 * sampleRate;
    this.bassGain = drive * 0.1;
    this.headBumpFreq = ((voicing * 0.1) + 0.02) / overallscale;
    this.iirAmount = this.headBumpFreq / 44.1;
    this.bassOutGain = ((bass * 2) - 1) * Math.abs((bass * 2) - 1);
    this.subOutGain = ((sub * 2) - 1) * Math.abs((sub * 2) - 1) * 4;
  }

  reset() {
    this.stage.fill(0); this.drive.fill(0); this.head.fill(0); this.sub.fill(0);
    this.sampleW = 0; this.sampleX = 0; this.sampleY = 0; this.sampleZ = 0;
    this.oscGate = 1; this.wasNegative = false; this.subOctave = false; this.bflip = 0;
    this.fpdL = SEED_LEFT; this.fpdR = SEED_RIGHT;
  }

  // the three-state integrator of the head bump and of the sub bump (see BassKitCore.Rotate), its numbers in ROTATE: [input, freq, invrandy,
  // randy, clamp] in, the result in ROTATE[0]; out of its three states it gives 0 (idleZero) or the input (#2744: a number passed to or from a
  // call that V8 does not inline is a box)
  rotateIn(v, idleZero) {
    const i = this.bflip - 1, input = ROTATE[0], freq = ROTATE[1], invrandy = ROTATE[2], randy = ROTATE[3], clamp = ROTATE[4];
    if (i < 0 || i > 2) { if (idleZero) ROTATE[0] = 0; return; }
    v[i] += input;
    v[i] -= v[i] * v[i] * v[i] * freq;
    v[i] = i === 0 ? (invrandy * v[0]) + (randy * v[1]) + (randy * v[2])
      : i === 1 ? (randy * v[0]) + (invrandy * v[1]) + (randy * v[2])
        : (randy * v[0]) + (randy * v[1]) + (invrandy * v[2]);
    if (v[i] > 0) v[i] -= clamp;
    if (v[i] < 0) v[i] += clamp;
    ROTATE[0] = v[i];
  }

  /** One frame in (full scale 1.0); the output is in outLeft and outRight. */
  next(left, right) { this.inputs[0] = left; this.inputs[1] = right; this.run(); }

  /** next() with the frame in this.inputs. */
  run() {
    const left = this.inputs[0], right = this.inputs[1];
    const freq = this.headBumpFreq, amount = this.iirAmount, drive = this.drive, stage = this.stage;
    let inL = left, inR = right;
    if (Math.abs(inL) < 1.18e-23) inL = this.fpdL * 1.18e-17;
    if (Math.abs(inR) < 1.18e-23) inR = this.fpdR * 1.18e-17;
    let ata = (inL + inR) / 2;
    drive[0] = (drive[0] * (1 - freq)) + (ata * freq); ata = drive[0];
    drive[1] = (drive[1] * (1 - freq)) + (ata * freq); ata = drive[1];

    this.oscGate += Math.abs(ata * 10);
    this.oscGate -= 0.001;
    if (this.oscGate > 1) this.oscGate = 1;
    if (this.oscGate < 0) this.oscGate = 0;
    let clamp = 1 - this.oscGate;
    clamp *= 0.00001;

    if (ata > 0) {
      if (this.wasNegative) this.subOctave = !this.subOctave;
      this.wasNegative = false;
    } else this.wasNegative = true;

    let randy = this.fpdL / UINT_MAX * FUZZ;
    const invrandy = 1 - randy;
    randy /= 2;

    for (let i = 0; i < 22; i++) {
      stage[i] = (stage[i] * (1 - amount)) + (ata * amount);
      ata -= stage[i];
    }

    ROTATE[0] = ata * this.bassGain; ROTATE[1] = freq; ROTATE[2] = invrandy; ROTATE[3] = randy; ROTATE[4] = clamp;
    this.rotateIn(this.head, true);
    let headBump = ROTATE[0];
    this.sampleW = (this.sampleW * (1 - amount)) + (headBump * amount); headBump -= this.sampleW;
    this.sampleX = (this.sampleX * (1 - amount)) + (headBump * amount); headBump -= this.sampleX;

    let subBump = headBump;
    this.sampleY = (this.sampleY * (1 - amount)) + (subBump * amount); subBump -= this.sampleY;
    drive[2] = (drive[2] * (1 - freq)) + (subBump * freq); subBump = drive[2];
    drive[3] = (drive[3] * (1 - freq)) + (subBump * freq); subBump = drive[3];

    subBump = Math.abs(subBump);
    if (!this.subOctave) subBump = -subBump;
    ROTATE[0] = subBump; ROTATE[1] = freq; ROTATE[2] = invrandy; ROTATE[3] = randy; ROTATE[4] = clamp;
    this.rotateIn(this.sub, false);
    subBump = ROTATE[0];

    this.sampleZ = (this.sampleZ * (1 - freq)) + (subBump * freq); subBump = this.sampleZ;
    drive[4] = (drive[4] * (1 - amount)) + (subBump * amount); subBump = drive[4];
    drive[5] = (drive[5] * (1 - amount)) + (subBump * amount); subBump = drive[5];

    inL += headBump * this.bassOutGain; inL += subBump * this.subOutGain;
    inR += headBump * this.bassOutGain; inR += subBump * this.subOutGain;

    this.bflip++;
    if (this.bflip < 1 || this.bflip > 3) this.bflip = 1;
    let f = this.fpdL; f ^= f << 13; f ^= f >>> 17; f ^= f << 5; this.fpdL = f >>> 0;
    f = this.fpdR; f ^= f << 13; f ^= f >>> 17; f ^= f << 5; this.fpdR = f >>> 0;
    this.outLeft = inL; this.outRight = inR;
  }
}

/** The 16-bit grid of the build: the sample as the engine reads it in. */
const ROTATE = new Float64Array(5);   // the register of rotateIn

export const grid16 = (value) => (floatAll() ? value : Math.round(value * 32768) / 32768);   // ample 3: no 16-bit grid

/** Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip: what the build writes for one output sample. */
export function to16(value) {
  if (floatAll()) return value;   // ample 3: the output is not rounded or clipped (ProcessFloat)
  const scaled = value * 32768, floor = Math.floor(scaled), diff = scaled - floor;
  const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
  return Math.max(-32768, Math.min(32767, rounded)) / 32768;
}

/** The live block: the core in blocks of the audio thread, with the sound on the 16-bit grid of the build at both ends (basskit-worklet.mjs runs it). */
export class BassKitStage {
  constructor(rate, params = {}) { this.rate = rate; this.core = new BassKitCore(rate, basskitSettings(params)); }

  /** New values: the same state goes on. */
  configure(params = {}) { this.core.retune(this.rate, basskitSettings(params)); }

  /** One block: `ins` has one or two channels (a mono source stays mono: the left output is the output), `outs` one or two. */
  process(ins, outs, start, end) {
    // the grid at both ends over the whole block (sample-grid.mjs): no number into or out of a call per sample (#2744)
    const core = this.core, inputs = core.inputs, mono = ins.length === 1, s = (this.scratch ??= new GridScratch()).of(end);
    const inL = s.inL, inR = s.inR, outL = s.outL, outR = s.outR;
    const float = floatAll();
    if (float) {
      for (let i = start; i < end; i++) { inL[i] = ins[0][i]; inR[i] = ins[ins.length - 1][i]; }
    } else {
      gridRound(ins[0], inL, start, end); gridRound(ins[ins.length - 1], inR, start, end);
    }
    for (let i = start; i < end; i++) {
      inputs[0] = inL[i]; inputs[1] = inR[i];
      core.run();
      outL[i] = core.outLeft; outR[i] = mono ? core.outLeft : core.outRight;
    }
    if (float) {
      for (let i = start; i < end; i++) outs[0][i] = outL[i];
      if (outs.length > 1) for (let i = start; i < end; i++) outs[1][i] = outR[i];
      return;
    }
    to16Block(outL, outs[0], start, end);
    if (outs.length > 1) to16Block(outR, outs[1], start, end);
  }
}
