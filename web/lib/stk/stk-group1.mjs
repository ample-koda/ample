// Twin of src/Ample.Audio/Stk/StkWinds.cs, StkStrings.cs and PhysicalModels.Group1.cs: the winds (flute, saxofony, brass, recorder, blowbotl, blowhole,
// whistle), the bowed string and the plucked strings (plucked, sitar, mandolin, guitar) of STK, step for step as the C# port. @ample:physical
// Ported from the Synthesis ToolKit in C++ (STK) by Perry R. Cook and Gary P. Scavone (MIT-style licence, see stk-core.mjs and THIRD-PARTY-NOTICES.md).
import {
  M, PI, TWO_PI, ONE_OVER_128, DelayL, DelayA, OneZero, Envelope, SineWave, BiQuad, Adsr, PoleZero, OnePoleGain, Iir, phaseDelay,
  REGISTER, expCore, sinCosCore, tanhCore, powCore, atan2Core, VOICE_OUT,
  numberOf, exactOf,
} from './stk-core.mjs';
import { MANDOLIN_RAW } from './stk-rawwaves.mjs';
import { SOUND_LEGACY } from '../sound-words.mjs';

const inRange = (v) => v >= 0.0 && v <= 128.0;

// The measured corrections of the exact tuning, the numbers of PhysicalTuning (src/Ample.Audio/Stk/StkTuning.cs), measured at 44.1 kHz by the spectral peak:
// the jet of the flute pulls the note 24 cents and a quarter sample up (2^(-24/1200) as a literal, so both runtimes read the same double); the open tonehole
// of blowhole (the default) takes 7.56 samples off the period.
export const FLUTE_RATIO = 0.9833884619739165, FLUTE_SAMPLES = 0.3, BLOWHOLE_OPEN = 7.56;

// how far a note is on the way from g5 to e6, 0 to 1 (StkFlute.HighOf)
const highOf = (f) => Math.min(1.0, Math.max(0.0, (f - 783.991) / (1318.510 - 783.991)));

export class Flute {
  constructor(rate, random, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.jetDelay = new DelayL(); this.boreDelay = new DelayL(); this.filter = new OnePoleGain(); this.dcBlock = new PoleZero();
    this.adsr = new Adsr(rate); this.vibrato = new SineWave(rate);
    const n = Math.trunc(rate / lowest);
    this.boreDelay.setMaximumDelay(n + 1);
    this.jetDelay.setMaximumDelay(n + 1);
    this.jetDelay.setDelay(49.0);
    this.vibrato.setFrequency(5.925);
    this.filter.setPole(0.7 - (0.1 * 22050.0 / rate));
    this.dcBlock.setBlockZero();
    this.adsr.setAllTimes(0.005, 0.01, 0.8, 0.010);
    this.endReflection = 0.5; this.jetReflection = 0.5; this.noiseGain = 0.15; this.vibratoGain = 0.05; this.jetRatio = 0.32; this.maxPressure = 0.0;
    this.outputGain = 0; this.boreDelayValue = 0; this.jetBase = 0;
    this.outputTrim = 1.0; this.chuckLoop = false; this.noiseFadeSamples = 0; this.releaseDamp = 1.0; this.released = false;
    this.tuneTable = null; this.attackSamples = 0; this.noiseDelaySamples = 0; this.noiseAge = 0;
    this.speakReflection = 0.0; this.speakSamples = 0; this.speakAge = 0; this.dampNow = 1.0; this.blowToSustain = false;
    this.primeLevel = 0.0; this.primePeriod = 1.0; this.primeAge = 0; this.primeLength = 0;
    this.highBreath = 1.0; this.highReflection = 0.0; this.highTo = 0.0; this.highNow = 0.0;   // HighNotes: from g5 to e6
    this.legato = false; this.glideSamples = 0; this.glideLeft = 0; this.boreNow = 0; this.jetNow = 0; this.boreTo = 0; this.jetTo = 0; this.boreStep = 0; this.jetStep = 0;
    this.jetDelay.clear(); this.boreDelay.clear(); this.filter.clear(); this.dcBlock.clear();
    this.setFrequency(220.0);
  }
  setFrequency(f) {
    f *= this.tuneOf(f);
    // STK's lengths; the jet keeps its length in exact too (a longer jet brings the low notes near the third harmonic)
    let legacy = (this.sampleRate / (f * 0.66666)) - this.filter.phaseDelay(f * 0.66666, this.sampleRate) - 1.0;
    // exact: the jet pulls the note up, the bore is made longer by a measured ratio and part of a sample (StkTuning)
    const last = f * 0.66666 * FLUTE_RATIO;
    let delay = this.exact ? (this.sampleRate / last) - this.filter.phaseDelay(last, this.sampleRate) - 1.0 + (FLUTE_SAMPLES * this.sampleRate / 44100.0) : legacy;
    // ChucK's flute (STK 4): the bore is the period of the jet's frequency less two samples, no filter delay taken off
    if (this.chuckLoop) { legacy = (this.sampleRate / (f * 0.66666)) - 2.0; delay = legacy; }
    this.boreDelayValue = delay;
    this.jetBase = legacy;
    if (this.glideSamples > 0 && this.adsr.value > 0.0) {
      // glide: bore and jet move to their new lengths in equal steps, one per sample
      this.boreTo = delay; this.jetTo = legacy * this.jetRatio;
      this.boreStep = (this.boreTo - this.boreNow) / this.glideSamples; this.jetStep = (this.jetTo - this.jetNow) / this.glideSamples;
      this.glideLeft = this.glideSamples;
      return;
    }
    this.glideLeft = 0; this.boreNow = delay; this.jetNow = legacy * this.jetRatio;
    this.boreDelay.setDelay(this.boreNow);
    this.jetDelay.setDelay(this.jetNow);
  }
  setJetDelay(ratio) { this.jetRatio = ratio; this.jetNow = this.jetBase * ratio; this.jetTo = this.jetNow; this.jetStep = 0.0; this.jetDelay.setDelay(this.jetNow); }
  // a preset's own tuning (StkFlute.TuneOf): pairs of Hz and cents, interpolated in Hz, held at both ends
  tuneOf(f) {
    const t = this.tuneTable;
    if (!t || t.length < 2) return 1.0;
    let cents = t[1];
    if (f >= t[t.length - 2]) cents = t[t.length - 1];
    else for (let i = 0; i + 2 < t.length; i += 2) if (f >= t[i] && f < t[i + 2]) cents = t[i + 1] + ((t[i + 3] - t[i + 1]) * (f - t[i]) / (t[i + 2] - t[i]));
    return M.pow(2.0, cents / 1200.0);
  }
  setJetReflection(c) { this.jetReflection = c; }
  setEndReflection(c) { this.endReflection = c; }
  setBreathSustain(level) { this.adsr.setAllTimes(0.005, 0.01, level, 0.010); }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.adsr.setAttackRate(rate); this.maxPressure = amplitude / 0.8; this.adsr.keyOn(); }
  stopBlowing(rate) { if (rate < 0.0) return; this.adsr.setReleaseRate(rate); this.adsr.keyOff(); }
  setPressure(v) { this.adsr.setTarget(v); }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  noteOn(f, amplitude) { this.setFrequency(f); this.highTo = highOf(f); this.released = false; if (this.legato && this.adsr.value > 0.0) { this.adsr.hold(); return; }
    this.highNow = this.highTo; this.noiseAge = 0; this.speakAge = 0;
    // a triangle wave at the note's period goes into the bore over two bore lengths, so a weak setting starts at once (primeLevel; 0: none)
    if (this.primeLevel > 0.0) { this.primePeriod = this.sampleRate / f; this.primeLength = Math.ceil(2.0 * this.boreDelayValue); this.primeAge = 0; }
    this.startBlowing(1.1 + (amplitude * 0.20), this.attackSamples > 0 ? 1.0 / this.attackSamples : amplitude * 0.02);
    // straight to the sustain level over the attack, not to full pressure first (with a low sustain: a burst off the note's pitch)
    if (this.blowToSustain && this.attackSamples > 0) { this.adsr.hold(); this.adsr.setAttackRate(this.adsr.sustainLevel / this.attackSamples); } this.outputGain = amplitude + 0.001; }
  noteOff(amplitude) { this.released = true; this.stopBlowing(amplitude * 0.02); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.setJetDelay(0.08 + (0.48 * n)); break;
      case 4: this.noiseGain = n * 0.4; break;
      case 11: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.4; break;
      case 128: this.adsr.setTarget(n); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    if (this.glideLeft > 0) {
      this.glideLeft--;
      this.boreNow = this.glideLeft === 0 ? this.boreTo : this.boreNow + this.boreStep;
      this.jetNow = this.glideLeft === 0 ? this.jetTo : this.jetNow + this.jetStep;
      this.boreDelay.wanted = this.boreNow; this.boreDelay.retune(); this.jetDelay.wanted = this.jetNow; this.jetDelay.retune();
    }
    let noiseWeight = 1.0;
    if (this.noiseDelaySamples > 0 || this.noiseFadeSamples > 0) {
      if (this.noiseDelaySamples > 0) noiseWeight = Math.min(1.0, Math.max(0.0, (this.noiseAge - this.noiseDelaySamples) / this.noiseDelaySamples));
      if (this.noiseFadeSamples > 0) noiseWeight *= Math.max(0.0, 1.0 - (this.noiseAge / this.noiseFadeSamples));
      if (this.noiseAge < Math.max(2 * this.noiseDelaySamples, this.noiseFadeSamples)) this.noiseAge++;
    }
    let breath = this.maxPressure * (this.adsr.run(), this.adsr.out);
    this.highNow += (this.highTo - this.highNow) * 0.005;   // a legato step moves there in about 5 ms
    breath *= 1.0 + (this.highNow * (this.highBreath - 1.0));
    breath += breath * ((this.noiseGain * noiseWeight * (this.random.noiseRun(), this.random.out)) + (this.vibratoGain * (this.vibrato.run(), this.vibrato.out)));
    let temp = -(this.filter.in = this.boreDelay.last, this.filter.run(), this.filter.out);
    if (this.chuckLoop) temp = (this.dcBlock.in = temp, this.dcBlock.run(), this.dcBlock.out);
    // the factor on the reflections moves to releaseDamp after a note-off by 0.005 of the way per sample (about 5 ms), so a note-off one sample before
    // the next note-on (rounded note ends) puts no step into the loop
    this.dampNow += ((this.released ? this.releaseDamp : 1.0) - this.dampNow) * 0.005;
    let damp = this.dampNow;
    const jetNow = this.jetReflection + (this.highNow * this.highReflection);
    let reflection = jetNow;
    // after a note-off the two reflections add up to what they do on a low note
    if (this.released && this.highReflection > 0.0) damp *= (this.jetReflection + this.endReflection) / (jetNow + this.endReflection);
    if (this.speakAge < this.speakSamples) {
      reflection += (this.speakReflection - jetNow) * (1.0 - (this.speakAge / this.speakSamples));
      this.speakAge++;
    }
    let pd = breath - (reflection * damp * temp);
    pd = (this.jetDelay.in = pd, this.jetDelay.run(), this.jetDelay.out);
    let jet = pd * ((pd * pd) - 1.0);   // jetTable(pd), written out (no number boxed per sample)
    if (jet > 1.0) jet = 1.0;
    if (jet < -1.0) jet = -1.0;
    pd = (this.chuckLoop ? jet : (this.dcBlock.in = jet, this.dcBlock.run(), this.dcBlock.out)) + (this.endReflection * damp * temp);
    if (this.primeAge < this.primeLength) {
      // faded in and out over two bore lengths (a triangle window), so nothing jumps
      let phase = this.primeAge / this.primePeriod;
      phase -= Math.floor(phase);
      const window = 1.0 - Math.abs((2.0 * this.primeAge / this.primeLength) - 1.0);
      pd += this.primeLevel * window * (phase < 0.5 ? (4.0 * phase) - 1.0 : 3.0 - (4.0 * phase));
      this.primeAge++;
    }
    const y = 0.3 * (this.boreDelay.in = pd, this.boreDelay.run(), this.boreDelay.out);
    this.out = VOICE_OUT[0] = y * this.outputGain * this.outputTrim;
  }
}

export class Saxofony {
  constructor(rate, random, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.delay0 = new DelayL(); this.delay1 = new DelayL(); this.filter = new OneZero(); this.envelope = new Envelope(); this.vibrato = new SineWave(rate);
    const n = Math.trunc(rate / lowest);
    this.delay0.setMaximumDelay(n + 1);
    this.delay1.setMaximumDelay(n + 1);
    this.position = 0.2; this.reedOffset = 0.7; this.reedSlope = 0.3;
    this.vibrato.setFrequency(5.735);
    this.outputGain = 0.3; this.noiseGain = 0.2; this.vibratoGain = 0.1; this.delay0Value = 0; this.delay1Value = 0; this.last = 0;
    this.setFrequency(220.0);
    this.delay0.clear(); this.delay1.clear(); this.filter.clear();
  }
  setFrequency(f) {
    // exact: both delay lines are read one sample late (STK takes off one)
    const delay = (this.sampleRate / f) - this.filter.phaseDelay(f, this.sampleRate) - (this.exact ? 2.0 : 1.0);
    this.delay0Value = (1.0 - this.position) * delay;
    this.delay1Value = this.position * delay;
    this.delay0.setDelay(this.delay0Value);
    this.delay1.setDelay(this.delay1Value);
  }
  setBlowPosition(v) {
    if (this.position === v) return;
    this.position = Math.min(1.0, Math.max(0.0, v));
    const total = this.delay0Value + this.delay1Value;
    this.delay0Value = (1.0 - this.position) * total;
    this.delay1Value = this.position * total;
    this.delay0.setDelay(this.delay0Value);
    this.delay1.setDelay(this.delay1Value);
  }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(amplitude); }
  stopBlowing(rate) { if (rate < 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(0.0); }
  setPressure(v) { this.envelope.setValue(v); }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(0.55 + (amplitude * 0.30), amplitude * 0.005); this.outputGain = amplitude + 0.001; }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.01); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.reedSlope = 0.1 + (0.4 * n); break;
      case 4: this.noiseGain = n * 0.4; break;
      case 29: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.5; break;
      case 128: this.envelope.setValue(n); break;
      case 11: this.setBlowPosition(n); break;
      case 26: this.reedOffset = 0.4 + (n * 0.6); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let breath = (this.envelope.run(), this.envelope.out);
    breath += breath * this.noiseGain * (this.random.noiseRun(), this.random.out);
    breath += breath * this.vibratoGain * (this.vibrato.run(), this.vibrato.out);
    const temp = -0.95 * (this.filter.in = this.delay0.last, this.filter.run(), this.filter.out);
    this.last = temp - this.delay1.last;
    const pd = breath - this.last;
    this.delay1.in = temp; this.delay1.run();
    let reed = this.reedOffset + (this.reedSlope * pd);   // reedTable, written out
    if (reed > 1.0) reed = 1.0;
    if (reed < -1.0) reed = -1.0;
    this.delay0.in = breath - (pd * reed) - temp; this.delay0.run();
    this.last *= this.outputGain;
    this.out = VOICE_OUT[0] = this.last;
  }
}

export class Brass {
  constructor(rate, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate;
    this.delayLine = new DelayA(); this.lipFilter = new BiQuad(); this.dcBlock = new PoleZero(); this.adsr = new Adsr(rate); this.vibrato = new SineWave(rate);
    this.delayLine.setMaximumDelay(Math.trunc(rate / lowest) + 1);
    this.dcBlock.setBlockZero();
    this.adsr.setAllTimes(0.005, 0.001, 1.0, 0.010);
    this.vibrato.setFrequency(6.137);
    this.vibratoGain = 0.0; this.maxPressure = 0.0; this.lipTarget = 0.0; this.slideTarget = 0; this.lip = 0; this.slide = 0;
    this.delayLine.clear(); this.dcBlock.clear();
    this.setFrequency(220.0);
  }
  setFrequency(f) {
    this.slideTarget = (this.sampleRate / f * 2.0) + 3.0;
    this.slide = this.slideTarget;
    this.delayLine.setDelay(this.slideTarget);
    this.lipTarget = f;
    this.setLip(f);
  }
  setLip(f) {
    this.lip = f;
    this.lipFilter.a2 = 0.997 * 0.997;
    this.lipFilter.a1 = -2.0 * 0.997 * M.cos(TWO_PI * f / this.sampleRate);
    this.lipFilter.b0 = 1.0; this.lipFilter.b1 = 0.0; this.lipFilter.b2 = 0.0;
  }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.adsr.setAttackRate(rate); this.maxPressure = amplitude; this.adsr.keyOn(); }
  stopBlowing(rate) { if (rate < 0.0) return; this.adsr.setReleaseRate(rate); this.adsr.keyOff(); }
  setPressure(v) { this.adsr.setTarget(v); }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(amplitude, amplitude * 0.001); }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.005); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.setLip(this.lipTarget * M.pow(4.0, (2.0 * n) - 1.0)); break;
      case 4: this.slide = this.slideTarget * (0.5 + n); this.delayLine.setDelay(this.slide); break;
      case 11: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.4; break;
      case 128: this.adsr.setTarget(n); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let breath = this.maxPressure * (this.adsr.run(), this.adsr.out);
    breath += this.vibratoGain * (this.vibrato.run(), this.vibrato.out);
    const mouth = 0.3 * breath, bore = 0.85 * this.delayLine.last;
    let d = mouth - bore;
    d = (this.lipFilter.in = 0.03 * d, this.lipFilter.run(), this.lipFilter.out);
    d *= d;
    if (d > 1.0) d = 1.0;
    const y = (d * mouth) + ((1.0 - d) * bore);
    this.out = VOICE_OUT[0] = (this.delayLine.in = (this.dcBlock.in = y, this.dcBlock.run(), this.dcBlock.out), this.delayLine.run(), this.delayLine.out);
  }
}

const RHO = 1.2041, C0 = 343.21, LC = 0.02, H1 = 0.001, H = 0.02, W = 4 * H1, SP = H * H, SM = W * H;
const DIN = 0.0030, DOUT = 0.0063, DM = DIN + DOUT, DD = 0.0035, BJ = 0.4 * H1, B2 = SP / (RHO * C0);
const RP = Math.sqrt(SP / PI);
const B_VISCO = [0.83820223947141, -0.16888603248373, -0.64759781930259, 0.07424498608506];
const A_VISCO = [1.0, -0.33623476246554, -0.71257915055968, 0.14508304017256];
export class Recorder {
  constructor(rate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.pinDelay = new DelayL(); this.poutDelay = new DelayL(); this.jetDelay = new DelayL();
    this.radiationFilter = new Iir(); this.viscoInFilter = new Iir(); this.viscoOutFilter = new Iir(); this.jetFilter = new Iir(); this.turbFilter = new Iir();
    this.vibrato = new SineWave(rate); this.adsr = new Adsr(rate);
    this.bJet = new Float64Array(3); this.aJet = new Float64Array(3);
    Object.assign(this, { maxPressure: 0, outputGain: 0, poutL: 0, pout: 0, poutm1: 0, poutm2: 0, pin: 0, pinm1: 0, pinm2: 0, uj: 0, ujm1: 0, qj: 0, qjm1: 0,
      qjm2: 0, q1: 0, q1m1: 0, qp: 0, qpm1: 0, pm: 0 });
    this.vibratoGain = 0.0; this.noiseGain = 0.2; this.softness = 1.0; this.breathCutoff = 0;
    (this.pinDelay.in = 0, this.pinDelay.run(), this.pinDelay.out); (this.poutDelay.in = 0, this.poutDelay.run(), this.poutDelay.out); (this.jetDelay.in = 0, this.jetDelay.run(), this.jetDelay.out);
    this.jetDelay.setDelay(200);
    this.vibrato.setFrequency(4);
    const t = 1.0 / rate;
    this.b1 = RHO / (4.0 * PI * C0 * t * t);
    this.b3 = DM * SP / (t * SM * C0);
    this.b4 = RHO * DOUT / (SM * t);
    const a = RP * RP / (4 * C0 * C0 * t * t), b = 0.82 * RP / (C0 * t);
    this.radiationFilter.setCoefficients([1 + a - b, b - (2 * a), a], [a - b - 1, b - (2 * a), a]);
    this.viscoInFilter.setCoefficients(B_VISCO, A_VISCO);
    this.viscoOutFilter.setCoefficients(B_VISCO, A_VISCO);
    this.setBreathCutoff(500);
    this.setFrequency(880);
  }
  setFrequency(f) { const m = (this.sampleRate / f) - 4 - 3; this.pinDelay.setDelay(m); this.poutDelay.setDelay(m); }
  setBreathCutoff(hz) {
    this.breathCutoff = hz;
    const r = 2.0 * M.sin(PI * hz / this.sampleRate), q = 1.0 - (r * 0.99);
    this.turbFilter.setCoefficients([r * r], [1.0, (r * r) - q - 1, q]);
  }
  startBlowing(amplitude, rate) { this.adsr.setAttackRate(rate); this.maxPressure = 35 * amplitude; this.adsr.keyOn(); }
  stopBlowing(rate) { this.adsr.setReleaseRate(rate); this.adsr.keyOff(); }
  setPressure(v) { this.maxPressure = 35.0 * v; }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(1.1 + (amplitude * 0.20), amplitude * 0.02); this.outputGain = amplitude / 40.0; }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.02); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.softness = 2.0 * n; break;
      case 16: this.setBreathCutoff(n * 2000); break;
      case 4: this.noiseGain = n; break;
      case 11: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.4; break;
      case 128: this.maxPressure = 35.0 * n; break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    this.pinm2 = this.pinm1; this.pinm1 = this.pin; this.pin = this.pinDelay.last;
    this.poutm2 = this.poutm1; this.poutm1 = this.pout; this.poutL = this.poutDelay.last;
    this.pin = (this.viscoInFilter.in = this.pin, this.viscoInFilter.run(), this.viscoInFilter.out);
    this.poutL = (this.viscoOutFilter.in = this.poutL, this.viscoOutFilter.run(), this.viscoOutFilter.out);
    const pf = this.maxPressure * (this.adsr.run(), this.adsr.out) * (((this.vibrato.run(), this.vibrato.out) * this.vibratoGain) + (1 - this.vibratoGain));
    const t = 1.0 / this.sampleRate;
    this.ujm1 = this.uj;
    this.uj = this.ujm1 + (t / (RHO * LC) * (pf - this.pm - (0.5 * RHO * this.ujm1 * this.ujm1)));
    this.qjm2 = this.qjm1; this.qjm1 = this.qj; this.qj = H1 * H * this.uj;
    const ujSteady = Math.max(Math.sqrt(2 * pf / RHO), 0.1);
    const fcJet = 0.36 / W * ujSteady;
    REGISTER[0] = -0.06046 * ujSteady; expCore();
    const gJet = 0.002004 * REGISTER[0];
    const rJet = 0.95 - (ujSteady * 0.015);
    const b0Jet = gJet * (1 - (rJet * rJet)) / 2;
    this.bJet[0] = b0Jet; this.bJet[1] = 0; this.bJet[2] = -b0Jet;
    REGISTER[0] = 2 * PI * fcJet * t; sinCosCore();
    this.aJet[0] = 1; this.aJet[1] = -2 * rJet * REGISTER[1]; this.aJet[2] = rJet * rJet;
    this.jetFilter.setCoefficients(this.bJet, this.aJet);
    const eta = (this.jetFilter.in = this.jetDelay.last, this.jetFilter.run(), this.jetFilter.out);
    this.q1m1 = this.q1;
    REGISTER[0] = eta / (this.softness * BJ); tanhCore();
    this.q1 = BJ * H * this.uj * (1 + REGISTER[0]);
    const pjd = -RHO * DD / SM * (this.q1 - this.q1m1) / t;
    const qpSign = this.qp < 0 ? -1 : this.qp > 0 ? 1 : 0;
    const pa = -0.5 * RHO * (this.qp / (0.6 * SM)) * (this.qp / (0.6 * SM)) * qpSign;
    const pt = (this.turbFilter.in = this.noiseGain * (this.random.noiseRun(), this.random.out) * 0.5 * RHO * this.uj * this.uj, this.turbFilter.run(), this.turbFilter.out);
    const dp = pjd + pa + pt;
    const b1 = this.b1, b3 = this.b3, b4 = this.b4;
    this.pout = (((b3 - (b1 * B2) - 1) * this.pin)
      + (((2 * b1 * B2) - b3) * (this.pinm1 - this.poutm1))
      + (b1 * B2 * (this.poutm2 - this.pinm2))
      - (b1 * (this.qj - (2 * this.qjm1) + this.qjm2))
      + (b4 * (this.qj - this.qjm1)) + dp) / (1 - (b1 * B2) + b3);
    this.qpm1 = this.qp;
    this.qp = SP / (RHO * C0) * (this.pout - this.pin);
    this.pm = this.pout + this.pin - dp + (RHO * DIN / SM * (this.qp - this.qpm1) / t);
    const q1d = this.q1 - (0.5 * BJ * H * this.uj);
    const vac = (2.0 / PI * this.qp / SM) - (0.38 * q1d / SM);
    this.jetDelay.in = vac; this.jetDelay.run();
    this.jetDelay.wanted = Math.min(W / (0.6 * ujSteady * t), 200.0); this.jetDelay.retune();
    const pinL = (this.radiationFilter.in = this.poutL, this.radiationFilter.run(), this.radiationFilter.out);
    this.poutDelay.in = this.pout; this.poutDelay.run();
    this.pinDelay.in = pinL; this.pinDelay.run();
    this.out = VOICE_OUT[0] = this.outputGain * (this.pout + this.pin);
  }
}

export class BlowBotl {
  constructor(rate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.resonator = new BiQuad(); this.dcBlock = new PoleZero(); this.adsr = new Adsr(rate); this.vibrato = new SineWave(rate);
    this.maxPressure = 0; this.outputGain = 0; this.resonatorLast = 0;
    this.dcBlock.setBlockZero();
    this.vibrato.setFrequency(5.925);
    this.vibratoGain = 0.0;
    this.setFrequency(500.0);
    this.adsr.setAllTimes(0.005, 0.01, 0.8, 0.010);
    this.noiseGain = 20.0;
    this.maxPressure = 0.0;
  }
  setFrequency(f) {
    const r = this.resonator;
    r.a2 = 0.999 * 0.999;
    r.a1 = -2.0 * 0.999 * M.cos(TWO_PI * f / this.sampleRate);
    r.b0 = 0.5 - (0.5 * r.a2); r.b1 = 0.0; r.b2 = -r.b0;
  }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.adsr.setAttackRate(rate); this.maxPressure = amplitude; this.adsr.keyOn(); }
  stopBlowing(rate) { if (rate < 0.0) return; this.adsr.setReleaseRate(rate); this.adsr.keyOff(); }
  setPressure(v) { this.adsr.setTarget(v); }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(1.1 + (amplitude * 0.20), amplitude * 0.02); this.outputGain = amplitude + 0.001; }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.02); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 4: this.noiseGain = n * 30.0; break;
      case 11: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.4; break;
      case 128: this.adsr.setTarget(n); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let breath = this.maxPressure * (this.adsr.run(), this.adsr.out);
    breath += this.vibratoGain * (this.vibrato.run(), this.vibrato.out);
    const pd = breath - this.resonatorLast;
    let rand = this.noiseGain * (this.random.noiseRun(), this.random.out);
    rand *= breath;
    rand *= 1.0 + pd;
    let jet = pd * ((pd * pd) - 1.0);   // jetTable(pd), written out
    if (jet > 1.0) jet = 1.0;
    if (jet < -1.0) jet = -1.0;
    this.resonatorLast = (this.resonator.in = breath + rand - (jet * pd), this.resonator.run(), this.resonator.out);
    this.out = VOICE_OUT[0] = 0.2 * this.outputGain * (this.dcBlock.in = pd, this.dcBlock.run(), this.dcBlock.out);
  }
}

export class BlowHole {
  constructor(rate, random, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.delay0 = new DelayL(); this.delay1 = new DelayL(); this.delay2 = new DelayL(); this.filter = new OneZero();
    this.tonehole = new PoleZero(); this.vent = new PoleZero(); this.envelope = new Envelope(); this.vibrato = new SineWave(rate);
    const n = Math.trunc(0.5 * rate / lowest);
    this.delay0Value = 5.0 * rate / 22050.0;
    this.delay0.setDelay(this.delay0Value);
    this.delay1.setMaximumDelay(n + 1);
    this.delay2Value = 4.0 * rate / 22050.0;
    this.delay2.setDelay(this.delay2Value);
    this.reedOffset = 0.7; this.reedSlope = -0.3;
    const rb = 0.0075, rth = 0.003;
    this.scatter = -M.pow(rth, 2) / (M.pow(rth, 2) + (2 * M.pow(rb, 2)));
    let te = 1.4 * rth;
    this.thCoeff = ((te * 2 * rate) - 347.23) / ((te * 2 * rate) + 347.23);
    this.tonehole.a1 = -this.thCoeff; this.tonehole.b0 = this.thCoeff; this.tonehole.b1 = -1.0;
    const rRh = 0.0015;
    te = 1.4 * rRh;
    const xi = 0.0;
    const zeta = 347.23 + (2 * PI * M.pow(rb, 2) * xi / 1.1769);
    const psi = 2 * PI * M.pow(rb, 2) * te / (PI * M.pow(rRh, 2));
    const rhCoeff = (zeta - (2 * rate * psi)) / (zeta + (2 * rate * psi));
    this.rhGain = -347.23 / (zeta + (2 * rate * psi));
    this.vent.a1 = rhCoeff; this.vent.b0 = 1.0; this.vent.b1 = 1.0; this.vent.gain = 0.0;
    this.vibrato.setFrequency(5.735);
    this.outputGain = 1.0; this.noiseGain = 0.2; this.vibratoGain = 0.01;
    this.setFrequency(220.0);
    this.delay0.clear(); this.delay1.clear(); this.delay2.clear();
    (this.filter.in = 0.0, this.filter.run(), this.filter.out); (this.tonehole.in = 0.0, this.tonehole.run(), this.tonehole.out); (this.vent.in = 0.0, this.vent.run(), this.vent.out);
  }
  setFrequency(f) {
    let delay = (this.sampleRate / f * 0.5) - 3.5;
    delay -= this.delay0Value + this.delay2Value;
    // exact: the open tonehole (the default) shortens the period by a measured number of samples (PhysicalTuning: BLOWHOLE_OPEN)
    if (this.exact) delay += 0.5 * BLOWHOLE_OPEN * this.sampleRate / 44100.0;
    this.delay1.setDelay(delay);
  }
  setVent(v) { this.vent.gain = v <= 0.0 ? 0.0 : v >= 1.0 ? this.rhGain : v * this.rhGain; }
  setTonehole(v) {
    const c = v <= 0.0 ? 0.9995 : v >= 1.0 ? this.thCoeff : (v * (this.thCoeff - 0.9995)) + 0.9995;
    this.tonehole.a1 = -c; this.tonehole.b0 = c;
  }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(amplitude); }
  stopBlowing(rate) { if (rate < 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(0.0); }
  setPressure(v) { this.envelope.setValue(v); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(0.55 + (amplitude * 0.30), amplitude * 0.005); this.outputGain = amplitude + 0.001; }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.01); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.reedSlope = -0.44 + (0.26 * n); break;
      case 4: this.noiseGain = n * 0.4; break;
      case 11: this.setTonehole(n); break;
      case 1: this.setVent(n); break;
      case 128: this.envelope.setValue(n); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let breath = (this.envelope.run(), this.envelope.out);
    breath += breath * this.noiseGain * (this.random.noiseRun(), this.random.out);
    breath += breath * this.vibratoGain * (this.vibrato.run(), this.vibrato.out);
    const pd = this.delay0.last - breath;
    let reed = this.reedOffset + (this.reedSlope * pd);   // reedTable, written out
    if (reed > 1.0) reed = 1.0;
    if (reed < -1.0) reed = -1.0;
    let pa = breath + (pd * reed);
    let pb = this.delay1.last;
    this.vent.in = pa + pb; this.vent.run();
    let y = (this.delay0.in = this.vent.last + pb, this.delay0.run(), this.delay0.out);
    y *= this.outputGain;
    pa += this.vent.last;
    pb = this.delay2.last;
    const pth = this.tonehole.last;
    const temp = this.scatter * (pa + pb - (2 * pth));
    this.delay2.in = (this.filter.in = pa + temp, this.filter.run(), this.filter.out) * -0.95; this.delay2.run();
    this.delay1.in = pb + temp; this.delay1.run();
    this.tonehole.in = pa + pb - pth + temp; this.tonehole.run();
    this.out = VOICE_OUT[0] = y;
  }
}

const CAN_RADIUS = 100, PEA_RADIUS = 30, BUMP_RADIUS = 5, CAN_LOSS = 0.97, GRAVITY = 20.0, TICK_SIZE = 0.004, ENV_RATE = 0.001;
export class Whistle {
  constructor(rate, random) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.random = random;
    this.onepole = new OnePoleGain(); this.envelope = new Envelope(); this.sine = new SineWave(rate);
    this.sine.setFrequency(2800.0);
    this.onepole.setPole(0.95);
    this.peaX = 0; this.peaY = CAN_RADIUS / 2; this.peaZ = 0; this.velX = 35; this.velY = 15; this.velZ = 0;
    this.envelope.rate = ENV_RATE;
    this.envelope.setTarget(1.0);
    this.fippleFreqMod = 0.5; this.fippleGainMod = 0.5; this.blowFreqMod = 0.25; this.noiseGain = 0.125;
    this.baseFrequency = 2000; this.subSample = 1; this.subSampCount = this.subSample;
  }
  setFrequency(f) { this.baseFrequency = f * 4; }
  startBlowing(amplitude, rate) { if (amplitude <= 0.0 || rate <= 0.0) return; this.envelope.rate = ENV_RATE; this.envelope.setTarget(amplitude); }
  stopBlowing(rate) { if (rate < 0.0) return; this.envelope.rate = rate; this.envelope.setTarget(0.0); }
  setPressure(v) { this.envelope.setTarget(v * 2.0); }
  noteOn(f, amplitude) { this.setFrequency(f); this.startBlowing(amplitude * 2.0, amplitude * 0.2); }
  noteOff(amplitude) { this.stopBlowing(amplitude * 0.02); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 4: this.noiseGain = 0.25 * n; break;
      case 11: this.fippleFreqMod = n; break;
      case 1: this.fippleGainMod = n; break;
      case 128: this.envelope.setTarget(n * 2.0); break;
      case 2: this.blowFreqMod = n * 0.5; break;
      case 64:
        this.subSample = Math.trunc(value);
        if (this.subSample < 1.0) this.subSample = 1;
        this.envelope.rate = ENV_RATE / this.subSample;
        break;
    }
  }
  move() { this.peaX += TICK_SIZE * this.velX; this.peaY += TICK_SIZE * this.velY; this.peaZ += TICK_SIZE * this.velZ; }
  tick() { this.run(); return this.out; }
  run() {
    let envOut = 0, temp, tempX, tempY, gain = 0.5;
    if (--this.subSampCount <= 0) {
      this.subSampCount = this.subSample;
      const by = this.peaY - (CAN_RADIUS - BUMP_RADIUS);   // length3, written out: a number returned from a call V8 does not inline is boxed
      temp = Math.sqrt(((this.peaX * this.peaX) + (by * by)) + (this.peaZ * this.peaZ)) - BUMP_RADIUS;
      envOut = (this.envelope.run(), this.envelope.out);
      if (temp < BUMP_RADIUS + PEA_RADIUS) {
        tempX = envOut * TICK_SIZE * 2000 * (this.random.noiseRun(), this.random.out);
        tempY = -envOut * TICK_SIZE * 1000 * (1.0 + (this.random.noiseRun(), this.random.out));
        this.velX += tempX; this.velY += tempY; this.velZ += 0;
        this.move();
      }
      REGISTER[0] = -temp * 0.01; expCore();
      const mod = REGISTER[0];
      temp = (this.onepole.in = mod, this.onepole.run(), this.onepole.out);
      gain = (1.0 - (this.fippleGainMod * 0.5)) + (2.0 * this.fippleGainMod * temp);
      gain *= gain;
      let tempFreq = 1.0 + (this.fippleFreqMod * (0.25 - temp)) + (this.blowFreqMod * (envOut - 1.0));
      tempFreq *= this.baseFrequency;
      this.sine.wanted = tempFreq; this.sine.retune();
      temp = Math.sqrt(((this.peaX * this.peaX) + (this.peaY * this.peaY)) + (this.peaZ * this.peaZ)) - CAN_RADIUS;
      temp = -temp;
      if (temp < PEA_RADIUS * 1.25) {
        const vx = this.velX, vy = this.velY;
        tempX = this.peaX; tempY = this.peaY;
        REGISTER[0] = tempY; REGISTER[1] = tempX; atan2Core();
        REGISTER[0] = -REGISTER[0]; sinCosCore();   // phi
        const cosphi = REGISTER[1], sinphi = REGISTER[0];
        let temp1 = (cosphi * vx) - (sinphi * vy);
        const temp2 = (sinphi * vx) + (cosphi * vy);
        temp1 = -temp1;
        tempX = (cosphi * temp1) + (sinphi * temp2);
        tempY = (-sinphi * temp1) + (cosphi * temp2);
        this.velX = tempX; this.velY = tempY; this.velZ = 0;
        this.move();
        this.velX = tempX * CAN_LOSS; this.velY = tempY * CAN_LOSS; this.velZ = 0;
        this.move();
      }
      temp = Math.sqrt(((this.peaX * this.peaX) + (this.peaY * this.peaY)) + (this.peaZ * this.peaZ));
      if (temp > 0.01) {
        tempX = this.peaX; tempY = this.peaY;
        REGISTER[0] = tempY; REGISTER[1] = tempX; atan2Core();
        REGISTER[0] += 0.3 * temp / CAN_RADIUS; sinCosCore();   // phi
        const cosphi = REGISTER[1], sinphi = REGISTER[0];
        tempX = 3.0 * temp * cosphi;
        tempY = 3.0 * temp * sinphi;
      } else {
        tempX = 0.0; tempY = 0.0;
      }
      temp = (0.9 + (0.1 * this.subSample * (this.random.noiseRun(), this.random.out))) * envOut * 0.6 * TICK_SIZE;
      this.velX += temp * tempX;
      this.velY += (temp * tempY) - (GRAVITY * TICK_SIZE);
      this.velZ += 0;
      this.move();
    }
    temp = envOut * envOut * gain / 2;
    const soundMix = temp * ((this.sine.run(), this.sine.out) + (this.noiseGain * (this.random.noiseRun(), this.random.out)));
    this.out = VOICE_OUT[0] = 0.20 * soundMix;
  }
}

const BODY = [
  [1.0, 1.5667, 0.3133, -0.5509, -0.3925], [1.0, -1.9537, 0.9542, -1.6357, 0.8697], [1.0, -1.6683, 0.8852, -1.7674, 0.8735],
  [1.0, -1.8585, 0.9653, -1.8498, 0.9516], [1.0, -1.9299, 0.9621, -1.9354, 0.9590], [1.0, -1.9800, 0.9888, -1.9867, 0.9923],
];
export class Bowed {
  constructor(rate, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate;
    this.neckDelay = new DelayL(); this.bridgeDelay = new DelayL(); this.stringFilter = new OnePoleGain();
    this.bodyFilters = BODY.map(([b0, b1, b2, a1, a2]) => Object.assign(new BiQuad(), { b0, b1, b2, a1, a2 }));
    this.vibrato = new SineWave(rate); this.adsr = new Adsr(rate);
    const n = Math.trunc(rate / lowest);
    this.neckDelay.setMaximumDelay(n + 1);
    this.neckDelay.setDelay(100.0);
    this.bridgeDelay.setMaximumDelay(n + 1);
    this.bridgeDelay.setDelay(29.0);
    this.bowSlope = 3.0; this.bowDown = false; this.maxVelocity = 0.25; this.baseDelay = 0;
    this.vibrato.setFrequency(6.12723);
    this.vibratoGain = 0.0;
    this.stringFilter.setPole(0.75 - (0.2 * 22050.0 / rate));
    this.stringFilter.gain = 0.95;
    this.adsr.setAllTimes(0.02, 0.005, 0.9, 0.01);
    this.betaRatio = 0.127236;
    this.setFrequency(220.0);
    this.neckDelay.clear(); this.bridgeDelay.clear(); this.stringFilter.clear();
  }
  setFrequency(f) {
    // exact: both delay lines are read one sample late and the string filter delays (PhysicalTuning); STK takes off 4
    this.baseDelay = this.exact ? (this.sampleRate / f) - 2.0 - this.stringFilter.phaseDelay(f, this.sampleRate) : (this.sampleRate / f) - 4.0;
    if (this.baseDelay <= 0.0) this.baseDelay = 0.3;
    this.bridgeDelay.setDelay(this.baseDelay * this.betaRatio);
    this.neckDelay.setDelay(this.baseDelay * (1.0 - this.betaRatio));
  }
  startBlowing(amplitude, rate) {
    if (amplitude <= 0.0 || rate <= 0.0) return;
    this.adsr.setAttackRate(rate); this.adsr.keyOn();
    this.maxVelocity = 0.03 + (0.2 * amplitude);
    this.bowDown = true;
  }
  stopBowing(rate) { if (rate < 0.0) return; this.adsr.setReleaseRate(rate); this.adsr.keyOff(); }
  setPressure(v) { this.adsr.setTarget(v); }
  setVibratoFrequency(hz) { this.vibrato.setFrequency(hz); }
  noteOn(f, amplitude) { this.startBlowing(amplitude, amplitude * 0.001); this.setFrequency(f); }
  noteOff(amplitude) { this.stopBowing((1.0 - amplitude) * 0.005); }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.bowDown = n > 0.0; this.bowSlope = 5.0 - (4.0 * n); break;
      case 4:
        this.betaRatio = n;
        this.bridgeDelay.setDelay(this.baseDelay * this.betaRatio);
        this.neckDelay.setDelay(this.baseDelay * (1.0 - this.betaRatio));
        break;
      case 11: this.vibrato.setFrequency(n * 12.0); break;
      case 1: this.vibratoGain = n * 0.4; break;
      case 100: this.adsr.setTarget(n); break;
      case 101: this.setFrequency(value); break;
      case 128: this.adsr.setTarget(n); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    const bowVelocity = this.maxVelocity * (this.adsr.run(), this.adsr.out);
    const bridgeReflection = -(this.stringFilter.in = this.bridgeDelay.last, this.stringFilter.run(), this.stringFilter.out);
    const nutReflection = -this.neckDelay.last;
    const stringVelocity = bridgeReflection + nutReflection;
    const deltaV = bowVelocity - stringVelocity;
    let newVelocity = 0.0;
    if (this.bowDown) {   // bowTable(deltaV), written out with the maths' core: no number boxed per sample
      let s = deltaV + 0.001;
      s *= this.bowSlope;
      REGISTER[0] = Math.abs(s) + 0.75; REGISTER[1] = -4.0; powCore();
      let y = REGISTER[0];
      if (y < 0.01) y = 0.01;
      if (y > 0.98) y = 0.98;
      newVelocity = deltaV * y;
    }
    this.neckDelay.in = bridgeReflection + newVelocity; this.neckDelay.run();
    this.bridgeDelay.in = nutReflection + newVelocity; this.bridgeDelay.run();
    if (this.vibratoGain > 0.0) {
      this.neckDelay.wanted = (this.baseDelay * (1.0 - this.betaRatio)) + (this.baseDelay * this.vibratoGain * (this.vibrato.run(), this.vibrato.out));
      this.neckDelay.retune();
    }
    let y = this.bridgeDelay.last;
    for (let i = 0; i < 6; i++) y = (this.bodyFilters[i].in = y, this.bodyFilters[i].run(), this.bodyFilters[i].out);
    this.out = VOICE_OUT[0] = 0.1248 * y;
  }
}

export class Plucked {
  constructor(rate, random, lowest = 10.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.delayLine = new DelayA(); this.loopFilter = new OneZero(); this.pickFilter = new OnePoleGain();
    this.delay = 0; this.loopGain = 0;
    this.delayLine.setMaximumDelay(Math.trunc(rate / lowest) + 1);
    this.setFrequency(220.0);
  }
  setFrequency(f) {
    // exact: the loop reads the last output, one sample more (PhysicalTuning)
    this.delay = (this.sampleRate / f) - this.loopFilter.phaseDelay(f, this.sampleRate) - (this.exact ? 1.0 : 0.0);
    this.delayLine.setDelay(this.delay);
    this.loopGain = 0.995 + (f * 0.000005);
    if (this.loopGain >= 1.0) this.loopGain = 0.99999;
  }
  pluck(amplitude) {
    this.pickFilter.setPole(0.999 - (amplitude * 0.15));
    this.pickFilter.gain = amplitude * 0.5;
    for (let i = 0; i < this.delay; i++) {
      this.random.noiseRun();
      this.pickFilter.in = this.random.out; this.pickFilter.run();
      this.delayLine.in = (0.6 * this.delayLine.last) + this.pickFilter.out; this.delayLine.run();
    }
  }
  noteOn(f, amplitude) { this.setFrequency(f); this.pluck(amplitude); }
  noteOff(amplitude) { this.loopGain = 1.0 - amplitude; }
  controlChange() {}
  tick() { this.run(); return this.out; }
  run() {
    this.loopFilter.in = this.delayLine.last * this.loopGain; this.loopFilter.run();
    this.delayLine.in = this.loopFilter.out; this.delayLine.run();
    this.out = VOICE_OUT[0] = 3.0 * this.delayLine.out;
  }
}

export class Sitar {
  constructor(rate, random, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate; this.random = random;
    this.delayLine = new DelayA(); this.loopFilter = new OneZero(); this.envelope = new Adsr(rate);
    const length = Math.trunc((rate / lowest) + 1);
    this.delayLine.setMaximumDelay(length);
    this.delay = 0.5 * length;
    this.delayLine.setDelay(this.delay);
    this.targetDelay = this.delay;
    this.loopFilter.setZero(0.01);
    this.loopGain = 0.999; this.amGain = 0;
    this.envelope.setAllTimes(0.001, 0.04, 0.0, 0.5);
    this.delayLine.clear(); this.loopFilter.clear();
  }
  setFrequency(f) {
    this.targetDelay = this.exact ? (this.sampleRate / f) - this.loopFilter.phaseDelay(f, this.sampleRate) - 1.0 : this.sampleRate / f;
    this.delay = this.targetDelay * (1.0 + (0.05 * (this.random.noiseRun(), this.random.out)));
    this.delayLine.setDelay(this.delay);
    this.loopGain = 0.995 + (f * 0.0000005);
    if (this.loopGain > 0.9995) this.loopGain = 0.9995;
  }
  noteOn(f, amplitude) { this.setFrequency(f); this.envelope.keyOn(); this.amGain = 0.1 * amplitude; }
  noteOff(amplitude) { this.loopGain = 1.0 - amplitude; }
  controlChange() {}
  tick() { this.run(); return this.out; }
  run() {
    if (Math.abs(this.targetDelay - this.delay) > 0.001) {
      this.delay *= this.targetDelay < this.delay ? 0.99999 : 1.00001;
      this.delayLine.wanted = this.delay; this.delayLine.retune();
    }
    this.loopFilter.in = this.delayLine.last * this.loopGain; this.loopFilter.run();
    this.envelope.run(); this.random.noiseRun();
    this.delayLine.in = this.loopFilter.out + (this.amGain * this.envelope.out * this.random.out); this.delayLine.run();
    this.out = VOICE_OUT[0] = this.delayLine.out;
  }
}

export class Twang {
  constructor(rate, lowest = 50.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate;
    this.delayLine = new DelayA(); this.combDelay = new DelayL();
    this.filterGain = 1.0; this.filterX1 = 0; this.frequency = 0; this.last = 0;
    this.setLowestFrequency(lowest);
    this.loopGain = 0.995; this.pluckPosition = 0.4;
    this.setFrequency(220.0);
  }
  setLowestFrequency(lowest) { const n = Math.trunc(this.sampleRate / lowest); this.delayLine.setMaximumDelay(n + 1); this.combDelay.setMaximumDelay(n + 1); }
  setFrequency(v) {
    this.frequency = v;
    const delay = (this.sampleRate / v) - phaseDelay([0.5, 0.5], [], this.filterGain, v, this.sampleRate) - (this.exact ? 1.0 : 0.0);
    this.delayLine.setDelay(delay);
    this.setLoopGain(this.loopGain);
    this.combDelay.setDelay(0.5 * this.pluckPosition * delay);
  }
  setLoopGain(g) {
    if (g < 0.0 || g >= 1.0) return;
    this.loopGain = g;
    let gain = this.loopGain + (this.frequency * 0.000005);
    if (gain >= 1.0) gain = 0.99999;
    this.filterGain = gain;
  }
  tick(input) { this.in = input; this.run(); return this.out; }
  run() { const input = this.in;
    const x = this.filterGain * this.delayLine.last;
    let fir = 0.5 * this.filterX1;
    fir += 0.5 * x;
    this.filterX1 = x;
    let y = (this.delayLine.in = input + fir, this.delayLine.run(), this.delayLine.out);
    y -= (this.combDelay.in = y, this.combDelay.run(), this.combDelay.out);
    y *= 0.5;
    this.last = y;
    this.out = y;
  }
}

// base64 without atob (an AudioWorklet may not have it)
const B64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
function bytesOf(text) {
  const clean = text.replace(/=+$/, ''), out = new Uint8Array(Math.floor(clean.length * 3 / 4));
  let bits = 0, value = 0, j = 0;
  for (let i = 0; i < clean.length; i++) {
    value = ((value << 6) | B64.indexOf(clean[i])) & 0xffffff;
    bits += 6;
    if (bits >= 8) { bits -= 8; out[j++] = (value >> bits) & 0xff; }
  }
  return out;
}
let bodies = null;
/** The twelve body waves, scaled to a peak of 1 (StkRawWaves). */
export function mandolinBody(i) {
  if (!bodies) {
    bodies = MANDOLIN_RAW.map((text) => {
      const b = bytesOf(text), data = new Float64Array(b.length / 2);
      for (let k = 0; k < data.length; k++) { let v = (b[2 * k] << 8) | b[(2 * k) + 1]; if (v >= 32768) v -= 65536; data[k] = v * (1.0 / 32768.0); }
      let max = 0.0;
      for (const v of data) max = Math.max(max, Math.abs(v));
      if (max > 0.0) { max = 1.0 / max; max *= 1.0; for (let k = 0; k < data.length; k++) data[k] *= max; }
      return data;
    });
  }
  return bodies[i];
}

export class WaveIn {
  constructor(data, rate) { this.in = 0; this.out = 0; this.data = data; this.time = 0.0; this.rate = 22050.0 / rate; this.interpolate = (22050.0 / rate) % 1.0 !== 0.0; this.finished = false; }
  setRate(v) { this.rate = v; if (this.rate < 0 && this.time === 0.0) this.time = this.data.length - 1.0; this.interpolate = this.rate % 1.0 !== 0.0; }
  reset() { this.time = 0.0; this.finished = false; }
  tick() { this.run(); return this.out; }
  run() {
    if (this.finished) { this.out = 0.0; return; }
    if (this.time < 0.0 || this.time > this.data.length - 1.0) { this.finished = true; { this.out = 0.0; return; } }
    let y;
    if (this.interpolate) {
      const index = Math.trunc(this.time), alpha = this.time - index;
      y = this.data[index];
      if (alpha > 0.0) y += alpha * (this.data[index + 1] - y);
    } else {
      y = this.data[Math.trunc(this.time)];
    }
    this.time += this.rate;
    this.out = y;
  }
}

export class Mandolin {
  constructor(rate, lowest = 8.0) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate;
    this.strings = [new Twang(rate), new Twang(rate)];
    this.soundfile = Array.from({ length: 12 }, (_, i) => new WaveIn(mandolinBody(i), rate));
    this.mic = 0; this.detuning = 0.995; this.pluckAmplitude = 0.5; this.frequency = 0;
    this.strings[0].setLowestFrequency(lowest);
    this.strings[1].setLowestFrequency(lowest);
    this.setFrequency(220.0);
    this.setPluckPosition(0.4);
  }
  setPluckPosition(p) { this.strings[0].pluckPosition = p; this.strings[1].pluckPosition = p; }
  setBodySize(size) { const r = size * 22050.0 / this.sampleRate; for (const w of this.soundfile) w.setRate(r); }
  setFrequency(v) { this.frequency = v; this.strings[0].setFrequency(this.frequency); this.strings[1].setFrequency(this.frequency * this.detuning); }
  noteOn(v, amplitude) { this.setFrequency(v); this.soundfile[this.mic].reset(); this.pluckAmplitude = amplitude; }
  noteOff() {}
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.setBodySize(n * 2.0); break;
      case 4: this.setPluckPosition(n); break;
      case 11: this.strings[0].setLoopGain(0.97 + (n * 0.03)); this.strings[1].setLoopGain(0.97 + (n * 0.03)); break;
      case 1: this.detuning = 1.0 - (n * 0.1); this.strings[1].setFrequency(this.frequency * this.detuning); break;
      case 128: this.mic = Math.trunc(n * 11.0); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let temp = 0.0;
    if (!this.soundfile[this.mic].finished) temp = (this.soundfile[this.mic].run(), this.soundfile[this.mic].out) * this.pluckAmplitude;
    let y = (this.strings[0].in = temp, this.strings[0].run(), this.strings[0].out);
    y += (this.strings[1].in = temp, this.strings[1].run(), this.strings[1].out);
    y *= 0.2;
    this.out = VOICE_OUT[0] = y;
  }
}

const BASE_COUPLING = 0.01;
/** STK's Guitar: notes go to the strings in turn (the IStkPoly of the C#). */
export class Guitar {
  constructor(rate, random, nStrings = 6) {
    this.in = 0; this.out = 0;   // the fields of run() (#2744), set first so every instance has one shape
    this.sampleRate = rate;
    this.strings = Array.from({ length: nStrings }, () => new Twang(rate));
    this.stringState = new Int32Array(nStrings); this.decayCounter = new Uint32Array(nStrings); this.filePointer = new Uint32Array(nStrings);
    this.pluckGains = new Float64Array(nStrings); this.tags = new Array(nStrings).fill(-1);
    this.couplingFilter = new OnePoleGain(); this.pickFilter = new OnePoleGain();
    this.nextTag = 23456; this.notes = 0; this.last = 0;
    const m = 200, e = new Float64Array(m);
    for (let i = 0; i < m; i++) e[i] = (random.noiseRun(), random.out);
    const n = Math.trunc(m * 0.2);
    for (let i = 0; i < n; i++) { const w = 0.5 * (1.0 - M.cos(i * PI / (n - 1))); e[i] *= w; e[m - i - 1] *= w; }
    for (let i = 0; i < m; i++) e[i] = (this.pickFilter.in = e[i], this.pickFilter.run(), this.pickFilter.out);
    let mean = 0.0;
    for (let i = 0; i < m; i++) mean += e[i];
    mean /= m;
    for (let i = 0; i < m; i++) e[i] -= mean;
    this.excitation = e;
    this.couplingGain = BASE_COUPLING;
    this.couplingFilter.setPole(0.9);
    this.pickFilter.setPole(0.95);
  }
  get count() { return this.strings.length; }
  isHeld(v) { return this.stringState[v] === 2; }
  voice() { return null; }
  tag(v) { return this.tags[v]; }
  noteOn(noteNumber, frequency, amplitude) {
    const s = this.notes++ % this.strings.length;
    this.tags[s] = this.nextTag++;
    this.noteOnString(frequency, amplitude * ONE_OVER_128, s);
    return this.tags[s];
  }
  noteOff(tag, amplitude) {
    for (let s = 0; s < this.strings.length; s++) {
      if (this.tags[s] !== tag) continue;
      this.noteOffString(amplitude * ONE_OVER_128, s);
      this.tags[s] = -1;
    }
  }
  noteOnString(f, amplitude, s) {
    this.strings[s].setFrequency(f); this.stringState[s] = 2; this.filePointer[s] = 0; this.strings[s].setLoopGain(0.995); this.pluckGains[s] = amplitude;
  }
  noteOffString(amplitude, s) { this.strings[s].setLoopGain((1.0 - amplitude) * 0.9); this.stringState[s] = 1; }
  controlChange(number, value) {
    if (!inRange(value)) return;
    const n = value * ONE_OVER_128;
    switch (number) {
      case 2: this.couplingGain = 1.5 * BASE_COUPLING * n; break;
      case 4: for (const t of this.strings) t.pluckPosition = n; break;
      case 11: for (const t of this.strings) t.setLoopGain(0.97 + (n * 0.03)); break;
      case 1: this.couplingFilter.setPole(0.98 * n); break;
      case 128: this.pickFilter.setPole(0.95 * n); break;
    }
  }
  tick() { this.run(); return this.out; }
  run() {
    let output = 0.0;
    this.last = this.couplingGain * (this.couplingFilter.in = this.last, this.couplingFilter.run(), this.couplingFilter.out) / this.strings.length;
    const silentFor = Math.floor(0.1 * this.sampleRate);
    for (let i = 0; i < this.strings.length; i++) {
      if (this.stringState[i] === 0) continue;
      let temp = 0.0;
      if (this.filePointer[i] < this.excitation.length && this.pluckGains[i] > 0.2) temp += this.pluckGains[i] * this.excitation[this.filePointer[i]++];
      temp += this.last;
      output += (this.strings[i].in = temp, this.strings[i].run(), this.strings[i].out);
      if (this.stringState[i] === 1) {
        if (Math.abs(this.strings[i].last) < 0.001) this.decayCounter[i]++;
        else this.decayCounter[i] = 0;
        if (this.decayCounter[i] > silentFor) { this.stringState[i] = 0; this.decayCounter[i] = 0; }
      }
    }
    this.last = output;
    this.out = output;
  }
}

/** The defaults of the group 1 options with one default for every model (PhysicalModels.OptionDefaults). */
export const OPTION_DEFAULTS = {
  jet: 50, 'jet-reflection': 50, 'end-reflection': 50, 'breath-sustain': 80,
  aperture: 50, 'blow-position': 20, lip: 50, slide: 50, softness: 50, tonehole: 100, vent: 0, 'fipple-pitch': 50, 'fipple-gain': 50, 'blow-pitch': 50,
  'bow-pressure': 50, 'bow-position': 12.7236, pickup: 40, sustain: 83.3, body: 50, detune: 5, coupling: 66.7, 'breath-cutoff': 500,
};
const D = OPTION_DEFAULTS;

// a percent option: applied when it is written and differs from the default (auto and empty leave the instrument as STK builds it)
// The jet of the flute: up to 100 % through STK control 2 (0.08 + 0.48 x value); above it, the same line on to 1.04 at 200 % (ChucK's jetDelay
// takes the ratio itself).
function jet(text, f, all = false) {
  const written = text('jet');
  if (written === '' || written === 'auto') return;
  const percent = Math.min(200, Math.max(0, numberOf(written, D.jet)));
  if (percent === D.jet && !all) return;
  if (percent <= 100) f.controlChange(2, (percent / 100.0) * 128); else f.setJetDelay(0.08 + (0.48 * (percent / 100.0)));
}


// A time option of the flute in samples (0 to 200 ms), or null when it is not written, auto, or 0 ms (its default) without a preset (all: false);
// with one (all: true) 0 ms is applied.
function msOf(text, name, rate, all = false, max = 200) {
  let written = String(text(name) ?? '').trim();
  if (written === '' || written === 'auto') return null;
  if (written.endsWith('ms')) written = written.slice(0, -2);
  const ms = Math.min(max, Math.max(0, numberOf(written, 0)));
  return ms === 0 && !all ? null : Math.round(ms * rate / 1000.0);
}

// The tuning of the tones of the flute presets (PhysicalModels.Tuning9 and Tuning3): pairs of a note's frequency in Hz and its correction in cents,
// measured every two semitones from C4 to E6 at 44.1 kHz; below and above, the end values.
const TUNING_9 = [
  261.626, -45.0, 293.665, -39.0, 329.628, -33.0, 369.994, -28.0, 415.305, -24.0,
  466.164, -20.0, 523.251, -17.0, 587.330, -13.0, 659.255, -10.0, 739.989, -7.0,
  830.609, -5.0, 932.328, -2.0, 1046.502, 0.0, 1174.659, 3.0, 1318.510, -30.0,
];
// from ample 4 on (HighNotes): the -30 cents at e6 were measured on a note without a tone
const TUNING_9_HELD = [...TUNING_9.slice(0, -1), 0.0];
const TUNING_3 = [
  261.626, 8.0, 293.665, 9.0, 329.628, 13.0, 369.994, 16.0, 415.305, 18.0,
  466.164, 21.0, 523.251, 23.0, 587.330, 24.0, 659.255, 25.0, 739.989, 26.0,
  830.609, 26.0, 932.328, 26.0, 1046.502, 27.0, 1174.659, 26.0, 1318.510, 26.0,
];

/** The flute presets (PhysicalModels.FlutePresets): ChucK's Flute controls (jetDelay, jetReflection, endReflection, noiseGain, vibratoFreq, vibratoGain,
 * pressure) as ChucK maps them, then the noise (a factor), the fade of the noise in ms (0: it stays), the tuning and a level that brings the preset
 * near the plain flute (measured on one phrase: about -9 dB and +9 dB) and the jet reflection at the start of a note from silence (0: none; it goes
 * back over 60 ms, and the breath goes straight to its level: velvet speaks in about 50 ms instead of 0.5 s on A4 and 1 s on C4); every preset plays legato with a
 * glide of 20 ms, a first attack of 30 ms, the noise 50 ms late and reflections that add up to 0.8 after the note-off. A rename is the key here, in
 * PhysicalModels.FlutePresets and in spec/templates/physical.json. */
export const FLUTE_PRESETS = {
  'velvet': [0.635095, 0.128101, 0.955012, 0.502305, 3.329017, 0.020460, 0.139014, 1.0, 200.0, TUNING_9, 0.35, 0.6],
  'velvet-pure': [0.635095, 0.128101, 0.955012, 0.502305, 3.329017, 0.020460, 0.139014, 0.0, 0.0, TUNING_9, 0.35, 0.6],
  'crystal': [0.715627, 0.886769, 0.367547, 0.098785, 8.386506, 0.312175, 0.091329, 1.0, 0.0, TUNING_3, 2.85, 0.0],
};

// true when the name is a flute preset (then set on the flute)
function flutePreset(name, f, rate, highNotes) {
  const p = Object.hasOwn(FLUTE_PRESETS, name) ? FLUTE_PRESETS[name] : null;
  if (!p) return false;
  f.setJetDelay(p[0]); f.setJetReflection(p[1]); f.setEndReflection(p[2]); f.noiseGain = p[3] * 0.4 * p[7]; f.setVibratoFrequency(p[4]); f.vibratoGain = p[5] * 0.4;
  if (highNotes && (name === 'velvet' || name === 'velvet-pure')) { f.highBreath = 1.25; f.highReflection = 0.3; }   // measured (HighNotes)
  f.setBreathSustain(p[6]); f.noiseFadeSamples = Math.round(p[8] * rate / 1000.0); f.tuneTable = highNotes && p[9] === TUNING_9 ? TUNING_9_HELD : p[9]; f.outputTrim = p[10];
  if (p[11] > 0.0) {
    f.speakReflection = p[11]; f.speakSamples = Math.round(60.0 * rate / 1000.0); f.blowToSustain = true; f.primeLevel = 0.4;
  }
  f.releaseDamp = Math.min(1.0, 0.8 / (p[1] + p[2])); f.chuckLoop = true;
  f.legato = true; f.glideSamples = Math.round(20.0 * rate / 1000.0); f.attackSamples = Math.round(30.0 * rate / 1000.0); f.noiseDelaySamples = Math.round(50.0 * rate / 1000.0);
  return true;
}

function cc(text, name, defaultPercent, apply, all = false) {
  const written = text(name);
  if (written === '' || written === 'auto') return;
  const percent = Math.min(100, Math.max(0, numberOf(written, defaultPercent)));
  if (percent !== defaultPercent || all) apply(percent / 100.0);
}
// an option in Hz: applied when it is written and differs from the default
function hz(text, name, defaultHz, apply, max = 20, all = false) {
  const written = text(name);
  if (written === '' || written === 'auto') return;
  const v = Math.min(max, Math.max(0, numberOf(written, defaultHz)));
  if (v !== defaultHz || all) apply(v);
}

// an instrument whose controls are sent again after every note-on (Brass sets its lip and slide from the note's frequency)
class EachNote {
  constructor(inner, controls) { this.in = 0; this.out = 0; this.inner = inner; this.controls = controls; }
  noteOn(f, amplitude) { this.inner.noteOn(f, amplitude); for (const [number, value] of this.controls) this.inner.controlChange(number, value); }
  noteOff(amplitude) { this.inner.noteOff(amplitude); }
  controlChange(number, value) { this.inner.controlChange(number, value); }
  tick() { this.run(); return this.out; }
  run() { this.inner.run(); this.out = VOICE_OUT[0]; }   // the inner instrument left its sample in VOICE_OUT
  startBlowing(amplitude, rate) { this.inner.startBlowing(amplitude, rate); }
  setPressure(v) { this.inner.setPressure(v); }
}

// the instruments with a breath (IStkBreath of the C#): the player sends them a fixed pressure or a pressure curve
for (const C of [Flute, Saxofony, Brass, Recorder, BlowBotl, BlowHole, Whistle, Bowed, EachNote]) C.prototype.breath = true;

// the tuning of a made instrument (PhysicalModels.WithExact): on the instrument, the one inside EachNote and the strings of mandolin and guitar
function withExact(instrument, exact) {
  instrument.exact = exact;
  if (instrument.inner) instrument.inner.exact = exact;
  for (const s of instrument.strings ?? []) s.exact = exact;
  return instrument;
}

/** Group 1's models, as PhysicalModels.AddGroup1 adds them. */
export function addGroup1(models) {
  const add = (name, make) => { models[name] = { make: (text, rate, random) => withExact(make(text, rate, random), exactOf(text)) }; };
  add('flute', (text, rate, random) => {
    const f = new Flute(rate, random);
    // with a preset every written value is applied, its default and 0 ms too; without one a written default leaves the STK flute (ample 1 and 2)
    const all = flutePreset(text('preset'), f, rate, text('high-notes') !== SOUND_LEGACY);
    jet(text, f, all);
    cc(text, 'jet-reflection', D['jet-reflection'], (v) => f.setJetReflection(v), all);
    cc(text, 'end-reflection', D['end-reflection'], (v) => f.setEndReflection(v), all);
    cc(text, 'breath-sustain', D['breath-sustain'], (v) => f.setBreathSustain(v), all);
    if (text('legato') === 'on') f.legato = true;
    const glide = msOf(text, 'glide', rate, all); if (glide !== null) f.glideSamples = glide;
    if (text('legato') === 'off') f.legato = false;
    const attack = msOf(text, 'breath-attack', rate, all); if (attack !== null) f.attackSamples = attack;
    const delay = msOf(text, 'noise-delay', rate, all); if (delay !== null) f.noiseDelaySamples = delay;
    const fade = msOf(text, 'noise-fade', rate, all, 2000); if (fade !== null) f.noiseFadeSamples = fade;
    cc(text, 'noise', 37.5, (v) => f.controlChange(4, v * 128), all);
    cc(text, 'vibrato', 12.5, (v) => f.controlChange(1, v * 128), all);
    hz(text, 'vibrato-rate', 5.925, (v) => f.setVibratoFrequency(v), 20, all);
    return f;
  });
  add('saxofony', (text, rate, random) => {
    const s = new Saxofony(rate, random);
    cc(text, 'reed', 50, (v) => s.controlChange(2, v * 128));
    cc(text, 'aperture', D.aperture, (v) => s.controlChange(26, v * 128));
    cc(text, 'blow-position', D['blow-position'], (v) => s.controlChange(11, v * 128));
    cc(text, 'noise', 50, (v) => s.controlChange(4, v * 128));
    cc(text, 'vibrato', 20, (v) => s.controlChange(1, v * 128));
    hz(text, 'vibrato-rate', 5.735, (v) => s.setVibratoFrequency(v));
    return s;
  });
  add('brass', (text, rate) => {
    const b = new Brass(rate);
    cc(text, 'vibrato', 0, (v) => b.controlChange(1, v * 128));
    hz(text, 'vibrato-rate', 6.137, (v) => b.setVibratoFrequency(v));
    const each = [];
    cc(text, 'lip', D.lip, (v) => each.push([2, v * 128]));
    cc(text, 'slide', D.slide, (v) => each.push([4, v * 128]));
    return each.length === 0 ? b : new EachNote(b, each);
  });
  add('recorder', (text, rate, random) => {
    const r = new Recorder(rate, random);
    cc(text, 'softness', D.softness, (v) => r.controlChange(2, v * 128));
    cc(text, 'noise', 20, (v) => r.controlChange(4, v * 128));
    cc(text, 'vibrato', 0, (v) => r.controlChange(1, v * 128));
    hz(text, 'vibrato-rate', 4, (v) => r.setVibratoFrequency(v));
    hz(text, 'breath-cutoff', D['breath-cutoff'], (v) => r.setBreathCutoff(v), 2000);
    return r;
  });
  add('blowbotl', (text, rate, random) => {
    const b = new BlowBotl(rate, random);
    cc(text, 'noise', 200 / 3.0, (v) => b.controlChange(4, v * 128));
    cc(text, 'vibrato', 0, (v) => b.controlChange(1, v * 128));
    hz(text, 'vibrato-rate', 5.925, (v) => b.setVibratoFrequency(v));
    return b;
  });
  add('blowhole', (text, rate, random) => {
    const b = new BlowHole(rate, random);
    cc(text, 'reed', 14 / 0.26, (v) => b.controlChange(2, v * 128));
    cc(text, 'noise', 50, (v) => b.controlChange(4, v * 128));
    cc(text, 'tonehole', D.tonehole, (v) => b.controlChange(11, v * 128));
    cc(text, 'vent', D.vent, (v) => b.controlChange(1, v * 128));
    return b;
  });
  add('whistle', (text, rate, random) => {
    const w = new Whistle(rate, random);
    cc(text, 'noise', 50, (v) => w.controlChange(4, v * 128));
    cc(text, 'fipple-pitch', D['fipple-pitch'], (v) => w.controlChange(11, v * 128));
    cc(text, 'fipple-gain', D['fipple-gain'], (v) => w.controlChange(1, v * 128));
    cc(text, 'blow-pitch', D['blow-pitch'], (v) => w.controlChange(2, v * 128));
    return w;
  });
  add('bowed', (text, rate) => {
    const b = new Bowed(rate);
    cc(text, 'bow-pressure', D['bow-pressure'], (v) => b.controlChange(2, v * 128));
    cc(text, 'bow-position', D['bow-position'], (v) => b.controlChange(4, v * 128));
    cc(text, 'vibrato', 0, (v) => b.controlChange(1, v * 128));
    hz(text, 'vibrato-rate', 6.12723, (v) => b.setVibratoFrequency(v));
    return b;
  });
  add('plucked', (text, rate, random) => new Plucked(rate, random));
  add('sitar', (text, rate, random) => new Sitar(rate, random));
  add('mandolin', (text, rate) => {
    const m = new Mandolin(rate);
    cc(text, 'pickup', D.pickup, (v) => m.controlChange(4, v * 128));
    cc(text, 'sustain', D.sustain, (v) => m.controlChange(11, v * 128));
    cc(text, 'body', D.body, (v) => m.controlChange(2, v * 128));
    cc(text, 'detune', D.detune, (v) => m.controlChange(1, v * 128));
    const mic = text('mic');
    if (mic !== '' && mic !== '1') m.mic = Math.trunc(Math.min(12, Math.max(1, numberOf(mic, 1)))) - 1;
    return m;
  });
  models.guitar = {
    make() { throw new Error('guitar hands out its notes itself'); },
    poly(text, rate, random, voices) {
      const g = withExact(new Guitar(rate, random, Math.max(voices, 1)), exactOf(text));
      cc(text, 'pickup', D.pickup, (v) => g.controlChange(4, v * 128));
      cc(text, 'coupling', D.coupling, (v) => g.controlChange(2, v * 128));
      return g;
    },
  };
}
