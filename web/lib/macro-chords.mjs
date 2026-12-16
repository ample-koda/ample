// Twin of src/Ample.Audio/Mutable/Plaits/Chords.cs, ChordEngine.cs and WavetableEngine.cs (Plaits by Emilie Gillet, MIT; ported for the macro
// block): the chord bank, the divide-down string synth, the wavetable oscillator, and the engines 13 (wavetable) and 14 (chords).
import { f, trunc, constrain, semitonesToRatio, Interp, HysteresisQuantizer2, onePole, thisBlepSample, nextBlepSample, STM, semitonesToRatioCore } from './macro-stmlib.mjs';
import { noteToFrequency, A0 as IMPORTED_A0, MAX_FREQUENCY as IMPORTED_MAX_FREQUENCY, noteToFrequencyCore } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
// imported numbers kept as constants of this module: an imported binding is read from its cell in hot code, and a double read that way can be
// a box (#2744)
const A0 = IMPORTED_A0, MAX_FREQUENCY = IMPORTED_MAX_FREQUENCY;

export const NUM_NOTES = 4, NUM_VOICES = 5;
const CHORDS = [
  [0.00, 0.01, 11.99, 12.00], [0.00, 7.00, 7.01, 12.00], [0.00, 5.00, 7.00, 12.00], [0.00, 3.00, 7.00, 12.00],
  [0.00, 3.00, 7.00, 10.00], [0.00, 3.00, 10.00, 14.00], [0.00, 3.00, 10.00, 17.00], [0.00, 2.00, 9.00, 16.00],
  [0.00, 4.00, 11.00, 14.00], [0.00, 4.00, 7.00, 11.00], [0.00, 4.00, 7.00, 12.00],
].map((c) => Float32Array.from(c));
const EXTENDED = [
  [0.00, 0.01, 11.99, 12.00], [0.00, 7.00, 7.01, 12.00], [0.00, 3.00, 7.00, 12.00], [0.00, 3.00, 7.00, 10.00],
  [0.00, 3.00, 10.00, 14.00], [0.00, 3.00, 10.00, 17.00], [0.00, 4.00, 7.00, 12.00], [0.00, 4.00, 7.00, 11.00],
  [0.00, 4.00, 11.00, 14.00], [0.00, 5.00, 7.00, 12.00], [0.00, 2.00, 9.00, 16.00], [0.00, 4.00, 7.00, 9.00],
  [0.00, 7.00, 16.00, 23.00], [0.00, 4.00, 7.00, 10.00], [0.00, 7.00, 10.00, 13.00], [0.00, 3.00, 6.00, 10.00],
  [0.00, 3.00, 6.00, 9.00],
].map((c) => Float32Array.from(c));
const NOT_COUNTED = [f(0.01), f(7.01), f(11.99), 12];

export class ChordBank {
  constructor() { this.quantizer = new HysteresisQuantizer2(); this.sortedRatios = new Float32Array(NUM_NOTES); this.chords = CHORDS; this.ratios = new Float32Array(0); this.noteCount = [];
    this.parameter = 0; this.inversion = 0;
  }
  get numChords() { return this.chords.length; }
  init(extended) {
    this.chords = extended ? EXTENDED : CHORDS;
    this.ratios = new Float32Array(this.numChords * NUM_NOTES);
    this.noteCount = new Array(this.numChords).fill(0);
    this.quantizer.init(this.numChords, f(0.075), false);
  }
  reset() {
    for (let i = 0; i < this.numChords; i++) {
      let count = 0;
      for (let j = 0; j < NUM_NOTES; j++) {
        this.ratios[i * NUM_NOTES + j] = (STM[0] = this.chords[i][j], semitonesToRatioCore(), STM[0]);
        if (!NOT_COUNTED.includes(this.chords[i][j])) ++count;
      }
      this.noteCount[i] = count;
    }
    this.sort();
  }
  get chordIndex() { return this.quantizer.quantizedValue; }
  get numNotesOfChord() { return this.noteCount[this.chordIndex]; }
  ratio(note) { return this.ratios[this.chordIndex * NUM_NOTES + note]; }
  sortedRatio(note) { return this.sortedRatios[note]; }
  setChord(parameter) { this.quantizer.value = f(parameter * f(1.02)); this.quantizer.processCore(); }
  /** setChord(this.parameter) (#2744: no number into the call). */
  setChordCore() { this.quantizer.value = f(this.parameter * f(1.02)); this.quantizer.processCore(); }
  sort() {
    for (let i = 0; i < NUM_NOTES; i++) {
      let r = this.ratio(i);
      while (r > 2) r = f(r * 0.5);
      this.sortedRatios[i] = r;
    }
    this.sortedRatios.sort();
  }
  computeChordInversion(inversion, ratiosOut, amplitudes) { this.inversion = inversion; return this.computeChordInversionCore(ratiosOut, amplitudes); }
  /** computeChordInversion(this.inversion, ...) (#2744). */
  computeChordInversionCore(ratiosOut, amplitudes) {
    const baseIndex = this.chordIndex * NUM_NOTES;
    const inversion = f(this.inversion * 20);
    const ii = ((inversion) | 0), fr = f(inversion - ii);
    const numRotations = ((ii / NUM_NOTES) | 0), rotatedNote = ii % NUM_NOTES;
    const baseGain = 0.25;
    let mask = 0;
    for (let i = 0; i < NUM_NOTES; i++) {
      const transposition = f(0.25 * (1 << (((NUM_NOTES - 1 + ii - i) / NUM_NOTES) | 0)));
      const target = (i - numRotations + NUM_VOICES) % NUM_VOICES, previous = (target - 1 + NUM_VOICES) % NUM_VOICES;
      if (i === rotatedNote) {
        ratiosOut[target] = f(this.ratios[baseIndex + i] * transposition);
        ratiosOut[previous] = f(ratiosOut[target] * 2);
        amplitudes[previous] = f(baseGain * fr);
        amplitudes[target] = f(baseGain * f(1 - fr));
      } else if (i < rotatedNote) {
        ratiosOut[previous] = f(this.ratios[baseIndex + i] * transposition);
        amplitudes[previous] = baseGain;
      } else {
        ratiosOut[target] = f(this.ratios[baseIndex + i] * transposition);
        amplitudes[target] = baseGain;
      }
      if (i === 0) {
        if (i >= rotatedNote) mask |= 1 << target;
        if (i <= rotatedNote) mask |= 1 << previous;
      }
    }
    return mask;
  }
}

export class StringSynthOscillator {
  a = new Float64Array(8);
  constructor() { this.registration = new Float32Array(7); }
  init() { this.phase = 0; this.nextSample = 0; this.segment = 0; this.frequency = f(0.001); this.saw8Gain = 0; this.saw4Gain = 0; this.saw2Gain = 0; this.saw1Gain = 0; }
  render(fr, unshifted, gain, output) { const a = this.a; a[0] = fr; a[1] = gain; return this.renderA(unshifted, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(unshifted, output) {
    let fr = this.a[0], gain = this.a[1];
    const size = output.length;
    fr = f(fr * 8);
    let shift = 0;
    while (fr > 0.5) { shift += 2; fr = f(fr * 0.5); }
    if (shift >= 8) return;
    const r = this.registration;
    for (let i = 0; i < shift; i++) r[i] = 0;   // fill and set of a subarray, as a loop (#2744: a subarray is an object)
    for (let i = 0; i < 7 - shift; i++) r[shift + i] = unshifted[i];
    let fmV = this.frequency, fmI = f(f(fr - fmV) / size);
    let s8V = this.saw8Gain, s8I = f(f(f(f(r[0] + f(2 * r[1])) * gain) - s8V) / size);
    let s4V = this.saw4Gain, s4I = f(f(f(f(f(r[2] - r[1]) + f(2 * r[3])) * gain) - s4V) / size);
    let s2V = this.saw2Gain, s2I = f(f(f(f(f(r[4] - r[3]) + f(2 * r[5])) * gain) - s2V) / size);
    let s1V = this.saw1Gain, s1I = f(f(f(f(r[6] - r[5]) * gain) - s1V) / size);
    let p = this.phase, next = this.nextSample, seg = this.segment;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fq = (fmV = f(fmV + fmI)), g8 = (s8V = f(s8V + s8I)), g4 = (s4V = f(s4V + s4I)), g2 = (s2V = f(s2V + s2I)), g1 = (s1V = f(s1V + s1I));
      p = f(p + fq);
      let nextSegment = ((p) | 0);
      if (nextSegment !== seg) {
        let d = 0;
        if (nextSegment === 8) { p = f(p - 8); nextSegment -= 8; d = f(d - g8); }
        if ((nextSegment & 3) === 0) d = f(d - g4);
        if ((nextSegment & 1) === 0) d = f(d - g2);
        d = f(d - g1);
        if (d !== 0) {
          const t = f(f(p - nextSegment) / fq);
          ts = f(ts + f((STM[0] = t, f(f(0.5 * STM[0]) * STM[0])) * d));
          next = f(next + f((STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0])) * d));
        }
      }
      seg = nextSegment;
      next = f(next + f(f(f(p - 4) * g8) * 0.125));
      next = f(next + f(f(f(f(p - (seg & 4)) - 2) * g4) * 0.25));
      next = f(next + f(f(f(f(p - (seg & 6)) - 1) * g2) * 0.5));
      next = f(next + f(f(f(p - (seg & 7)) - 0.5) * g1));
      output[n] = f(output[n] + f(2 * ts));
    }
    this.nextSample = next; this.phase = p; this.segment = seg;
    this.frequency = fmV; this.saw8Gain = s8V; this.saw4Gain = s4V; this.saw2Gain = s2V; this.saw1Gain = s1V;   // the interpolated values back (Interp written out, #2744)
  }
}

/** A wave of a wavetable: [table (Int16Array), offset]. */
export class WavetableOscillator {
  a = new Float64Array(8);
  constructor(size, numWaves, approximateScale = true, attenuateHighFrequencies = true) {
    this.size = size; this.numWaves = numWaves; this.approximateScale = approximateScale; this.attenuate = attenuateHighFrequencies;
  }
  init() { this.phase = 0; this.frequency = 0; this.amplitude = 0; this.waveform = 0; this.lp = 0; this.diffLp = 0; this.diffPrevious = 0; }
  render(fr, amp, wave, wavetable, output) { const a = this.a; a[0] = fr; a[1] = amp; a[2] = wave; this.renderA(wavetable, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(wavetable, output) {
    let fr = this.a[0], amp = this.a[1], wave = this.a[2];
    const size = output.length;
    fr = (STM[0] = fr, STM[0] < f(0.0000001) ? f(0.0000001) : STM[0] > MAX_FREQUENCY ? MAX_FREQUENCY : STM[0]);
    if (this.attenuate) amp = f(amp * f(1 - f(2 * fr)));
    if (this.approximateScale) amp = f(amp * f(1 / f(fr * 131072)));
    let fmV = this.frequency, fmI = f(f(fr - fmV) / size), amV = this.amplitude, amI = f(f(amp - amV) / size);
    let wmV = this.waveform, wmI = f(f(f(wave * f(this.numWaves - f(1.0001))) - wmV) / size);
    let l = this.lp, ph = this.phase;
    for (let n = 0; n < size; n++) {
      const f0 = (fmV = f(fmV + fmI));
      const cutoff = Math.min(f(this.size * f0), 1);
      const scale = this.approximateScale ? 1 : f(1 / f(f0 * 131072));
      ph = f(ph + f0);
      if (ph >= 1) ph = f(ph - 1);
      const w = (wmV = f(wmV + wmI)), wi = ((w) | 0), wf = f(w - wi);
      const pp = f(ph * this.size), pi = ((pp) | 0), pf = f(pp - pi);
      const w0 = wavetable[wi], w1 = wavetable[wi + 1], t0 = w0[0], o0 = w0[1] + pi, t1 = w1[0], o1 = w1[1] + pi;   // readWave, written out
      const x0 = f(t0[o0] + f(f(t0[o0 + 1] - t0[o0]) * pf)), x1 = f(t1[o1] + f(f(t1[o1 + 1] - t1[o1]) * pf));
      const s = f(f(x0 + f(f(x1 - x0) * wf)) * scale);
      this.diffLp = f(this.diffLp + f(cutoff * f(f(s - this.diffPrevious) - this.diffLp)));
      this.diffPrevious = s;
      l = f(l + f(cutoff * f(this.diffLp - l)));
      output[n] = f(output[n] + f((amV = f(amV + amI)) * l));
    }
    this.lp = l; this.phase = ph;
    this.frequency = fmV; this.amplitude = amV; this.waveform = wmV;   // the interpolated values back (Interp written out, #2744)
  }
}
function readWave(wave, i, t) {
  const a = wave[0][wave[1] + i], b = wave[0][wave[1] + i + 1];
  return f(a + f(f(b - a) * t));
}

const FADE_POINT = Float32Array.from([0.55, 0.47, 0.49, 0.51, 0.53]);
const REGISTRATIONS = [
  [0.0, 1.0, 0.0, 0.0, 0.0, 0.0], [1.0, 0.0, 0.0, 0.0, 0.0, 0.0], [0.5, 0.0, 0.5, 0.0, 0.0, 0.0],
  [0.33, 0.0, 0.33, 0.0, 0.33, 0.0], [0.33, 0.0, 0.0, 0.33, 0.0, 0.33], [0.5, 0.0, 0.0, 0.0, 0.0, 0.5],
  [0.0, 0.5, 0.0, 0.0, 0.0, 0.5], [0.0, 0.1, 0.1, 0.0, 0.2, 0.6],
].map((r) => Float32Array.from(r));
const CHORD_WAVES = [[2, 6, 1], [2, 6, 6], [2, 6, 4], [0, 6, 0], [0, 6, 1], [0, 6, 2], [0, 6, 7], [2, 4, 7], [2, 4, 6], [2, 4, 5], [2, 4, 4],
  [2, 4, 3], [2, 4, 2], [2, 4, 1], [2, 4, 0]];
let chordWavetable = null;
const chordWaves = () => (chordWavetable ??= CHORD_WAVES.map(([bank, row, column]) => [tables().integratedWaves, (bank * 64 + row * 8 + column) * 132]));

export class ChordEngine extends Engine {
  constructor() {
    super();
    this.divideDown = []; this.wavetableVoice = []; this.chords = new ChordBank(); this.harmonics = new Float32Array(8);
    this.noteAmplitudes = new Float32Array(NUM_VOICES); this.ratios = new Float32Array(NUM_VOICES); this._extended = false;
  }
  get extendedChords() { return this._extended; }
  set extendedChords(value) {
    if (value === this._extended) return;
    this._extended = value;
    this.chords.init(value);
    this.chords.reset();
  }
  init() {
    this.divideDown = []; this.wavetableVoice = [];
    for (let i = 0; i < NUM_VOICES; i++) {
      const d = new StringSynthOscillator(); d.init(); this.divideDown.push(d);
      const w = new WavetableOscillator(128, 15); w.init(); this.wavetableVoice.push(w);
    }
    this.chords.init(this._extended);
    this.morphLp = 0; this.timbreLp = 0;
  }
  reset() { this.chords.reset(); }
  render(p, output, aux, enveloped) {
    this.morphLp = f(this.morphLp + f(f(0.1) * f(p.morph - this.morphLp)));
    this.timbreLp = f(this.timbreLp + f(f(0.1) * f(p.timbre - this.timbreLp)));
    this.chords.parameter = p.harmonics; this.chords.setChordCore();
    let registration = Math.max(f(1 - f(this.morphLp * f(2.15))), 0);
    registration = f(registration * f(8 - f(1.001)));
    const ri = ((registration) | 0), rf = f(registration - ri);
    for (let i = 0; i < 6; i++) { const a = REGISTRATIONS[ri][i], b = REGISTRATIONS[ri + 1][i]; this.harmonics[i] = f(a + f(f(b - a) * rf)); }
    this.harmonics[6] = 0;
    this.chords.inversion = this.timbreLp;
    const auxMask = this.chords.computeChordInversionCore(this.ratios, this.noteAmplitudes);
    output.fill(0); aux.fill(0);
    const f0 = f((STM[0] = p.note, noteToFrequencyCore(), STM[0]) * f(0.998));
    const waveform = Math.max(f(f(this.morphLp - f(0.535)) * f(2.15)), 0);
    for (let note = 0; note < NUM_VOICES; note++) {
      const wtAmount = (STM[0] = f(50 * f(this.morphLp - FADE_POINT[note])), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
      let ddAmount = f(1 - wtAmount);
      const destination = ((1 << note) & auxMask) !== 0 ? aux : output;
      const noteF0 = f(f0 * this.ratios[note]);
      const ddGain = (STM[0] = f(4 - f(noteF0 * 32)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
      ddAmount = f(ddAmount * ddGain);
      if (wtAmount !== 0) (this.wavetableVoice[note].a[0] = f(noteF0 * f(1.004)), this.wavetableVoice[note].a[1] = f(this.noteAmplitudes[note] * wtAmount),
        this.wavetableVoice[note].a[2] = waveform, this.wavetableVoice[note].renderA(chordWaves(), destination));
      if (ddAmount !== 0) (this.divideDown[note].a[0] = noteF0, this.divideDown[note].a[1] = f(this.noteAmplitudes[note] * ddAmount), this.divideDown[note].renderA(this.harmonics, destination));
    }
    for (let i = 0; i < output.length; i++) { output[i] = f(output[i] + aux[i]); aux[i] = f(aux[i] * 3); }
    return enveloped;
  }
}

function clampWave(x, amount) { x = f(x - 0.5); x = f(x * amount); x = (STM[0] = x, STM[0] < -0.5 ? -0.5 : STM[0] > 0.5 ? 0.5 : STM[0]); return f(x + 0.5); }
export class WavetableEngine extends Engine {
  constructor() { super(); this.waveTables = new Array(256); this.waveOffsets = new Int32Array(256); this.wave = new Float64Array(3); }
  init() {
    this.phase = 0; this.xLp = 0; this.yLp = 0; this.zLp = 0; this.xPreLp = 0; this.yPreLp = 0; this.zPreLp = 0;
    this.previousX = 0; this.previousY = 0; this.previousZ = 0; this.previousF0 = A0; this.diffLp = 0; this.diffPrevious = 0;
    this.loadUserData(null);
  }
  loadUserData(userData) {
    let custom = null;
    if (userData && userData.length > 64) {
      custom = new Int16Array((userData.length - 64) >> 1);
      for (let i = 0; i < custom.length; i++) custom[i] = userData[64 + 2 * i] | (userData[64 + 2 * i + 1] << 8);
    }
    for (let bank = 0; bank < 4; bank++) {
      for (let wave = 0; wave < 64; wave++) {
        const i = bank * 64 + wave;
        let w = i;
        if (bank === 3) w = userData ? userData[wave] : (w * 101) % 192;
        let table = tables().integratedWaves;
        if (w >= 192 && custom) { table = custom; w = Math.min(w - 192, 15); }
        this.waveTables[i] = table;
        this.waveOffsets[i] = w * 132;
      }
    }
  }
  readWave(x, y, z, pi, pf) {
    const i = x + y * 8 + z * 64, t = this.waveTables[i], o = this.waveOffsets[i] + pi;
    const xm1 = t[o], x0 = t[o + 1], x1 = t[o + 2], x2 = t[o + 3];
    const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
    const a = f(f(w + v) + f(f(x2 - x0) * 0.5)), bNeg = f(w + a);
    return f(f(f(f(f(f(a * pf) - bNeg) * pf) + c) * pf) + x0);
  }
  // readWave with the fraction in this.wave[0], into this.wave[into]
  readWaveCore(x, y, z, pi, into) {
    const r = this.wave, pf = r[0], i = x + y * 8 + z * 64, t = this.waveTables[i], o = this.waveOffsets[i] + pi;
    const xm1 = t[o], x0 = t[o + 1], x1 = t[o + 2], x2 = t[o + 3];
    const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
    const a = f(f(w + v) + f(f(x2 - x0) * 0.5)), bNeg = f(w + a);
    r[into] = f(f(f(f(f(f(a * pf) - bNeg) * pf) + c) * pf) + x0);
  }
  render(p, output, aux, enveloped) {
    const size = output.length, f0Target = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    // onePole, trunc and clampWave written out (#2744), the same steps
    const xPreLp = f(this.xPreLp + f(f(0.2) * f(f(p.timbre * f(6.9999)) - this.xPreLp)));
    const yPreLp = f(this.yPreLp + f(f(0.2) * f(f(p.morph * f(6.9999)) - this.yPreLp)));
    const zPreLp = f(this.zPreLp + f(f(0.05) * f(f(p.harmonics * f(6.9999)) - this.zPreLp)));
    this.xPreLp = xPreLp; this.yPreLp = yPreLp; this.zPreLp = zPreLp;
    const quantization = Math.min(Math.max(f(zPreLp - 3), 0), 1);
    const lpCoefficient = Math.min(Math.max(f(f(2 * f0Target) * f(4 - f(3 * quantization))), f(0.01)), f(0.1));
    const xi = xPreLp | 0, yi = yPreLp | 0, zi = zPreLp | 0;
    let xf = f(xPreLp - xi), yf = f(yPreLp - yi), zf = f(zPreLp - zi);
    let c = f(f(xf - 0.5) * 16);
    xf = f(xf + f(quantization * f(f((c < -0.5 ? -0.5 : c > 0.5 ? 0.5 : c) + 0.5) - xf)));
    c = f(f(yf - 0.5) * 16);
    yf = f(yf + f(quantization * f(f((c < -0.5 ? -0.5 : c > 0.5 ? 0.5 : c) + 0.5) - yf)));
    c = f(f(zf - 0.5) * 16);
    zf = f(zf + f(quantization * f(f((c < -0.5 ? -0.5 : c > 0.5 ? 0.5 : c) + 0.5) - zf)));
    let xmV = this.previousX, xmI = f(f(f(xi + xf) - xmV) / size), ymV = this.previousY, ymI = f(f(f(yi + yf) - ymV) / size);
    let zmV = this.previousZ, zmI = f(f(f(zi + zf) - zmV) / size), fmV = this.previousF0, fmI = f(f(f0Target - fmV) / size);
    // onePole, trunc and lerp written out, the state in locals for the block, readWave through its register (#2744: a number into or out of a call
    // that is not inlined is a box); the same steps in the same order
    const r = this.wave;
    let xLp = this.xLp, yLp = this.yLp, zLp = this.zLp, phase = this.phase, diffLp = this.diffLp, diffPrevious = this.diffPrevious;
    for (let n = 0; n < size; n++) {
      const f0 = (fmV = f(fmV + fmI));
      const gain = f(f(1 / f(f0 * 131072)) * f(f(0.95) - f0));
      const cutoff = Math.min(f(128 * f0), 1);
      xmV = f(xmV + xmI); xLp = f(xLp + f(lpCoefficient * f(xmV - xLp)));
      ymV = f(ymV + ymI); yLp = f(yLp + f(lpCoefficient * f(ymV - yLp)));
      zmV = f(zmV + zmI); zLp = f(zLp + f(lpCoefficient * f(zmV - zLp)));
      const xInt = xLp | 0, yInt = yLp | 0, zInt = zLp | 0;
      const xFrac = f(xLp - xInt), yFrac = f(yLp - yInt), zFrac = f(zLp - zInt);
      phase = f(phase + f0);
      if (phase >= 1) phase = f(phase - 1);
      const pp = f(phase * 128), pInt = pp | 0;
      r[0] = f(pp - pInt);
      const x0 = xInt, x1 = xInt + 1, y0 = yInt, y1 = yInt + 1;
      let z0 = zInt, z1 = zInt + 1;
      if (z0 >= 4) z0 = 7 - z0;
      if (z1 >= 4) z1 = 7 - z1;
      this.readWaveCore(x0, y0, z0, pInt, 1); this.readWaveCore(x1, y0, z0, pInt, 2);
      const xy0z0 = f(r[1] + f(f(r[2] - r[1]) * xFrac));
      this.readWaveCore(x0, y1, z0, pInt, 1); this.readWaveCore(x1, y1, z0, pInt, 2);
      const xy1z0 = f(r[1] + f(f(r[2] - r[1]) * xFrac));
      const xyz0 = f(xy0z0 + f(f(xy1z0 - xy0z0) * yFrac));
      this.readWaveCore(x0, y0, z1, pInt, 1); this.readWaveCore(x1, y0, z1, pInt, 2);
      const xy0z1 = f(r[1] + f(f(r[2] - r[1]) * xFrac));
      this.readWaveCore(x0, y1, z1, pInt, 1); this.readWaveCore(x1, y1, z1, pInt, 2);
      const xy1z1 = f(r[1] + f(f(r[2] - r[1]) * xFrac));
      const xyz1 = f(xy0z1 + f(f(xy1z1 - xy0z1) * yFrac));
      let mix = f(xyz0 + f(f(xyz1 - xyz0) * zFrac));
      diffLp = f(diffLp + f(cutoff * f(f(mix - diffPrevious) - diffLp)));
      diffPrevious = mix;
      mix = f(diffLp * gain);
      output[n] = mix;
      aux[n] = f((f(mix * 32) | 0) / 32);
    }
    this.xLp = xLp; this.yLp = yLp; this.zLp = zLp; this.phase = phase; this.diffLp = diffLp; this.diffPrevious = diffPrevious;
    this.previousX = xmV; this.previousY = ymV; this.previousZ = zmV; this.previousF0 = fmV;   // the interpolated values back (Interp written out, #2744)
    return enveloped;
  }
}
