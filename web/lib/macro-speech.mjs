// Twin of src/Ample.Audio/Mutable/Plaits/SpeechEngine.cs, SpeechSynths.cs and LpcSpeech.cs (Plaits by Emilie Gillet, MIT; ported for the macro
// block): the naive formant synth, the SAM-style synth, the LPC synth with its word banks, and engine 15 that blends them.
import { f, trunc, constrain, semitonesToRatio, Interp, Svf, DIRTY, BP, HysteresisQuantizer2, thisBlepSample, nextBlepSample } from './macro-stmlib.mjs';
import { noteToFrequency, sineRaw, toUint, Oscillator, IMPULSE_TRAIN, A0, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';

// [phoneme][register][formant] = [frequency, amplitude]
const NAIVE_PHONEMES = [
  [[[74, 255], [83, 114], [97, 90], [98, 90], [100, 25]], [[75, 255], [84, 128], [100, 114], [101, 101], [103, 20]],
    [[76, 255], [85, 128], [100, 18], [102, 16], [104, 3]], [[79, 255], [85, 161], [101, 25], [104, 4], [110, 0]],
    [[79, 255], [85, 128], [101, 6], [106, 25], [110, 0]]],
  [[[67, 255], [91, 64], [98, 90], [101, 64], [102, 32]], [[67, 255], [92, 51], [99, 64], [103, 51], [105, 25]],
    [[69, 255], [93, 51], [100, 32], [102, 25], [103, 25]], [[67, 255], [91, 16], [100, 8], [103, 4], [110, 0]],
    [[65, 255], [95, 25], [101, 45], [105, 2], [110, 0]]],
  [[[59, 255], [92, 8], [99, 40], [102, 20], [104, 10]], [[61, 255], [94, 45], [101, 32], [103, 25], [105, 8]],
    [[60, 255], [93, 16], [101, 16], [104, 4], [105, 4]], [[65, 255], [92, 25], [100, 8], [105, 4], [110, 0]],
    [[60, 255], [96, 64], [101, 12], [106, 12], [110, 1]]],
  [[[67, 255], [78, 72], [98, 22], [99, 25], [101, 2]], [[67, 255], [79, 80], [99, 64], [101, 64], [102, 12]],
    [[68, 255], [79, 80], [100, 12], [102, 20], [103, 5]], [[69, 255], [79, 90], [101, 40], [104, 10], [110, 0]],
    [[69, 255], [79, 72], [101, 20], [106, 20], [110, 0]]],
  [[[65, 255], [74, 25], [98, 6], [100, 10], [101, 4]], [[65, 255], [74, 25], [100, 36], [101, 51], [103, 12]],
    [[66, 255], [75, 25], [100, 18], [102, 8], [104, 5]], [[63, 255], [77, 64], [99, 8], [104, 2], [110, 0]],
    [[63, 255], [77, 40], [100, 4], [106, 2], [110, 0]]],
];
const CLICK_SAMPLES = trunc(f(48000 * f(0.05)));

export class NaiveSpeechSynth {
  constructor() { this.pulse = new Oscillator(); this.filter = [new Svf(), new Svf(), new Svf(), new Svf(), new Svf()]; this.coloration = new Svf(); }
  init() {
    this.pulse.init(); this.clickDuration = 0;
    for (const s of this.filter) s.init();
    this.coloration.init();
    this.coloration.setFQ(DIRTY, f(800 / 48000), 0.5);
  }
  render(click, frequency, phoneme, register, excitation, output) {
    const size = output.length;
    if (click) this.clickDuration = CLICK_SAMPLES;
    this.clickDuration -= Math.min(this.clickDuration, size);
    if (this.clickDuration !== 0) frequency = f(frequency * 0.5);
    this.pulse.render(IMPULSE_TRAIN, frequency, 0.5, excitation);
    this.coloration.processBuffer(BP, excitation, excitation);
    for (let i = 0; i < size; i++) excitation[i] = f(excitation[i] * 4);
    const p = f(phoneme * f(5 - f(1.001))), r = f(register * f(5 - f(1.001)));
    const pI = trunc(p), pF = f(p - pI), rI = trunc(r), rF = f(r - rI);
    output.fill(0);
    const P = NAIVE_PHONEMES;
    for (let i = 0; i < 5; i++) {
      const lerp = (k, pi) => f(P[pi][rI][i][k] + f((P[pi][rI + 1][i][k] - P[pi][rI][i][k]) * rF));
      const p0f = lerp(0, pI), p1f = lerp(0, pI + 1);
      let fr = f(p0f + f(f(p1f - p0f) * pF));
      const p0a = lerp(1, pI), p1a = lerp(1, pI + 1);
      const a = f(f(p0a + f(f(p1a - p0a) * pF)) / 256);
      if (fr >= 160) fr = 160;
      fr = f(A0 * semitonesToRatio(f(fr - 33)));
      if (this.clickDuration !== 0 && i === 0) fr = f(fr * 0.5);
      this.filter[i].setFQ(DIRTY, fr, 20);
      this.filter[i].processAdd(BP, excitation, output, a);
    }
  }
}

const SAM_PHONEMES = [
  [[60, 15], [90, 13], [200, 1]], [[40, 13], [114, 12], [139, 6]], [[33, 14], [155, 12], [209, 7]],
  [[22, 13], [189, 10], [247, 8]], [[51, 15], [99, 12], [195, 1]], [[29, 13], [65, 8], [180, 0]],
  [[13, 12], [103, 3], [182, 0]], [[20, 15], [114, 3], [213, 0]], [[13, 7], [164, 3], [222, 14]],
  [[13, 9], [121, 9], [254, 0]], [[40, 12], [112, 10], [114, 5]], [[24, 13], [54, 8], [157, 0]],
  [[33, 14], [155, 12], [166, 7]], [[36, 14], [83, 8], [249, 1]], [[40, 14], [114, 12], [139, 6]],
  [[13, 5], [58, 5], [182, 5]], [[13, 7], [164, 10], [222, 14]], [[13, 7], [164, 10], [222, 14]],
];
const FORMANT_AMPLITUDE = Float32Array.from([
  0.03125000, 0.03756299, 0.04515131, 0.05427259, 0.06523652, 0.07841532, 0.09425646, 0.11329776,
  0.13618570, 0.16369736, 0.19676682, 0.23651683, 0.28429697, 0.34172946, 0.41076422, 0.49374509,
]);

export class SamSpeechSynth {
  constructor() { this.formantPhase = new Uint32Array(3); this.formantFrequency = new Uint32Array(3); this.formantAmplitude = new Float32Array(3); }
  init() {
    this.phase = 0; this.frequencyState = 0; this.pulseNextSample = 0; this.pulseLp = 0; this.formantPhase.fill(0);
    this.consonantSamples = 0; this.consonantIndex = 0;
  }
  interpolatePhonemeData(phoneme, formantShift) {
    const pI = trunc(phoneme), pF = f(phoneme - pI);
    formantShift = f(1 + f(formantShift * 2.5));
    for (let i = 0; i < 3; i++) {
      const f1 = SAM_PHONEMES[pI][i][0], f2 = SAM_PHONEMES[pI + 1][i][0];
      let fr = f(f1 + f(f(f2 - f1) * pF));
      fr = f(fr * f(f(f(8 * formantShift) * 4294967296) / 48000));
      this.formantFrequency[i] = toUint(fr);
      const a1 = FORMANT_AMPLITUDE[SAM_PHONEMES[pI][i][1]], a2 = FORMANT_AMPLITUDE[SAM_PHONEMES[pI + 1][i][1]];
      this.formantAmplitude[i] = f(a1 + f(f(a2 - a1) * pF));
    }
  }
  render(consonant, frequency, vowel, formantShift, excitation, output) {
    const size = output.length;
    if (frequency >= 0.0625) frequency = 0.0625;
    if (consonant) {
      this.consonantSamples = CLICK_SAMPLES;
      const r = trunc(f(f(f(vowel + f(3 * frequency)) + f(7 * formantShift)) * 8));
      this.consonantIndex = r % 8;
    }
    this.consonantSamples -= Math.min(this.consonantSamples, size);
    const phoneme = this.consonantSamples !== 0 ? f(this.consonantIndex + 9) : f(vowel * f(9 - f(1.0001)));
    this.interpolatePhonemeData(phoneme, formantShift);
    const ff = this.formantFrequency, fa = this.formantAmplitude, fp = this.formantPhase;
    const fm = new Interp(this, 'frequencyState', frequency, size);
    let pulseNext = this.pulseNextSample;
    for (let n = 0; n < size; n++) {
      let pulseThis = pulseNext;
      pulseNext = 0;
      const fr = fm.next();
      this.phase = f(this.phase + fr);
      if (this.phase >= 1) {
        this.phase = f(this.phase - 1);
        const t = f(this.phase / fr);
        fp[0] = toUint(f(t * f(ff[0]))); fp[1] = toUint(f(t * f(ff[1]))); fp[2] = toUint(f(t * f(ff[2])));
        pulseThis = f(pulseThis - thisBlepSample(t));
        pulseNext = f(pulseNext - nextBlepSample(t));
      } else {
        fp[0] = fp[0] + ff[0]; fp[1] = fp[1] + ff[1]; fp[2] = fp[2] + ff[2];
      }
      pulseNext = f(pulseNext + this.phase);
      const d = f(f(pulseThis - 0.5) - this.pulseLp);
      this.pulseLp = f(this.pulseLp + f(Math.min(f(16 * fr), 1) * d));
      excitation[n] = d;
      let s = 0;
      s = f(s + f(sineRaw(fp[0]) * fa[0]));
      s = f(s + f(sineRaw(fp[1]) * fa[1]));
      s = f(s + f(sineRaw(fp[2]) * fa[2]));
      s = f(s * f(1 - this.phase));
      output[n] = s;
    }
    this.pulseNextSample = pulseNext;
  }
}

/** An LPC frame: [energy, period, k0..k9]. */
export class LpcSpeechSynth {
  constructor(random) { this.random = random; this.k = new Float32Array(10); this.s = new Float32Array(11); this.e = new Float32Array(11); }
  init() {
    this.phase = 0; this.frequency = f(0.0125); this.noiseEnergy = 0; this.pulseEnergy = 0; this.nextSample = 0; this.pulseIndex = 0;
    this.k.fill(0); this.s.fill(0);
  }
  render(prosodyAmount, pitchShift, excitation, output, at, count) {
    const baseF0 = f(0.0125);
    const d = f(this.frequency - baseF0);
    let fr = f(f(baseF0 + f(d * prosodyAmount)) * pitchShift);
    fr = constrain(fr, 0, 0.5);
    const pulse = tables().lpcExcitationPulse, k = this.k, s = this.s, e = this.e;
    let next = this.nextSample;
    for (let n = 0; n < count; n++) {
      this.phase = f(this.phase + fr);
      let ts = next;
      next = 0;
      if (this.phase >= 1) {
        this.phase = f(this.phase - 1);
        const resetTime = f(this.phase / fr);
        const resetSample = trunc(f(32 * resetTime));
        let discontinuity = 0;
        if (this.pulseIndex < pulse.length) {
          this.pulseIndex -= resetSample;
          discontinuity = f(f(pulse[this.pulseIndex] / 128) * this.pulseEnergy);
        }
        ts = f(ts + f(-discontinuity * thisBlepSample(resetTime)));
        next = f(next + f(-discontinuity * nextBlepSample(resetTime)));
        this.pulseIndex = resetSample;
      }
      e[10] = this.random.getSample() > 0 ? this.noiseEnergy : -this.noiseEnergy;
      if (this.pulseIndex < pulse.length) {
        next = f(next + f(f(pulse[this.pulseIndex] / 128) * this.pulseEnergy));
        this.pulseIndex += 32;
      }
      e[10] = f(e[10] + ts);
      e[10] = f(e[10] * 1.5);
      for (let i = 9; i >= 0; i--) e[i] = f(e[i + 1] - f(k[i] * s[i]));
      e[0] = constrain(e[0], -2, 2);
      for (let i = 9; i >= 1; i--) s[i] = f(s[i - 1] + f(k[i - 1] * e[i - 1]));
      s[0] = e[0];
      excitation[at + n] = e[10];
      output[at + n] = e[0];
    }
    this.nextSample = next;
  }
  playFrameAt(frames, frame, interpolate) {
    const integral = trunc(frame);
    let fractional = f(frame - integral);
    if (!interpolate) fractional = 0;
    this.playFrame(frames[integral], frames[Math.min(integral + 1, frames.length - 1)], fractional);
  }
  playFrame(f1, f2, blend) {
    const fr1 = f1[1] === 0 ? this.frequency : f(1 / f1[1]), fr2 = f2[1] === 0 ? this.frequency : f(1 / f2[1]);
    this.frequency = f(fr1 + f(f(fr2 - fr1) * blend));
    const e1 = f(f1[0] / 256), e2 = f(f2[0] / 256);
    const n1 = f1[1] === 0 ? e1 : 0, n2 = f2[1] === 0 ? e2 : 0;
    this.noiseEnergy = f(n1 + f(f(n2 - n1) * blend));
    const p1 = f1[1] !== 0 ? e1 : 0, p2 = f2[1] !== 0 ? e2 : 0;
    this.pulseEnergy = f(p1 + f(f(p2 - p1) * blend));
    for (let i = 0; i < 10; i++) {
      const scale = i < 2 ? 32768 : 128, a = f(f1[2 + i] / scale), b = f(f2[2 + i] / scale);
      this.k[i] = f(a + f(f(b - a) * blend));
    }
  }
}

const ENERGY_LUT = [0x00, 0x02, 0x03, 0x04, 0x05, 0x07, 0x0a, 0x0f, 0x14, 0x20, 0x29, 0x39, 0x51, 0x72, 0xa1, 0xff];
const PERIOD_LUT = [
  0, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 45, 47, 49, 51, 53,
  54, 57, 59, 61, 63, 66, 69, 71, 73, 77, 79, 81, 85, 87, 92, 95, 99, 102, 106, 110, 115, 119, 123, 128, 133, 138, 143, 149, 154, 160,
];
const K_LUTS = [
  [-32064, -31872, -31808, -31680, -31552, -31424, -31232, -30848, -30592, -30336, -30016, -29696, -29376, -28928, -28480, -27968,
    -26368, -24256, -21632, -18368, -14528, -10048, -5184, 0, 5184, 10048, 14528, 18368, 21632, 24256, 26368, 27968],
  [-20992, -19328, -17536, -15552, -13440, -11200, -8768, -6272, -3712, -1088, 1536, 4160, 6720, 9216, 11584, 13824,
    15936, 17856, 19648, 21248, 22656, 24000, 25152, 26176, 27072, 27840, 28544, 29120, 29632, 30080, 30464, 32384],
  [-110, -97, -83, -70, -56, -43, -29, -16, -2, 11, 25, 38, 52, 65, 79, 92],
  [-82, -68, -54, -40, -26, -12, 1, 15, 29, 43, 57, 71, 85, 99, 113, 126],
  [-82, -70, -59, -47, -35, -24, -12, -1, 11, 23, 34, 46, 57, 69, 81, 92],
  [-64, -53, -42, -31, -20, -9, 3, 14, 25, 36, 47, 58, 69, 80, 91, 102],
  [-77, -65, -53, -41, -29, -17, -5, 7, 19, 31, 43, 55, 67, 79, 90, 102],
  [-64, -40, -16, 7, 31, 55, 79, 102],
  [-64, -44, -24, -4, 16, 37, 57, 77],
  [-51, -33, -15, 4, 22, 32, 59, 77],
];
const K_BITS = [5, 5, 4, 4, 4, 4, 4, 3, 3, 3];
const reverseByte = (b) => {
  let x = b;
  x = ((x >> 4) | (x << 4)) & 0xff;
  x = ((x & 0xcc) >> 2) | ((x & 0x33) << 2);
  x = ((x & 0xaa) >> 1) | ((x & 0x55) << 1);
  return x & 0xff;
};
class BitStream {
  constructor(data, position) { this.data = data; this.position = position; this.available = 0; this.bits = 0; }
  flush() { while (this.available !== 0) this.getBits(1); }
  getBits(numBits) {
    let shift = numBits;
    if (numBits > this.available) {
      this.bits = (this.bits << this.available) & 0xffff;
      shift -= this.available;
      this.bits |= reverseByte(this.data[this.position++]);
      this.available += 8;
    }
    this.bits = (this.bits << shift) & 0xffff;
    const result = (this.bits >> 8) & 0xff;
    this.bits &= 0xff;
    this.available -= numBits;
    return result;
  }
}

export class LpcSpeechSynthWordBank {
  constructor() { this.wordBoundaries = new Int32Array(32); this.frames = Array.from({ length: 1024 }, () => new Array(12).fill(0)); this.reset(); }
  reset() { this.loadedBank = -1; this.numFrames = 0; this.numWords = 0; this.wordBoundaries.fill(0); }
  /** Returns [start, end]. */
  getWordBoundaries(address) {
    if (this.numWords === 0) return [-1, -1];
    let word = trunc(f(address * this.numWords));
    if (word >= this.numWords) word = this.numWords - 1;
    return [this.wordBoundaries[word], this.wordBoundaries[word + 1] - 1];
  }
  load(bank) {
    const banks = tables().lpcWordBanks;
    if (bank === this.loadedBank || bank >= banks.length) return false;
    this.numFrames = 0; this.numWords = 0;
    const data = banks[bank];
    let at = 0;
    while (at < data.length) {
      this.wordBoundaries[this.numWords] = this.numFrames;
      at += this.loadNextWord(data, at);
      ++this.numWords;
    }
    this.wordBoundaries[this.numWords] = this.numFrames;
    this.loadedBank = bank;
    return true;
  }
  loadNextWord(data, start) {
    const bits = new BitStream(data, start);
    let energy = 0, period = 0;
    const k = new Array(10).fill(0);
    for (;;) {
      const e = bits.getBits(4);
      if (e === 0) energy = 0;
      else if (e === 0xf) { bits.flush(); break; }
      else {
        energy = ENERGY_LUT[e];
        const repeat = bits.getBits(1) !== 0;
        period = PERIOD_LUT[bits.getBits(6)];
        if (!repeat) {
          for (let i = 0; i < 4; i++) k[i] = K_LUTS[i][bits.getBits(K_BITS[i])];
          if (period !== 0) for (let i = 4; i < 10; i++) k[i] = K_LUTS[i][bits.getBits(K_BITS[i])];
        }
      }
      this.frames[this.numFrames++] = [energy, period, ...k];
    }
    return bits.position - start;
  }
}

const LPC_PHONEMES = [
  [192, 80, -18368, 11584, 52, 29, 23, 14, -17, 79, 37, 4], [192, 80, -14528, 1536, 38, 29, 11, 14, -41, 79, 57, 4],
  [192, 80, 14528, 9216, 25, -54, -70, 36, 19, 79, 57, 22], [192, 80, -14528, -13440, 38, 57, 57, 14, -53, 7, 37, 77],
  [192, 80, -26368, 4160, 11, 15, -1, 36, -41, 31, 77, 22], [15, 0, 5184, 9216, -29, -12, 0, 0, 0, 0, 0, 0],
  [10, 0, 27968, 17856, 25, 43, -24, -20, -53, 55, -4, -51], [128, 160, 14528, -3712, -43, -26, -24, -20, -53, 55, -4, -51],
  [128, 160, 10048, 11584, -16, 15, 0, 0, 0, 0, 0, 0], [224, 100, 18368, -13440, -97, -26, -12, -53, -41, 7, 57, 32],
  [192, 80, -10048, 9216, -70, 15, 34, -20, -17, 31, -24, 22], [96, 160, -18368, 17856, -29, -12, -35, 3, -5, 7, 37, 22],
  [64, 80, -21632, -6272, -83, 29, 57, 3, -5, 7, 16, 32], [192, 80, 0, -1088, 11, -26, -24, -9, -5, 55, 37, 22],
  [64, 80, 21632, -17536, -97, 85, 57, -20, -17, 31, -4, 59],
];

export class LpcSpeechSynthController {
  constructor(wordBank, random) {
    this.wordBank = wordBank; this.synth = new LpcSpeechSynth(random);
    this.sample = new Float32Array(2); this.nextSample = new Float32Array(2); this.newSample = new Float32Array(2);
  }
  init() {
    this.clockPhase = 0; this.playbackFrame = -1; this.lastPlaybackFrame = -1; this.remainingFrameSamples = 0;
    this.sample.fill(0); this.nextSample.fill(0); this.gainState = 0; this.synth.init();
  }
  render(freeRunning, trigger, bank, frequency, prosodyAmount, speed, address, formantShift, gain, excitation, output) {
    const size = output.length;
    const rateRatio = semitonesToRatio(f(f(formantShift - 0.5) * 36));
    const rate = f(rateRatio / 6);
    const pitchShift = f(frequency / f(f(rateRatio * 100) / 48000));
    const formantStretch = formantShift < f(0.4) ? f(f(formantShift - f(0.4)) * -45) : formantShift > f(0.6) ? f(f(formantShift - f(0.6)) * -45) : 0;
    const timeStretch = semitonesToRatio(f(f(-speed * 24) + formantStretch));
    if (bank !== -1 && this.wordBank.load(bank)) { this.playbackFrame = -1; this.lastPlaybackFrame = -1; }
    const numFrames = bank === -1 ? 5 : this.wordBank.numFrames;
    const frames = bank === -1 ? LPC_PHONEMES : this.wordBank.frames;
    if (trigger) {
      if (bank === -1) {
        const r = trunc(f(f(f(address + f(3 * formantShift)) + f(7 * frequency)) * 8));
        this.playbackFrame = r % 10 + 5;
        this.lastPlaybackFrame = this.playbackFrame + 1;
      } else [this.playbackFrame, this.lastPlaybackFrame] = this.wordBank.getWordBoundaries(address);
      this.remainingFrameSamples = 0;
    }
    if (this.playbackFrame === -1 && this.remainingFrameSamples === 0) {
      this.synth.playFrameAt(frames, f(address * f(numFrames - f(1.0001))), true);
    } else {
      if (this.remainingFrameSamples === 0) {
        this.synth.playFrameAt(frames, this.playbackFrame, false);
        this.remainingFrameSamples = trunc(f(1200 * timeStretch));
        ++this.playbackFrame;
        if (this.playbackFrame >= this.lastPlaybackFrame) {
          const backToScan = bank === -1 || freeRunning;
          this.playbackFrame = backToScan ? -1 : this.lastPlaybackFrame;
        }
      }
      this.remainingFrameSamples -= Math.min(size, this.remainingFrameSamples);
    }
    const gm = new Interp(this, 'gainState', gain, size);
    const ns = this.nextSample, sm = this.sample, nw = this.newSample;
    for (let n = 0; n < size; n++) {
      let this0 = ns[0], this1 = ns[1];
      ns[0] = 0; ns[1] = 0;
      this.clockPhase = f(this.clockPhase + rate);
      if (this.clockPhase >= 1) {
        this.clockPhase = f(this.clockPhase - 1);
        const resetTime = f(this.clockPhase / rate);
        this.synth.render(prosodyAmount, pitchShift, nw, nw.subarray(1), 0, 1);
        const d0 = f(nw[0] - sm[0]), d1 = f(nw[1] - sm[1]);
        this0 = f(this0 + f(d0 * thisBlepSample(resetTime)));
        ns[0] = f(ns[0] + f(d0 * nextBlepSample(resetTime)));
        this1 = f(this1 + f(d1 * thisBlepSample(resetTime)));
        ns[1] = f(ns[1] + f(d1 * nextBlepSample(resetTime)));
        sm[0] = nw[0]; sm[1] = nw[1];
      }
      ns[0] = f(ns[0] + sm[0]);
      ns[1] = f(ns[1] + sm[1]);
      const g = gm.next();
      excitation[n] = f(this0 * g);
      output[n] = f(this1 * g);
    }
  }
}

export class SpeechEngine extends Engine {
  constructor() {
    super();
    this.wordBankQuantizer = new HysteresisQuantizer2(); this.naive = new NaiveSpeechSynth(); this.sam = new SamSpeechSynth();
    this.wordBank = new LpcSpeechSynthWordBank(); this.temp0 = new Float32Array(MAX_BLOCK_SIZE); this.temp1 = new Float32Array(MAX_BLOCK_SIZE);
    this.prosodyAmount = 0; this.speed = 0;
  }
  init(random) {
    this.sam.init(); this.naive.init(); this.wordBank.reset();
    this.lpc = new LpcSpeechSynthController(this.wordBank, random);
    this.lpc.init();
    this.wordBankQuantizer.init(6, f(0.1), false);
    this.prosodyAmount = 0; this.speed = 0;
  }
  reset() { this.wordBank.reset(); }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = noteToFrequency(p.note), group = f(p.harmonics * 6);
    const unpatched = (p.trigger & T_UNPATCHED) !== 0, rising = (p.trigger & T_RISING) !== 0;
    if (group <= 2) {
      enveloped = false;
      let blend = group;
      const t0 = this.temp0.subarray(0, size), t1 = this.temp1.subarray(0, size);
      if (group <= 1) this.naive.render(p.trigger === T_RISING, f0, p.morph, p.timbre, aux, output);
      else {
        this.lpc.render(unpatched, rising, -1, f0, 0, 0, p.morph, p.timbre, 1, aux, output);
        blend = f(2 - blend);
      }
      this.sam.render(p.trigger === T_RISING, f0, p.morph, p.timbre, t0, t1);
      blend = f(blend * f(blend * f(3 - f(2 * blend))));
      blend = f(blend * f(blend * f(3 - f(2 * blend))));
      for (let i = 0; i < size; i++) {
        aux[i] = f(aux[i] + f(f(t0[i] - aux[i]) * blend));
        output[i] = f(output[i] + f(f(t1[i] - output[i]) * blend));
      }
    } else {
      const bank = this.wordBankQuantizer.process(f(f(group - 2) * f(0.275))) - 1;
      const replayProsody = bank >= 0 && !unpatched;
      enveloped = replayProsody;
      this.lpc.render(unpatched, rising, bank, f0, this.prosodyAmount, this.speed, p.morph, p.timbre, replayProsody ? p.accent : 1, aux, output);
    }
    return enveloped;
  }
}
