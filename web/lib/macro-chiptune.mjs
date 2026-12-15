// Twin of src/Ample.Audio/Mutable/Plaits/ChiptuneEngine.cs (engine 7: super square voices, an NES triangle bass and an arpeggiator; Plaits by
// Emilie Gillet, MIT; ported for the macro block).
import {
  f, trunc, constrain, semitonesToRatio, Interp, HysteresisQuantizer2, onePole, thisBlepSample, nextBlepSample, thisIntegratedBlepSample,
  nextIntegratedBlepSample, STM, semitonesToRatioCore} from './macro-stmlib.mjs';
import { noteToFrequency, MAX_FREQUENCY as IMPORTED_MAX_FREQUENCY, noteToFrequencyCore } from './macro-oscillators.mjs';
import { Engine } from './macro-engines-a.mjs';
import { ChordBank, NUM_NOTES, NUM_VOICES } from './macro-chords.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';
// imported numbers kept as constants of this module: an imported binding is read from its cell in hot code, and a double read that way can be
// a box (#2744)
const MAX_FREQUENCY = IMPORTED_MAX_FREQUENCY;

const NO_ENVELOPE = 2;
const UP = 0, DOWN = 1, UP_DOWN = 2, RANDOM = 3;

export class Arpeggiator {
  constructor() { this.mode = UP; this.range = 0; this.note = 0; this.octave = 0; this.direction = 1; }
  init() { this.mode = UP; this.reset(); }
  reset() { this.note = 0; this.octave = 0; this.direction = 1; }
  clock(numNotes, random) {
    if (numNotes === 1 && this.range === 1) { this.note = 0; this.octave = 0; return; }
    if (this.mode === RANDOM) {
      for (;;) {
        const w = random.getWord();
        const octave = ((w >>> 4) % this.range) | 0, note = ((w >>> 20) % numNotes) | 0;
        if (octave !== this.octave || note !== this.note) { this.octave = octave; this.note = note; break; }
      }
      return;
    }
    if (this.mode === UP) this.direction = 1;
    if (this.mode === DOWN) this.direction = -1;
    this.note += this.direction;
    let done = false;
    while (!done) {
      done = true;
      if (this.note >= numNotes || this.note < 0) { this.octave += this.direction; this.note = this.direction > 0 ? 0 : numNotes - 1; }
      if (this.octave >= this.range || this.octave < 0) {
        this.octave = this.direction > 0 ? 0 : this.range - 1;
        if (this.mode === UP_DOWN) {
          this.direction = -this.direction;
          this.note = this.direction > 0 ? 1 : numNotes - 2;
          this.octave = this.direction > 0 ? 0 : this.range - 1;
          done = false;
        }
      }
    }
  }
}

const NES_SCALE = f(4 / 30);
export class NesTriangleOscillator {
  init() { this.phase = 0; this.step = 0; this.ascending = true; this.nextSample = 0; this.frequency = f(0.001); this.frequencyIn = 0; }
  render(fr, output) { this.frequencyIn = fr; this.run(output); }
  // render with the frequency in this.frequencyIn (#2744: no number into the call)
  run(output) {
    const fr = Math.min(this.frequencyIn, 0.25);
    let fmV = this.frequency, fmI = f(f(fr - fmV) / output.length);
    let next = this.nextSample;
    for (let n = 0; n < output.length; n++) {
      const fq = (fmV = f(fmV + fmI));
      this.phase = f(this.phase + fq);
      const fadeToTri = (STM[0] = f(f(f(fq - 0.015625) * 2) * 32), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
      const nesGain = f(1 - fadeToTri);
      const triGain = f(f(fadeToTri * 2) / NES_SCALE);
      let ts = next;
      next = 0;
      if (this.ascending && this.phase >= 0.5) {
        const d = f(f(4 * fq) * triGain);
        if (d !== 0) {
          const t = f(f(this.phase - 0.5) / fq);
          ts = f(ts - f((STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
          next = f(next - f((STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * d));
        }
        this.ascending = false;
      }
      let nextStep = ((f(this.phase * 32)) | 0);
      if (nextStep !== this.step) {
        let wrap = false;
        if (nextStep >= 32) { this.phase = f(this.phase - 1); nextStep -= 32; wrap = true; }
        let d = nextStep < 16 ? 1 : -1;
        if (nextStep === 0 || nextStep === 16) d = 0;
        d = f(d * nesGain);
        if (d !== 0) {
          const frac = f(f(this.phase * 32) - nextStep);
          const t = f(frac / f(fq * 32));
          ts = f(ts + f((STM[0] = t, f(f(0.5 * STM[0]) * STM[0])) * d)); next = f(next + f((STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])) * d));
        }
        if (wrap) {
          const dd = f(f(4 * fq) * triGain);
          if (dd !== 0) {
            const t = f(this.phase / fq);
            ts = f(ts + f((STM[0] = f(0.5 * f(1 - (t))), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * dd));
            next = f(next + f((STM[0] = f(0.5 * (t)), STM[1] = f(STM[0] * STM[0]), f(f(f(0.1875 - STM[0]) + f(1.5 * STM[1])) - f(STM[1] * STM[1]))) * dd));
          }
          this.ascending = true;
        }
      }
      this.step = nextStep;
      next = f(next + f(nesGain * (this.step < 16 ? this.step : 31 - this.step)));
      next = f(next + f(triGain * (this.phase < 0.5 ? f(2 * this.phase) : f(2 - f(2 * this.phase)))));
      output[n] = f(f(ts * NES_SCALE) - 1);
    }
    this.nextSample = next;
    this.frequency = fmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class SuperSquareOscillator {
  constructor() {
    this.masterPhase = 0; this.slavePhase = 0; this.nextSample = 0; this.high = false; this.masterFrequency = 0; this.slaveFrequency = 0;
    this.frequencyIn = 0; this.shapeIn = 0;
  }
  init() { this.masterPhase = 0; this.slavePhase = 0; this.nextSample = 0; this.high = false; this.masterFrequency = 0; this.slaveFrequency = f(0.01); }
  render(frequency, shape, output) { this.frequencyIn = frequency; this.shapeIn = shape; this.run(output); }
  // render with frequencyIn and shapeIn (#2744: no number into the call)
  run(output) {
    let frequency = this.frequencyIn;
    const shape = this.shapeIn, size = output.length;
    let masterF = frequency;
    frequency = f(frequency * (shape < 0.5 ? f(f(0.51) + f(f(0.98) * shape)) : f(1 + f(f(16 * f(shape - 0.5)) * f(shape - 0.5)))));
    if (masterF >= MAX_FREQUENCY) masterF = MAX_FREQUENCY;
    if (frequency >= MAX_FREQUENCY) frequency = MAX_FREQUENCY;
    let mfmV = this.masterFrequency, mfmI = f(f(masterF - mfmV) / size), sfmV = this.slaveFrequency, sfmI = f(f(frequency - sfmV) / size);
    let next = this.nextSample, masterPhase = this.masterPhase, slavePhase = this.slavePhase, high = this.high;   // locals for the block
    for (let n = 0; n < size; n++) {
      let reset = false, transition = false, resetTime = 0, ts = next;
      next = 0;
      const mf = (mfmV = f(mfmV + mfmI)), sf = (sfmV = f(sfmV + sfmI));
      masterPhase = f(masterPhase + mf);
      if (masterPhase >= 1) {
        masterPhase = f(masterPhase - 1);
        resetTime = f(masterPhase / mf);
        let atReset = f(slavePhase + f(f(1 - resetTime) * sf));
        reset = true;
        if (atReset >= 1) { atReset = f(atReset - 1); transition = true; }
        if (!high && atReset >= 0.5) transition = true;
        const value = atReset < 0.5 ? 0 : 1;
        ts = f(ts - f(value * (STM[0] = resetTime, f(f(0.5 * STM[0]) * STM[0])))); next = f(next - f(value * (STM[0] = f(1 - (resetTime)), f(f(-0.5 * STM[0]) * STM[0]))));
      }
      slavePhase = f(slavePhase + sf);
      while (transition || !reset) {
        if (!high) {
          if (slavePhase < 0.5) break;
          const t = f(f(slavePhase - 0.5) / sf);
          ts = f(ts + (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next + (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])));
          high = true;
        }
        if (high) {
          if (slavePhase < 1) break;
          slavePhase = f(slavePhase - 1);
          const t = f(slavePhase / sf);
          ts = f(ts - (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next - (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])));
          high = false;
        }
      }
      if (reset) { slavePhase = f(resetTime * sf); high = false; }
      next = f(next + (slavePhase < 0.5 ? 0 : 1));
      output[n] = f(f(2 * ts) - 1);
    }
    this.nextSample = next; this.masterPhase = masterPhase; this.slavePhase = slavePhase; this.high = high;
    this.masterFrequency = mfmV; this.slaveFrequency = sfmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class ChiptuneEngine extends Engine {
  constructor() {
    super();
    this.voice = Array.from({ length: NUM_VOICES }, () => new SuperSquareOscillator()); this.bass = new NesTriangleOscillator();
    this.chords = new ChordBank(); this.arpeggiator = new Arpeggiator(); this.patternSelector = new HysteresisQuantizer2();
    this.ratios = new Float32Array(NUM_VOICES); this.amplitudes = new Float32Array(NUM_VOICES); this._extended = false;
  }
  get extendedChords() { return this._extended; }
  set extendedChords(value) {
    if (value === this._extended) return;
    this._extended = value;
    this.chords.init(value);
    this.chords.reset();
  }
  setEnvelopeShape(shape) { this.envelopeShape = shape; }
  init(random) {
    this.random = random;
    this.bass.init();
    for (let i = 0; i < NUM_NOTES; i++) this.voice[i].init();
    this.chords.init(this._extended);
    this.arpeggiator.init();
    this.patternSelector.init(12, f(0.075), false);
    this.envelopeShape = NO_ENVELOPE; this.envelopeState = 0; this.auxEnvelopeAmount = 0;
  }
  reset() { this.chords.reset(); }
  render(p, output, aux) {
    const size = output.length, f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]), shape = f(p.morph * f(0.995));
    const clocked = (p.trigger & T_UNPATCHED) === 0;
    let rootTransposition = 1;
    const enveloped = clocked;
    if (clocked) {
      if (p.trigger & T_RISING) {
        this.chords.parameter = p.harmonics; this.chords.setChordCore();
        this.chords.sort();
        this.patternSelector.value = p.timbre;
        const pattern = this.patternSelector.processCore();
        this.arpeggiator.mode = ((pattern / 3) | 0);
        this.arpeggiator.range = 1 << (pattern % 3);
        this.arpeggiator.clock(this.chords.numNotesOfChord, this.random);
        this.envelopeState = 1;
      }
      const octave = 1 << this.arpeggiator.octave;
      const noteF0 = f(f(f0 * this.chords.sortedRatios[this.arpeggiator.note]) * octave);
      rootTransposition = octave;
      this.voice[0].frequencyIn = noteF0; this.voice[0].shapeIn = shape; this.voice[0].run(output);
    } else {
      this.chords.parameter = p.harmonics; this.chords.setChordCore();
      this.chords.inversion = p.timbre; this.chords.computeChordInversionCore(this.ratios, this.amplitudes);
      for (let j = 1; j < NUM_VOICES; j += 2) this.amplitudes[j] = -this.amplitudes[j];
      output.fill(0);
      for (let v = 0; v < NUM_VOICES; v++) {
        this.voice[v].frequencyIn = f(f0 * this.ratios[v]); this.voice[v].shapeIn = shape; this.voice[v].run(aux);
        for (let j = 0; j < size; j++) output[j] = f(output[j] + f(aux[j] * this.amplitudes[v]));
      }
    }
    this.bass.frequencyIn = f(f(f0 * 0.5) * rootTransposition); this.bass.run(aux);
    if (this.envelopeShape !== NO_ENVELOPE) {
      const s = Math.abs(this.envelopeShape);
      const decay = f(1 - f(f(f(2 / 48000) * (STM[0] = f(60 * s), semitonesToRatioCore(), STM[0])) * s));
      const auxAmount = (STM[0] = f(this.envelopeShape * 20), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
      for (let i = 0; i < size; i++) {
        this.auxEnvelopeAmount = f(this.auxEnvelopeAmount + f(f(0.01) * f(auxAmount - this.auxEnvelopeAmount)));
        this.envelopeState = f(this.envelopeState * decay);
        output[i] = f(output[i] * this.envelopeState);
        aux[i] = f(aux[i] * f(1 + f(this.auxEnvelopeAmount * f(this.envelopeState - 1))));
      }
    }
    return enveloped;
  }
}
