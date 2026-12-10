// Twin of src/Ample.Audio/Mutable/Plaits/ChiptuneEngine.cs (engine 7: super square voices, an NES triangle bass and an arpeggiator; Plaits by
// Emilie Gillet, MIT; ported for the macro block).
import {
  f, trunc, constrain, semitonesToRatio, Interp, HysteresisQuantizer2, onePole, thisBlepSample, nextBlepSample, thisIntegratedBlepSample,
  nextIntegratedBlepSample,
} from './macro-stmlib.mjs';
import { noteToFrequency, MAX_FREQUENCY } from './macro-oscillators.mjs';
import { Engine } from './macro-engines-a.mjs';
import { ChordBank, NUM_NOTES, NUM_VOICES } from './macro-chords.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';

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
  init() { this.phase = 0; this.step = 0; this.ascending = true; this.nextSample = 0; this.frequency = f(0.001); }
  render(fr, output) {
    fr = Math.min(fr, 0.25);
    const fm = new Interp(this, 'frequency', fr, output.length);
    let next = this.nextSample;
    for (let n = 0; n < output.length; n++) {
      const fq = fm.next();
      this.phase = f(this.phase + fq);
      const fadeToTri = constrain(f(f(f(fq - 0.015625) * 2) * 32), 0, 1);
      const nesGain = f(1 - fadeToTri);
      const triGain = f(f(fadeToTri * 2) / NES_SCALE);
      let ts = next;
      next = 0;
      if (this.ascending && this.phase >= 0.5) {
        const d = f(f(4 * fq) * triGain);
        if (d !== 0) {
          const t = f(f(this.phase - 0.5) / fq);
          ts = f(ts - f(thisIntegratedBlepSample(t) * d)); next = f(next - f(nextIntegratedBlepSample(t) * d));
        }
        this.ascending = false;
      }
      let nextStep = trunc(f(this.phase * 32));
      if (nextStep !== this.step) {
        let wrap = false;
        if (nextStep >= 32) { this.phase = f(this.phase - 1); nextStep -= 32; wrap = true; }
        let d = nextStep < 16 ? 1 : -1;
        if (nextStep === 0 || nextStep === 16) d = 0;
        d = f(d * nesGain);
        if (d !== 0) {
          const frac = f(f(this.phase * 32) - nextStep);
          const t = f(frac / f(fq * 32));
          ts = f(ts + f(thisBlepSample(t) * d)); next = f(next + f(nextBlepSample(t) * d));
        }
        if (wrap) {
          const dd = f(f(4 * fq) * triGain);
          if (dd !== 0) {
            const t = f(this.phase / fq);
            ts = f(ts + f(thisIntegratedBlepSample(t) * dd)); next = f(next + f(nextIntegratedBlepSample(t) * dd));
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
  }
}

export class SuperSquareOscillator {
  constructor() { this.masterPhase = 0; this.slavePhase = 0; this.nextSample = 0; this.high = false; this.masterFrequency = 0; this.slaveFrequency = 0; }
  init() { this.masterPhase = 0; this.slavePhase = 0; this.nextSample = 0; this.high = false; this.masterFrequency = 0; this.slaveFrequency = f(0.01); }
  render(frequency, shape, output) {
    const size = output.length;
    let masterF = frequency;
    frequency = f(frequency * (shape < 0.5 ? f(f(0.51) + f(f(0.98) * shape)) : f(1 + f(f(16 * f(shape - 0.5)) * f(shape - 0.5)))));
    if (masterF >= MAX_FREQUENCY) masterF = MAX_FREQUENCY;
    if (frequency >= MAX_FREQUENCY) frequency = MAX_FREQUENCY;
    const mfm = new Interp(this, 'masterFrequency', masterF, size), sfm = new Interp(this, 'slaveFrequency', frequency, size);
    let next = this.nextSample;
    for (let n = 0; n < size; n++) {
      let reset = false, transition = false, resetTime = 0, ts = next;
      next = 0;
      const mf = mfm.next(), sf = sfm.next();
      this.masterPhase = f(this.masterPhase + mf);
      if (this.masterPhase >= 1) {
        this.masterPhase = f(this.masterPhase - 1);
        resetTime = f(this.masterPhase / mf);
        let atReset = f(this.slavePhase + f(f(1 - resetTime) * sf));
        reset = true;
        if (atReset >= 1) { atReset = f(atReset - 1); transition = true; }
        if (!this.high && atReset >= 0.5) transition = true;
        const value = atReset < 0.5 ? 0 : 1;
        ts = f(ts - f(value * thisBlepSample(resetTime))); next = f(next - f(value * nextBlepSample(resetTime)));
      }
      this.slavePhase = f(this.slavePhase + sf);
      while (transition || !reset) {
        if (!this.high) {
          if (this.slavePhase < 0.5) break;
          const t = f(f(this.slavePhase - 0.5) / sf);
          ts = f(ts + thisBlepSample(t)); next = f(next + nextBlepSample(t));
          this.high = true;
        }
        if (this.high) {
          if (this.slavePhase < 1) break;
          this.slavePhase = f(this.slavePhase - 1);
          const t = f(this.slavePhase / sf);
          ts = f(ts - thisBlepSample(t)); next = f(next - nextBlepSample(t));
          this.high = false;
        }
      }
      if (reset) { this.slavePhase = f(resetTime * sf); this.high = false; }
      next = f(next + (this.slavePhase < 0.5 ? 0 : 1));
      output[n] = f(f(2 * ts) - 1);
    }
    this.nextSample = next;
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
    const size = output.length, f0 = noteToFrequency(p.note), shape = f(p.morph * f(0.995));
    const clocked = (p.trigger & T_UNPATCHED) === 0;
    let rootTransposition = 1;
    const enveloped = clocked;
    if (clocked) {
      if (p.trigger & T_RISING) {
        this.chords.setChord(p.harmonics);
        this.chords.sort();
        const pattern = this.patternSelector.process(p.timbre);
        this.arpeggiator.mode = trunc(pattern / 3);
        this.arpeggiator.range = 1 << (pattern % 3);
        this.arpeggiator.clock(this.chords.numNotesOfChord, this.random);
        this.envelopeState = 1;
      }
      const octave = 1 << this.arpeggiator.octave;
      const noteF0 = f(f(f0 * this.chords.sortedRatio(this.arpeggiator.note)) * octave);
      rootTransposition = octave;
      this.voice[0].render(noteF0, shape, output);
    } else {
      this.chords.setChord(p.harmonics);
      this.chords.computeChordInversion(p.timbre, this.ratios, this.amplitudes);
      for (let j = 1; j < NUM_VOICES; j += 2) this.amplitudes[j] = -this.amplitudes[j];
      output.fill(0);
      for (let v = 0; v < NUM_VOICES; v++) {
        this.voice[v].render(f(f0 * this.ratios[v]), shape, aux);
        for (let j = 0; j < size; j++) output[j] = f(output[j] + f(aux[j] * this.amplitudes[v]));
      }
    }
    this.bass.render(f(f(f0 * 0.5) * rootTransposition), aux);
    if (this.envelopeShape !== NO_ENVELOPE) {
      const s = Math.abs(this.envelopeShape);
      const decay = f(1 - f(f(f(2 / 48000) * semitonesToRatio(f(60 * s))) * s));
      const auxAmount = constrain(f(this.envelopeShape * 20), 0, 1);
      for (let i = 0; i < size; i++) {
        this.auxEnvelopeAmount = onePole(this.auxEnvelopeAmount, auxAmount, f(0.01));
        this.envelopeState = f(this.envelopeState * decay);
        output[i] = f(output[i] * this.envelopeState);
        aux[i] = f(aux[i] * f(1 + f(this.auxEnvelopeAmount * f(this.envelopeState - 1))));
      }
    }
    return enveloped;
  }
}
