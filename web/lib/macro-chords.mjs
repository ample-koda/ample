// Twin of src/Ample.Audio/Mutable/Plaits/Chords.cs, ChordEngine.cs and WavetableEngine.cs (Plaits by Emilie Gillet, MIT; ported for the macro
// block): the chord bank, the divide-down string synth, the wavetable oscillator, and the engines 13 (wavetable) and 14 (chords).
import { f, trunc, constrain, semitonesToRatio, Interp, HysteresisQuantizer2, onePole, thisBlepSample, nextBlepSample } from './macro-stmlib.mjs';
import { noteToFrequency, A0, MAX_FREQUENCY } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';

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
  constructor() { this.quantizer = new HysteresisQuantizer2(); this.sortedRatios = new Float32Array(NUM_NOTES); this.chords = CHORDS; this.ratios = new Float32Array(0); this.noteCount = []; }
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
        this.ratios[i * NUM_NOTES + j] = semitonesToRatio(this.chords[i][j]);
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
  setChord(parameter) { this.quantizer.process(f(parameter * f(1.02))); }
  sort() {
    for (let i = 0; i < NUM_NOTES; i++) {
      let r = this.ratio(i);
      while (r > 2) r = f(r * 0.5);
      this.sortedRatios[i] = r;
    }
    this.sortedRatios.sort();
  }
  computeChordInversion(inversion, ratiosOut, amplitudes) {
    const baseIndex = this.chordIndex * NUM_NOTES;
    inversion = f(inversion * 20);
    const ii = trunc(inversion), fr = f(inversion - ii);
    const numRotations = trunc(ii / NUM_NOTES), rotatedNote = ii % NUM_NOTES;
    const baseGain = 0.25;
    let mask = 0;
    for (let i = 0; i < NUM_NOTES; i++) {
      const transposition = f(0.25 * (1 << trunc((NUM_NOTES - 1 + ii - i) / NUM_NOTES)));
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
  constructor() { this.registration = new Float32Array(7); }
  init() { this.phase = 0; this.nextSample = 0; this.segment = 0; this.frequency = f(0.001); this.saw8Gain = 0; this.saw4Gain = 0; this.saw2Gain = 0; this.saw1Gain = 0; }
  render(fr, unshifted, gain, output) {
    const size = output.length;
    fr = f(fr * 8);
    let shift = 0;
    while (fr > 0.5) { shift += 2; fr = f(fr * 0.5); }
    if (shift >= 8) return;
    const r = this.registration;
    r.fill(0, 0, shift);
    r.set(unshifted.subarray(0, 7 - shift), shift);
    const fm = new Interp(this, 'frequency', fr, size);
    const s8 = new Interp(this, 'saw8Gain', f(f(r[0] + f(2 * r[1])) * gain), size);
    const s4 = new Interp(this, 'saw4Gain', f(f(f(r[2] - r[1]) + f(2 * r[3])) * gain), size);
    const s2 = new Interp(this, 'saw2Gain', f(f(f(r[4] - r[3]) + f(2 * r[5])) * gain), size);
    const s1 = new Interp(this, 'saw1Gain', f(f(r[6] - r[5]) * gain), size);
    let p = this.phase, next = this.nextSample, seg = this.segment;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fq = fm.next(), g8 = s8.next(), g4 = s4.next(), g2 = s2.next(), g1 = s1.next();
      p = f(p + fq);
      let nextSegment = trunc(p);
      if (nextSegment !== seg) {
        let d = 0;
        if (nextSegment === 8) { p = f(p - 8); nextSegment -= 8; d = f(d - g8); }
        if ((nextSegment & 3) === 0) d = f(d - g4);
        if ((nextSegment & 1) === 0) d = f(d - g2);
        d = f(d - g1);
        if (d !== 0) {
          const t = f(f(p - nextSegment) / fq);
          ts = f(ts + f(thisBlepSample(t) * d));
          next = f(next + f(nextBlepSample(t) * d));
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
  }
}

/** A wave of a wavetable: [table (Int16Array), offset]. */
export class WavetableOscillator {
  constructor(size, numWaves, approximateScale = true, attenuateHighFrequencies = true) {
    this.size = size; this.numWaves = numWaves; this.approximateScale = approximateScale; this.attenuate = attenuateHighFrequencies;
  }
  init() { this.phase = 0; this.frequency = 0; this.amplitude = 0; this.waveform = 0; this.lp = 0; this.diffLp = 0; this.diffPrevious = 0; }
  render(fr, amp, wave, wavetable, output) {
    const size = output.length;
    fr = constrain(fr, f(0.0000001), MAX_FREQUENCY);
    if (this.attenuate) amp = f(amp * f(1 - f(2 * fr)));
    if (this.approximateScale) amp = f(amp * f(1 / f(fr * 131072)));
    const fm = new Interp(this, 'frequency', fr, size), am = new Interp(this, 'amplitude', amp, size);
    const wm = new Interp(this, 'waveform', f(wave * f(this.numWaves - f(1.0001))), size);
    let l = this.lp, ph = this.phase;
    for (let n = 0; n < size; n++) {
      const f0 = fm.next();
      const cutoff = Math.min(f(this.size * f0), 1);
      const scale = this.approximateScale ? 1 : f(1 / f(f0 * 131072));
      ph = f(ph + f0);
      if (ph >= 1) ph = f(ph - 1);
      const w = wm.next(), wi = trunc(w), wf = f(w - wi);
      const pp = f(ph * this.size), pi = trunc(pp), pf = f(pp - pi);
      const x0 = readWave(wavetable[wi], pi, pf), x1 = readWave(wavetable[wi + 1], pi, pf);
      const s = f(f(x0 + f(f(x1 - x0) * wf)) * scale);
      this.diffLp = onePole(this.diffLp, f(s - this.diffPrevious), cutoff);
      this.diffPrevious = s;
      l = onePole(l, this.diffLp, cutoff);
      output[n] = f(output[n] + f(am.next() * l));
    }
    this.lp = l; this.phase = ph;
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
    this.morphLp = onePole(this.morphLp, p.morph, f(0.1));
    this.timbreLp = onePole(this.timbreLp, p.timbre, f(0.1));
    this.chords.setChord(p.harmonics);
    let registration = Math.max(f(1 - f(this.morphLp * f(2.15))), 0);
    registration = f(registration * f(8 - f(1.001)));
    const ri = trunc(registration), rf = f(registration - ri);
    for (let i = 0; i < 6; i++) { const a = REGISTRATIONS[ri][i], b = REGISTRATIONS[ri + 1][i]; this.harmonics[i] = f(a + f(f(b - a) * rf)); }
    this.harmonics[6] = 0;
    const auxMask = this.chords.computeChordInversion(this.timbreLp, this.ratios, this.noteAmplitudes);
    output.fill(0); aux.fill(0);
    const f0 = f(noteToFrequency(p.note) * f(0.998));
    const waveform = Math.max(f(f(this.morphLp - f(0.535)) * f(2.15)), 0);
    for (let note = 0; note < NUM_VOICES; note++) {
      const wtAmount = constrain(f(50 * f(this.morphLp - FADE_POINT[note])), 0, 1);
      let ddAmount = f(1 - wtAmount);
      const destination = ((1 << note) & auxMask) !== 0 ? aux : output;
      const noteF0 = f(f0 * this.ratios[note]);
      const ddGain = constrain(f(4 - f(noteF0 * 32)), 0, 1);
      ddAmount = f(ddAmount * ddGain);
      if (wtAmount !== 0) this.wavetableVoice[note].render(f(noteF0 * f(1.004)), f(this.noteAmplitudes[note] * wtAmount), waveform, chordWaves(), destination);
      if (ddAmount !== 0) this.divideDown[note].render(noteF0, this.harmonics, f(this.noteAmplitudes[note] * ddAmount), destination);
    }
    for (let i = 0; i < output.length; i++) { output[i] = f(output[i] + aux[i]); aux[i] = f(aux[i] * 3); }
    return enveloped;
  }
}

function clampWave(x, amount) { x = f(x - 0.5); x = f(x * amount); x = constrain(x, -0.5, 0.5); return f(x + 0.5); }
export class WavetableEngine extends Engine {
  constructor() { super(); this.waveTables = new Array(256); this.waveOffsets = new Int32Array(256); }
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
  render(p, output, aux, enveloped) {
    const size = output.length, f0Target = noteToFrequency(p.note);
    this.xPreLp = onePole(this.xPreLp, f(p.timbre * f(6.9999)), f(0.2));
    this.yPreLp = onePole(this.yPreLp, f(p.morph * f(6.9999)), f(0.2));
    this.zPreLp = onePole(this.zPreLp, f(p.harmonics * f(6.9999)), f(0.05));
    const quantization = Math.min(Math.max(f(this.zPreLp - 3), 0), 1);
    const lpCoefficient = Math.min(Math.max(f(f(2 * f0Target) * f(4 - f(3 * quantization))), f(0.01)), f(0.1));
    const xi = trunc(this.xPreLp), yi = trunc(this.yPreLp), zi = trunc(this.zPreLp);
    let xf = f(this.xPreLp - xi), yf = f(this.yPreLp - yi), zf = f(this.zPreLp - zi);
    xf = f(xf + f(quantization * f(clampWave(xf, 16) - xf)));
    yf = f(yf + f(quantization * f(clampWave(yf, 16) - yf)));
    zf = f(zf + f(quantization * f(clampWave(zf, 16) - zf)));
    const xm = new Interp(this, 'previousX', f(xi + xf), size), ym = new Interp(this, 'previousY', f(yi + yf), size);
    const zm = new Interp(this, 'previousZ', f(zi + zf), size), fm = new Interp(this, 'previousF0', f0Target, size);
    for (let n = 0; n < size; n++) {
      const f0 = fm.next();
      const gain = f(f(1 / f(f0 * 131072)) * f(f(0.95) - f0));
      const cutoff = Math.min(f(128 * f0), 1);
      this.xLp = onePole(this.xLp, xm.next(), lpCoefficient);
      this.yLp = onePole(this.yLp, ym.next(), lpCoefficient);
      this.zLp = onePole(this.zLp, zm.next(), lpCoefficient);
      const xInt = trunc(this.xLp), yInt = trunc(this.yLp), zInt = trunc(this.zLp);
      const xFrac = f(this.xLp - xInt), yFrac = f(this.yLp - yInt), zFrac = f(this.zLp - zInt);
      this.phase = f(this.phase + f0);
      if (this.phase >= 1) this.phase = f(this.phase - 1);
      const pp = f(this.phase * 128), pInt = trunc(pp), pFrac = f(pp - pInt);
      const x0 = xInt, x1 = xInt + 1, y0 = yInt, y1 = yInt + 1;
      let z0 = zInt, z1 = zInt + 1;
      if (z0 >= 4) z0 = 7 - z0;
      if (z1 >= 4) z1 = 7 - z1;
      const lerp = (a, b, t) => f(a + f(f(b - a) * t));
      const xy0z0 = lerp(this.readWave(x0, y0, z0, pInt, pFrac), this.readWave(x1, y0, z0, pInt, pFrac), xFrac);
      const xy1z0 = lerp(this.readWave(x0, y1, z0, pInt, pFrac), this.readWave(x1, y1, z0, pInt, pFrac), xFrac);
      const xyz0 = lerp(xy0z0, xy1z0, yFrac);
      const xy0z1 = lerp(this.readWave(x0, y0, z1, pInt, pFrac), this.readWave(x1, y0, z1, pInt, pFrac), xFrac);
      const xy1z1 = lerp(this.readWave(x0, y1, z1, pInt, pFrac), this.readWave(x1, y1, z1, pInt, pFrac), xFrac);
      const xyz1 = lerp(xy0z1, xy1z1, yFrac);
      let mix = lerp(xyz0, xyz1, zFrac);
      this.diffLp = onePole(this.diffLp, f(mix - this.diffPrevious), cutoff);
      this.diffPrevious = mix;
      mix = f(this.diffLp * gain);
      output[n] = mix;
      aux[n] = f(trunc(f(mix * 32)) / 32);
    }
    return enveloped;
  }
}
