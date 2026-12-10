// Twin of the Plaits engines 20 (ModalEngine.cs), 21 (BassDrumEngine.cs), 22 (SnareDrumEngine.cs) and 23 (HiHatEngine.cs) (Plaits by Emilie
// Gillet, MIT; ported for the macro block). Single-precision steps as in macro-stmlib.mjs.
import {
  f, trunc, constrain, interpolate, semitonesToRatio, sqrtF, softClip, Interp, Svf, OnePoleFilter, CosineOscillator, tanApprox, FAST, DIRTY,
  ACCURATE, LP, BP, HP, onePole, slope,
} from './macro-stmlib.mjs';
import { noteToFrequency, sine, dust, toUint, SineOscillator, Oscillator, SQUARE, SAW, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';

const isSustain = (p) => (p.trigger & T_UNPATCHED) !== 0;
const isTrigger = (p) => (p.trigger & T_RISING) !== 0;

export class ResonatorSvf {
  constructor(batch) {
    this.batch = batch; this.state1 = new Float32Array(batch); this.state2 = new Float32Array(batch);
    this.g = new Float32Array(batch); this.rPlusG = new Float32Array(batch); this.h = new Float32Array(batch);
  }
  init() { this.state1.fill(0); this.state2.fill(0); }
  process(mode, add, fr, q, gain, input, output) {
    const { batch, g, h, rPlusG, state1, state2 } = this;
    for (let i = 0; i < batch; i++) {
      g[i] = tanApprox(FAST, fr[i]);
      const r = f(1 / q[i]);
      h[i] = f(1 / f(f(1 + f(r * g[i])) + f(g[i] * g[i])));
      rPlusG[i] = f(r + g[i]);
    }
    const lowPass = mode === LP;
    for (let n = 0; n < input.length; n++) {
      const sIn = input[n];
      let sOut = 0;
      for (let i = 0; i < batch; i++) {
        const hp = f(f(f(sIn - f(rPlusG[i] * state1[i])) - state2[i]) * h[i]);
        const bp = f(f(g[i] * hp) + state1[i]);
        state1[i] = f(f(g[i] * hp) + bp);
        const lp = f(f(g[i] * bp) + state2[i]);
        state2[i] = f(f(g[i] * bp) + lp);
        sOut = f(sOut + f(gain[i] * (lowPass ? lp : bp)));
      }
      output[n] = add ? f(output[n] + sOut) : sOut;
    }
  }
}

function nthHarmonicCompensation(n, stiffness) {
  let stretch = 1;
  for (let i = 0; i < n - 1; i++) { stretch = f(stretch + stiffness); stiffness = f(stiffness * (stiffness < 0 ? f(0.93) : f(0.98))); }
  return f(1 / stretch);
}
export class Resonator {
  constructor() {
    this.modeAmplitude = new Float32Array(24); this.modeFilters = Array.from({ length: 6 }, () => new ResonatorSvf(4));
    this.modeQ = new Float32Array(4); this.modeF = new Float32Array(4); this.modeA = new Float32Array(4); this.resolution = 0;
  }
  init(position, res) {
    this.resolution = Math.min(res, 24);
    const amplitudes = new CosineOscillator();
    amplitudes.init(false, position);
    for (let i = 0; i < res; i++) this.modeAmplitude[i] = f(amplitudes.next() * 0.25);
    for (const r of this.modeFilters) r.init();
  }
  process(f0, structure, brightness, damping, input, output) {
    let stiffness = interpolate(tables().stiffness, structure, 64);
    f0 = f(f0 * nthHarmonicCompensation(3, stiffness));
    let harmonic = f0, stretch = 1;
    const qSqrt = semitonesToRatio(f(damping * f(79.7)));
    let q = f(f(500 * qSqrt) * qSqrt);
    brightness = f(brightness * f(1 - f(structure * f(0.3))));
    brightness = f(brightness * f(1 - f(damping * f(0.3))));
    const qLoss = f(f(f(brightness * f(2 - brightness)) * f(0.85)) + f(0.15));
    let counter = 0, batch = 0;
    for (let i = 0; i < this.resolution; i++) {
      let mf = f(harmonic * stretch);
      if (mf >= f(0.499)) mf = f(0.499);
      const attenuation = f(1 - f(mf * 2));
      this.modeF[counter] = mf;
      this.modeQ[counter] = f(1 + f(mf * q));
      this.modeA[counter] = f(this.modeAmplitude[i] * attenuation);
      if (++counter === 4) { counter = 0; this.modeFilters[batch++].process(BP, true, this.modeF, this.modeQ, this.modeA, input, output); }
      stretch = f(stretch + stiffness);
      stiffness = f(stiffness * (stiffness < 0 ? f(0.93) : f(0.98)));
      harmonic = f(harmonic + f0);
      q = f(q * qLoss);
    }
  }
}

const ONE = Float32Array.of(1);
class ModalVoice {
  constructor(random) { this.random = random; this.excitationFilter = new ResonatorSvf(1); this.resonator = new Resonator(); this.cutoffs = new Float32Array(1); this.qs = new Float32Array(1); }
  init() { this.excitationFilter.init(); this.resonator.init(f(0.015), 24); }
  render(sustain, trigger, accent, f0, structure, brightness, damping, temp, output, aux) {
    const size = output.length, density = f(brightness * brightness);
    brightness = f(brightness + f(f(0.25 * accent) * f(1 - brightness)));
    damping = f(damping + f(f(0.25 * accent) * f(1 - damping)));
    const range = sustain ? 36 : 60;
    const fr = sustain ? f(4 * f0) : f(2 * f0);
    const cutoff = Math.min(f(fr * semitonesToRatio(f(f(f(brightness * f(2 - brightness)) - 0.5) * range))), f(0.499));
    const q = sustain ? f(0.7) : 1.5;
    if (sustain) {
      const dustF = f(f(0.00005) + f(f(f(0.99995) * density) * density));
      for (let i = 0; i < size; i++) temp[i] = f(f(dust(this.random, dustF) * f(4 - f(dustF * 3))) * accent);
    } else {
      temp.fill(0);
      if (trigger) {
        const attenuation = f(1 - f(damping * 0.5));
        const amplitude = f(f(f(0.12) + f(f(0.08) * accent)) * attenuation);
        temp[0] = f(f(amplitude * semitonesToRatio(f(f(cutoff * cutoff) * 24))) / cutoff);
      }
    }
    this.cutoffs[0] = cutoff; this.qs[0] = q;
    this.excitationFilter.process(LP, false, this.cutoffs, this.qs, ONE, temp, temp);
    for (let i = 0; i < size; i++) aux[i] = f(aux[i] + temp[i]);
    this.resonator.process(f0, structure, brightness, damping, temp, output);
  }
}
export class ModalEngine extends Engine {
  constructor() { super(); this.temp = new Float32Array(MAX_BLOCK_SIZE); }
  init(random) { this.voice = new ModalVoice(random); this.harmonicsLp = 0; this.reset(); }
  reset() { this.voice.init(); }
  render(p, output, aux, enveloped) {
    output.fill(0); aux.fill(0);
    this.harmonicsLp = onePole(this.harmonicsLp, p.harmonics, f(0.01));
    this.voice.render(isSustain(p), isTrigger(p), p.accent, noteToFrequency(p.note), this.harmonicsLp, p.timbre, p.morph, this.temp.subarray(0, output.length), output, aux);
    return enveloped;
  }
}

class Overdrive {
  init() { this.preGain = 0; this.postGain = 0; }
  process(drive, io) {
    const size = io.length, drive2 = f(drive * drive), preA = f(drive * 0.5), preB = f(f(f(drive2 * drive2) * drive) * 24);
    const pre = f(preA + f(f(preB - preA) * drive2));
    const squashed = f(drive * f(2 - drive));
    const post = f(1 / softClip(f(f(0.33) + f(squashed * f(pre - f(0.33))))));
    const prm = new Interp(this, 'preGain', pre, size), pom = new Interp(this, 'postGain', post, size);
    for (let i = 0; i < size; i++) { const p = f(prm.next() * io[i]); io[i] = f(softClip(p) * pom.next()); }
  }
}

const BD_TRIGGER_PULSE = trunc(f(f(1.0e-3) * 48000)), BD_FM_PULSE = trunc(f(f(6.0e-3) * 48000));
const BD_PULSE_DECAY = f(1 - f(1 / f(f(0.2e-3) * 48000))), BD_PULSE_FILTER = f(1 / f(f(0.1e-3) * 48000)), BD_RETRIG = f(1 - f(1 / f(f(0.05) * 48000)));
const diode = (x) => { if (x >= 0) return x; x = f(x * 2); return f(f(f(0.7) * x) / f(1 + Math.abs(x))); };
class AnalogBassDrum {
  constructor() { this.resonator = new Svf(); this.oscillator = new SineOscillator(); }
  init() {
    this.pulseRemaining = 0; this.fmPulseRemaining = 0;
    this.pulse = 0; this.pulseHeight = 0; this.pulseLp = 0; this.fmPulseLp = 0; this.retrigPulse = 0; this.lpOut = 0; this.toneLp = 0; this.sustainGain = 0;
    this.resonator.init(); this.oscillator.init();
  }
  render(sustain, trigger, accent, f0, tone, decay, attackFmAmount, selfFmAmount, output) {
    const size = output.length;
    const scale = f(f(0.001) / f0);
    const q = f(1500 * semitonesToRatio(f(decay * 80)));
    const toneF = Math.min(f(f(4 * f0) * semitonesToRatio(f(tone * 108))), 1);
    const exciterLeak = f(f(0.08) * f(tone + 0.25));
    if (trigger) {
      this.pulseRemaining = BD_TRIGGER_PULSE; this.fmPulseRemaining = BD_FM_PULSE;
      this.pulseHeight = f(3 + f(7 * accent)); this.lpOut = 0;
    }
    const sgm = new Interp(this, 'sustainGain', f(accent * decay), size);
    for (let n = 0; n < size; n++) {
      let p;
      if (this.pulseRemaining !== 0) {
        --this.pulseRemaining;
        p = this.pulseRemaining !== 0 ? this.pulseHeight : f(this.pulseHeight - 1);
        this.pulse = p;
      } else { this.pulse = f(this.pulse * BD_PULSE_DECAY); p = this.pulse; }
      if (sustain) p = 0;
      this.pulseLp = onePole(this.pulseLp, p, BD_PULSE_FILTER);
      p = diode(f(f(p - this.pulseLp) + f(p * f(0.044))));
      let fmPulse = 0;
      if (this.fmPulseRemaining !== 0) {
        --this.fmPulseRemaining;
        fmPulse = 1;
        this.retrigPulse = this.fmPulseRemaining !== 0 ? 0 : f(-0.8);
      } else this.retrigPulse = f(this.retrigPulse * BD_RETRIG);
      if (sustain) fmPulse = 0;
      this.fmPulseLp = onePole(this.fmPulseLp, fmPulse, BD_PULSE_FILTER);
      const punch = f(f(0.7) + diode(f(f(10 * this.lpOut) - 1)));
      const attackFm = f(f(this.fmPulseLp * f(1.7)) * attackFmAmount);
      const selfFm = f(f(punch * f(0.08)) * selfFmAmount);
      const fr = constrain(f(f0 * f(f(1 + attackFm) + selfFm)), 0, f(0.4));
      let resonatorOut;
      if (sustain) [resonatorOut, this.lpOut] = this.oscillator.nextQuadrature(fr, sgm.next());
      else {
        this.resonator.setFQ(DIRTY, fr, f(1 + f(q * fr)));
        [resonatorOut, this.lpOut] = this.resonator.process2(BP, LP, f(f(p - f(this.retrigPulse * f(0.2))) * scale));
      }
      this.toneLp = onePole(this.toneLp, f(f(p * exciterLeak) + resonatorOut), toneF);
      output[n] = this.toneLp;
    }
  }
}

class SyntheticBassDrum {
  constructor(random) { this.random = random; this.clickFilter = new Svf(); }
  init() {
    this.phase = 0; this.phaseNoise = 0; this.f0State = 0; this.fm = 0; this.fmLp = 0; this.bodyEnvLp = 0; this.bodyEnv = 0;
    this.bodyEnvPulseWidth = 0; this.fmPulseWidth = 0; this.toneLp = 0; this.sustainGain = 0; this.clickLp = 0; this.clickHp = 0;
    this.transientEnv = this.transientEnv ?? 0; this.transientEnvLp = this.transientEnvLp ?? 0;
    this.clickFilter.init(); this.clickFilter.setFQ(FAST, f(5000 / 48000), 2);
    this.noiseLp = 0; this.noiseHp = 0;
  }
  click(input) {
    this.clickLp = slope(this.clickLp, input, 0.5, f(0.1));
    this.clickHp = onePole(this.clickHp, this.clickLp, f(0.04));
    return this.clickFilter.process(LP, f(this.clickLp - this.clickHp));
  }
  noise() {
    const s = this.random.getFloat();
    this.noiseLp = onePole(this.noiseLp, s, f(0.05));
    this.noiseHp = onePole(this.noiseHp, this.noiseLp, f(0.005));
    return f(this.noiseLp - this.noiseHp);
  }
  render(sustain, trigger, accent, f0, tone, decay, dirtiness, fmEnvelopeAmount, fmEnvelopeDecay, output) {
    const size = output.length;
    decay = f(decay * decay);
    fmEnvelopeDecay = f(fmEnvelopeDecay * fmEnvelopeDecay);
    const f0m = new Interp(this, 'f0State', f0, size);
    dirtiness = f(dirtiness * Math.max(f(1 - f(8 * f0)), 0));
    const fmDecay = f(1 - f(1 / f(f(f(0.008) * f(1 + f(fmEnvelopeDecay * 4))) * 48000)));
    const bodyEnvDecay = f(1 - f(f(1 / f(f(0.02) * 48000)) * semitonesToRatio(f(-decay * 60))));
    const transientEnvDecay = f(1 - f(1 / f(f(0.005) * 48000)));
    const toneF = Math.min(f(f(4 * f0) * semitonesToRatio(f(tone * 108))), 1);
    const transientLevel = tone;
    if (trigger) {
      this.fm = 1;
      this.bodyEnv = this.transientEnv = f(f(0.3) + f(f(0.7) * accent));
      this.bodyEnvPulseWidth = trunc(f(48000 * f(0.001)));
      this.fmPulseWidth = trunc(f(48000 * f(0.0013)));
    }
    const sgm = new Interp(this, 'sustainGain', f(accent * decay), size);
    for (let n = 0; n < size; n++) {
      this.phaseNoise = onePole(this.phaseNoise, f(this.random.getFloat() - 0.5), f(0.002));
      let mix = 0;
      if (sustain) {
        this.phase = f(this.phase + f0m.next());
        if (this.phase >= 1) this.phase = f(this.phase - 1);
        const body = distortedSineBd(this.phase, this.phaseNoise, dirtiness);
        mix = f(mix - transistorVca(body, sgm.next()));
      } else {
        if (this.fmPulseWidth !== 0) { --this.fmPulseWidth; this.phase = 0.25; }
        else {
          this.fm = f(this.fm * fmDecay);
          const fmAmount = f(1 + f(f(fmEnvelopeAmount * f(3.5)) * this.fmLp));
          this.phase = f(this.phase + Math.min(f(f0m.next() * fmAmount), 0.5));
          if (this.phase >= 1) this.phase = f(this.phase - 1);
        }
        if (this.bodyEnvPulseWidth !== 0) --this.bodyEnvPulseWidth;
        else { this.bodyEnv = f(this.bodyEnv * bodyEnvDecay); this.transientEnv = f(this.transientEnv * transientEnvDecay); }
        const k = f(0.1);
        this.bodyEnvLp = onePole(this.bodyEnvLp, this.bodyEnv, k);
        this.transientEnvLp = onePole(this.transientEnvLp, this.transientEnv, k);
        this.fmLp = onePole(this.fmLp, this.fm, k);
        const body = distortedSineBd(this.phase, this.phaseNoise, dirtiness);
        const transient = f(this.click(this.bodyEnvPulseWidth !== 0 ? 0 : 1) + this.noise());
        mix = f(mix - transistorVca(body, this.bodyEnvLp));
        mix = f(mix - f(f(transient * this.transientEnvLp) * transientLevel));
      }
      this.toneLp = onePole(this.toneLp, mix, toneF);
      output[n] = this.toneLp;
    }
  }
}
function distortedSineBd(p, noise, dirtiness) {
  p = f(p + f(noise * dirtiness));
  p = f(p - trunc(p));
  const triangle = f(f((p < 0.5 ? p : f(1 - p)) * 4) - 1);
  const s = f(f(2 * triangle) / f(1 + Math.abs(triangle)));
  const clean = sine(f(p + 0.75));
  return f(s + f(f(1 - dirtiness) * f(clean - s)));
}
function transistorVca(s, gain) {
  s = f(f(s - f(0.6)) * gain);
  return f(f(f(3 * s) / f(2 + Math.abs(s))) + f(gain * f(0.3)));
}

export class BassDrumEngine extends Engine {
  constructor() { super(); this.analog = new AnalogBassDrum(); this.overdrive = new Overdrive(); }
  init(random) { this.analog.init(); this.synthetic = new SyntheticBassDrum(random); this.synthetic.init(); this.overdrive.init(); }
  render(p, output, aux, enveloped) {
    const f0 = noteToFrequency(p.note);
    const attackFmAmount = Math.min(f(p.harmonics * 4), 1);
    const selfFmAmount = Math.max(Math.min(f(f(p.harmonics * 4) - 1), 1), 0);
    const drive = f(Math.max(f(f(p.harmonics * 2) - 1), 0) * Math.max(f(1 - f(16 * f0)), 0));
    const sustain = isSustain(p), trigger = isTrigger(p);
    this.analog.render(sustain, trigger, p.accent, f0, p.timbre, p.morph, attackFmAmount, selfFmAmount, output);
    this.overdrive.process(f(0.5 + f(0.5 * drive)), output);
    this.synthetic.render(sustain, trigger, p.accent, f0, p.timbre, p.morph, sustain ? p.harmonics : f(f(0.4) - f(f(0.25 * p.morph) * p.morph)),
      Math.min(f(p.harmonics * 2), 1), Math.max(f(f(p.harmonics * 2) - 1), 0), aux);
    return enveloped;
  }
}

const SD_PULSE_DECAY = f(1 - f(1 / f(f(0.1e-3) * 48000))), SD_TRIGGER_PULSE = trunc(f(f(1.0e-3) * 48000));
const SD_MODES = Float32Array.from([1.00, 2.00, 3.18, 4.16, 5.62]);
class AnalogSnareDrum {
  constructor(random) {
    this.random = random; this.resonator = Array.from({ length: 5 }, () => new Svf()); this.noiseFilter = new Svf();
    this.oscillator = Array.from({ length: 5 }, () => new SineOscillator()); this.f = new Float32Array(5); this.gain = new Float32Array(5);
  }
  init() {
    this.pulseRemaining = 0; this.pulse = 0; this.pulseHeight = 0; this.pulseLp = 0; this.noiseEnvelope = 0; this.sustainGain = 0;
    for (let i = 0; i < 5; i++) { this.resonator[i].init(); this.oscillator[i].init(); }
    this.noiseFilter.init();
  }
  render(sustain, trigger, accent, f0, tone, decay, snappy, output) {
    const size = output.length, fq = this.f, gain = this.gain;
    const decayXt = f(decay * f(1 + f(decay * f(decay - 1))));
    const q = f(2000 * semitonesToRatio(f(decayXt * 84)));
    const noiseDecay = f(1 - f(f(0.0017) * semitonesToRatio(f(-decay * f(50 + f(snappy * 10))))));
    const exciterLeak = f(f(snappy * f(2 - snappy)) * f(0.1));
    snappy = constrain(f(f(snappy * f(1.1)) - f(0.05)), 0, 1);
    if (trigger) { this.pulseRemaining = SD_TRIGGER_PULSE; this.pulseHeight = f(3 + f(7 * accent)); this.noiseEnvelope = 2; }
    for (let i = 0; i < 5; i++) {
      fq[i] = Math.min(f(f0 * SD_MODES[i]), f(0.499));
      this.resonator[i].setFQ(FAST, fq[i], f(1 + f(fq[i] * (i === 0 ? q : f(q * 0.25)))));
    }
    if (tone < f(0.666667)) {
      tone = f(tone * 1.5);
      gain[0] = f(1.5 + f(f(f(1 - tone) * f(1 - tone)) * 4.5));
      gain[1] = f(f(2 * tone) + f(0.15));
      gain.fill(0, 2);
    } else {
      tone = f(f(tone - f(0.666667)) * 3);
      gain[0] = f(1.5 - f(tone * 0.5));
      gain[1] = f(f(2.15) - f(tone * f(0.7)));
      for (let i = 2; i < 5; i++) { gain[i] = tone; tone = f(tone * tone); }
    }
    const fNoise = constrain(f(f0 * 16), 0, f(0.499));
    this.noiseFilter.setFQ(FAST, fNoise, f(1 + f(fNoise * 1.5)));
    const sgm = new Interp(this, 'sustainGain', f(accent * decay), size);
    for (let n = 0; n < size; n++) {
      let p;
      if (this.pulseRemaining !== 0) {
        --this.pulseRemaining;
        p = this.pulseRemaining !== 0 ? this.pulseHeight : f(this.pulseHeight - 1);
        this.pulse = p;
      } else { this.pulse = f(this.pulse * SD_PULSE_DECAY); p = this.pulse; }
      const sgv = sgm.next();
      this.pulseLp = onePole(this.pulseLp, p, 0.75);
      let shell = 0;
      for (let i = 0; i < 5; i++) {
        const excitation = i === 0 ? f(f(p - this.pulseLp) + f(f(0.006) * p)) : f(f(0.026) * p);
        shell = f(shell + f(gain[i] * (sustain ? f(f(this.oscillator[i].next(fq[i]) * sgv) * 0.25)
          : f(this.resonator[i].process(BP, excitation) + f(excitation * exciterLeak)))));
      }
      shell = softClip(shell);
      let noise = f(f(2 * this.random.getFloat()) - 1);
      if (noise < 0) noise = 0;
      this.noiseEnvelope = f(this.noiseEnvelope * noiseDecay);
      noise = f(noise * f(f((sustain ? sgv : this.noiseEnvelope) * snappy) * 2));
      noise = this.noiseFilter.process(BP, noise);
      output[n] = f(noise + f(shell * f(1 - snappy)));
    }
  }
}

const distortedSineSd = (p) => { const tri = f(f((p < 0.5 ? p : f(1 - p)) * 4) - f(1.3)); return f(f(2 * tri) / f(1 + Math.abs(tri))); };
class SyntheticSnareDrum {
  constructor(random) { this.random = random; this.phase = new Float32Array(2); this.drumLp = new OnePoleFilter(); this.snareHp = new OnePoleFilter(); this.snareLp = new Svf(); }
  init() {
    this.phase.fill(0); this.drumAmplitude = 0; this.snareAmplitude = 0; this.fm = 0; this.holdCounter = 0; this.sustainGain = 0;
    this.drumLp.init(); this.snareHp.init(); this.snareLp.init();
  }
  render(sustain, trigger, accent, f0, fmAmount, decay, snappy, output) {
    const size = output.length, ph = this.phase;
    const decayXt = f(decay * f(1 + f(decay * f(decay - 1))));
    fmAmount = f(fmAmount * fmAmount);
    const drumDecay = f(1 - f(f(1 / f(f(0.015) * 48000)) * semitonesToRatio(f(f(f(-decayXt * 72) - f(fmAmount * 12)) + f(snappy * 7)))));
    const snareDecay = f(1 - f(f(1 / f(f(0.01) * 48000)) * semitonesToRatio(f(f(-decay * 60) - f(snappy * 7)))));
    const fmDecay = f(1 - f(1 / f(f(0.007) * 48000)));
    snappy = constrain(f(f(snappy * f(1.1)) - f(0.05)), 0, 1);
    const drumLevel = sqrtF(f(1 - snappy)), snareLevel = sqrtF(snappy);
    const snareFMin = Math.min(f(10 * f0), 0.5), snareFMax = Math.min(f(35 * f0), 0.5);
    this.snareHp.setF(FAST, snareFMin);
    this.snareLp.setFQ(FAST, snareFMax, f(0.5 + f(2 * snappy)));
    this.drumLp.setF(FAST, f(3 * f0));
    if (trigger) {
      this.snareAmplitude = this.drumAmplitude = f(f(0.3) + f(f(0.7) * accent));
      this.fm = 1; ph[0] = 0; ph[1] = 0;
      this.holdCounter = trunc(f(f(f(0.04) + f(decay * f(0.03))) * 48000));
    }
    const sgm = new Interp(this, 'sustainGain', f(accent * decay), size);
    for (let n = 0; n < size; n++) {
      const remaining = size - 1 - n;
      if (sustain) { this.snareAmplitude = sgm.next(); this.drumAmplitude = this.snareAmplitude; this.fm = 0; }
      else {
        this.drumAmplitude = f(this.drumAmplitude * (this.drumAmplitude > f(0.03) || (remaining & 1) === 0 ? drumDecay : 1));
        if (this.holdCounter !== 0) --this.holdCounter;
        else this.snareAmplitude = f(this.snareAmplitude * snareDecay);
        this.fm = f(this.fm * fmDecay);
      }
      let resetNoise = 0;
      let rna = constrain(f(f(0.125 - f0) * 8), 0, 1);
      rna = f(rna * rna);
      rna = f(rna * fmAmount);
      resetNoise = f(resetNoise + (ph[0] > 0.5 ? -1 : 1));
      resetNoise = f(resetNoise + (ph[1] > 0.5 ? -1 : 1));
      resetNoise = f(resetNoise * f(rna * f(0.025)));
      const fr = f(f0 * f(1 + f(fmAmount * f(4 * this.fm))));
      ph[0] = f(ph[0] + fr);
      ph[1] = f(ph[1] + f(fr * f(1.47)));
      if (rna > f(0.1)) {
        if (ph[0] >= f(1 + resetNoise)) ph[0] = f(1 - ph[0]);
        if (ph[1] >= f(1 + resetNoise)) ph[1] = f(1 - ph[1]);
      } else {
        if (ph[0] >= 1) ph[0] = f(ph[0] - 1);
        if (ph[1] >= 1) ph[1] = f(ph[1] - 1);
      }
      let drum = f(-0.1);
      drum = f(drum + f(distortedSineSd(ph[0]) * f(0.6)));
      drum = f(drum + f(distortedSineSd(ph[1]) * 0.25));
      drum = f(drum * f(this.drumAmplitude * drumLevel));
      drum = this.drumLp.process(LP, drum);
      const noise = this.random.getFloat();
      let snare = this.snareLp.process(LP, noise);
      snare = this.snareHp.process(HP, snare);
      snare = f(f(f(snare + f(0.1)) * f(this.snareAmplitude + this.fm)) * snareLevel);
      output[n] = f(snare + drum);
    }
  }
}

export class SnareDrumEngine extends Engine {
  init(random) { this.analog = new AnalogSnareDrum(random); this.analog.init(); this.synthetic = new SyntheticSnareDrum(random); this.synthetic.init(); }
  render(p, output, aux, enveloped) {
    const f0 = noteToFrequency(p.note), sustain = isSustain(p), trigger = isTrigger(p);
    this.analog.render(sustain, trigger, p.accent, f0, p.timbre, p.morph, p.harmonics, output);
    this.synthetic.render(sustain, trigger, p.accent, f0, p.timbre, p.morph, p.harmonics, aux);
    return enveloped;
  }
}

const SQUARE_RATIOS = Float32Array.from([1.0, 1.304, 1.466, 1.787, 1.932, 2.536]);
class SquareNoise {
  constructor() { this.phase = new Uint32Array(6); this.increment = new Uint32Array(6); }
  init() { this.phase.fill(0); }
  render(f0, temp1, temp2, output) {
    for (let i = 0; i < 6; i++) {
      let fr = f(f0 * SQUARE_RATIOS[i]);
      if (fr >= f(0.499)) fr = f(0.499);
      this.increment[i] = toUint(f(fr * 4294967296));
    }
    for (let n = 0; n < output.length; n++) {
      let noise = 0;
      for (let i = 0; i < 6; i++) { this.phase[i] += this.increment[i]; noise += this.phase[i] >>> 31; }
      output[n] = f(f(f(0.33) * noise) - 1);
    }
  }
}
class RingModNoise {
  constructor() { this.oscillator = Array.from({ length: 6 }, () => new Oscillator()); }
  init() { for (const o of this.oscillator) o.init(); }
  render(f0, temp1, temp2, output) {
    const ratio = f(f0 / f(f(0.01) + f0));
    const at = (hz) => f(f(hz / 48000) * ratio);
    output.fill(0);
    this.renderPair(0, at(200), at(7530), temp1, temp2, output);
    this.renderPair(2, at(510), at(8075), temp1, temp2, output);
    this.renderPair(4, at(730), at(10500), temp1, temp2, output);
  }
  renderPair(index, fa, fb, temp1, temp2, output) {
    this.oscillator[index].render(SQUARE, fa, 0.5, temp1);
    this.oscillator[index + 1].render(SAW, fb, 0.5, temp2);
    for (let n = 0; n < output.length; n++) output[n] = f(output[n] + f(temp1[n] * temp2[n]));
  }
}
class HiHat {
  constructor(random, noise, swingVca, resonance, twoStage) {
    this.random = random; this.metallic = noise; this.swingVca = swingVca; this.resonance = resonance; this.twoStage = twoStage;
    this.coloration = new Svf(); this.hpf = new Svf();
  }
  init() { this.envelope = 0; this.noiseClock = 0; this.noiseSample = 0; this.sustainGain = 0; this.metallic.init(); this.coloration.init(); this.hpf.init(); }
  vca(s, gain) {
    if (!this.swingVca) return f(s * gain);
    s = f(s * (s > 0 ? 4 : f(0.1)));
    s = f(s / f(1 + Math.abs(s)));
    return f(f(s + f(0.1)) * gain);
  }
  render(sustain, trigger, accent, f0, tone, decay, noisiness, temp1, temp2, output) {
    const size = output.length;
    const envelopeDecay = f(1 - f(f(0.003) * semitonesToRatio(f(-decay * 84))));
    const cutDecay = f(1 - f(f(0.0025) * semitonesToRatio(f(-decay * 36))));
    if (trigger) this.envelope = f(f(1.5 + f(0.5 * f(1 - decay))) * f(f(0.3) + f(f(0.7) * accent)));
    this.metallic.render(f(2 * f0), temp1, temp2, output);
    let cutoff = f(f(150 / 48000) * semitonesToRatio(f(tone * 72)));
    cutoff = constrain(cutoff, 0, f(16000 / 48000));
    this.coloration.setFQ(ACCURATE, cutoff, this.resonance ? f(3 + f(3 * tone)) : 1);
    this.coloration.processBuffer(BP, output, output);
    noisiness = f(noisiness * noisiness);
    const noiseF = constrain(f(f0 * f(16 + f(16 * f(1 - noisiness)))), 0, 0.5);
    for (let i = 0; i < size; i++) {
      this.noiseClock = f(this.noiseClock + noiseF);
      if (this.noiseClock >= 1) { this.noiseClock = f(this.noiseClock - 1); this.noiseSample = f(this.random.getFloat() - 0.5); }
      output[i] = f(output[i] + f(noisiness * f(this.noiseSample - output[i])));
    }
    const sgm = new Interp(this, 'sustainGain', f(accent * decay), size);
    for (let i = 0; i < size; i++) {
      this.envelope = f(this.envelope * (this.envelope > 0.5 || !this.twoStage ? envelopeDecay : cutDecay));
      output[i] = this.vca(output[i], sustain ? sgm.next() : this.envelope);
    }
    this.hpf.setFQ(ACCURATE, cutoff, 0.5);
    this.hpf.processBuffer(HP, output, output);
  }
}
export class HiHatEngine extends Engine {
  constructor() { super(); this.temp = new Float32Array(MAX_BLOCK_SIZE * 2); }
  init(random) {
    this.hiHat1 = new HiHat(random, new SquareNoise(), true, true, false);
    this.hiHat2 = new HiHat(random, new RingModNoise(), false, false, true);
    this.hiHat1.init(); this.hiHat2.init();
  }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = noteToFrequency(p.note), sustain = isSustain(p), trigger = isTrigger(p);
    const t1 = this.temp.subarray(0, size), t2 = this.temp.subarray(size, 2 * size);
    this.hiHat1.render(sustain, trigger, p.accent, f0, p.timbre, p.morph, p.harmonics, t1, t2, output);
    this.hiHat2.render(sustain, trigger, p.accent, f0, p.timbre, p.morph, p.harmonics, t1, t2, aux);
    return enveloped;
  }
}
