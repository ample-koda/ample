// Twin of the Plaits engines 20 (ModalEngine.cs), 21 (BassDrumEngine.cs), 22 (SnareDrumEngine.cs) and 23 (HiHatEngine.cs) (Plaits by Emilie
// Gillet, MIT; ported for the macro block). Single-precision steps as in macro-stmlib.mjs.
import {
  f, trunc, constrain, interpolate, semitonesToRatio, sqrtF, softClip, Interp, Svf, OnePoleFilter, CosineOscillator, tanApprox, FAST, DIRTY,
  ACCURATE, LP, BP, HP, onePole, slope, STM, semitonesToRatioCore, tanApproxCore, viewsOf, Views } from './macro-stmlib.mjs';
import { noteToFrequency, sine, dust, toUint, SineOscillator, Oscillator, SQUARE, SAW, MAX_BLOCK_SIZE, noteToFrequencyCore, sineCore, sineNoWrapCore } from './macro-oscillators.mjs';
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
      g[i] = (STM[0] = fr[i], tanApproxCore(FAST), STM[0]);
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
    this.inputs = new Float64Array(4);
  }
  init(position, res) {
    this.resolution = Math.min(res, 24);
    const amplitudes = new CosineOscillator();
    amplitudes.init(false, position);
    for (let i = 0; i < res; i++) this.modeAmplitude[i] = f(amplitudes.next() * 0.25);
    for (const r of this.modeFilters) r.init();
  }
  process(f0, structure, brightness, damping, input, output) {
    const r = this.inputs;
    r[0] = f0; r[1] = structure; r[2] = brightness; r[3] = damping;
    this.run(input, output);
  }
  // process with [f0, structure, brightness, damping] in this.inputs; interpolate and nthHarmonicCompensation(3) written out (#2744: a number into or
  // out of a call that is not inlined is a box), the same steps
  run(input, output) {
    const r = this.inputs, structure = r[1], damping = r[3];
    let f0 = r[0], brightness = r[2];
    const st = tables().stiffness, index = f(structure * 64), integral = index | 0, fractional = f(index - integral);
    let stiffness = f(st[integral] + f(f(st[integral + 1] - st[integral]) * fractional));
    {
      let stretch = 1, k = stiffness;
      for (let i = 0; i < 2; i++) { stretch = f(stretch + k); k = f(k * (k < 0 ? f(0.93) : f(0.98))); }
      f0 = f(f0 * f(1 / stretch));
    }
    let harmonic = f0, stretch = 1;
    const qSqrt = (STM[0] = f(damping * f(79.7)), semitonesToRatioCore(), STM[0]);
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
  constructor(random) {
    this.random = random; this.excitationFilter = new ResonatorSvf(1); this.resonator = new Resonator();
    this.cutoffs = new Float32Array(1); this.qs = new Float32Array(1); this.inputs = new Float64Array(5);
  }
  init() { this.excitationFilter.init(); this.resonator.init(f(0.015), 24); }
  render(sustain, trigger, accent, f0, structure, brightness, damping, temp, output, aux) {
    const r = this.inputs;
    r[0] = accent; r[1] = f0; r[2] = structure; r[3] = brightness; r[4] = damping;
    this.run(sustain, trigger, temp, output, aux);
  }
  // render with [accent, f0, structure, brightness, damping] in this.inputs; dust written out, the resonator through its register (#2744)
  run(sustain, trigger, temp, output, aux) {
    const r = this.inputs, accent = r[0], f0 = r[1], structure = r[2];
    let brightness = r[3], damping = r[4];
    const size = output.length, density = f(brightness * brightness);
    brightness = f(brightness + f(f(0.25 * accent) * f(1 - brightness)));
    damping = f(damping + f(f(0.25 * accent) * f(1 - damping)));
    const range = sustain ? 36 : 60;
    const fr = sustain ? f(4 * f0) : f(2 * f0);
    const cutoff = Math.min(f(fr * (STM[0] = f(f(f(brightness * f(2 - brightness)) - 0.5) * range), semitonesToRatioCore(), STM[0])), f(0.499));
    const q = sustain ? f(0.7) : 1.5;
    if (sustain) {
      const dustF = f(f(0.00005) + f(f(f(0.99995) * density) * density));
      const inv = f(1 / dustF), random = this.random;
      for (let i = 0; i < size; i++) {
        const u = (random.nextFloat(), random.float);
        temp[i] = f(f((u < dustF ? f(u * inv) : 0) * f(4 - f(dustF * 3))) * accent);
      }
    } else {
      temp.fill(0);
      if (trigger) {
        const attenuation = f(1 - f(damping * 0.5));
        const amplitude = f(f(f(0.12) + f(f(0.08) * accent)) * attenuation);
        temp[0] = f(f(amplitude * (STM[0] = f(f(cutoff * cutoff) * 24), semitonesToRatioCore(), STM[0])) / cutoff);
      }
    }
    this.cutoffs[0] = cutoff; this.qs[0] = q;
    this.excitationFilter.process(LP, false, this.cutoffs, this.qs, ONE, temp, temp);
    for (let i = 0; i < size; i++) aux[i] = f(aux[i] + temp[i]);
    const ri = this.resonator.inputs;
    ri[0] = f0; ri[1] = structure; ri[2] = brightness; ri[3] = damping;
    this.resonator.run(temp, output);
  }
}
export class ModalEngine extends Engine {
  constructor() { super(); this.temp = new Float32Array(MAX_BLOCK_SIZE); this.temps = viewsOf(this.temp); }
  init(random) { this.voice = new ModalVoice(random); this.harmonicsLp = 0; this.reset(); }
  reset() { this.voice.init(); }
  render(p, output, aux, enveloped) {
    output.fill(0); aux.fill(0);
    this.harmonicsLp = f(this.harmonicsLp + f(f(0.01) * f(p.harmonics - this.harmonicsLp)));   // onePole, written out (#2744)
    const v = this.voice.inputs;
    STM[0] = p.note; noteToFrequencyCore();
    v[0] = p.accent; v[1] = STM[0]; v[2] = this.harmonicsLp; v[3] = p.timbre; v[4] = p.morph;
    this.voice.run(isSustain(p), isTrigger(p), this.temps[output.length], output, aux);
    return enveloped;
  }
}

class Overdrive {
  a = new Float64Array(8);
  init() { this.preGain = 0; this.postGain = 0; }
  process(drive, io) { const a = this.a; a[0] = drive; this.processA(io); }
  // process with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  processA(io) {
    let drive = this.a[0];
    const size = io.length, drive2 = f(drive * drive), preA = f(drive * 0.5), preB = f(f(f(drive2 * drive2) * drive) * 24);
    const pre = f(preA + f(f(preB - preA) * drive2));
    const squashed = f(drive * f(2 - drive));
    const post = f(1 / (STM[0] = f(f(0.33) + f(squashed * f(pre - f(0.33)))), STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0])))));
    let prmV = this.preGain, prmI = f(f(pre - prmV) / size), pomV = this.postGain, pomI = f(f(post - pomV) / size);
    for (let i = 0; i < size; i++) { const p = f((prmV = f(prmV + prmI)) * io[i]);
    io[i] = f((STM[0] = p,
      STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0])))) * (pomV = f(pomV + pomI))); }
    this.preGain = prmV; this.postGain = pomV;   // the interpolated values back (Interp written out, #2744)
  }
}

const BD_TRIGGER_PULSE = ((f(f(1.0e-3) * 48000)) | 0), BD_FM_PULSE = ((f(f(6.0e-3) * 48000)) | 0);
const BD_PULSE_DECAY = f(1 - f(1 / f(f(0.2e-3) * 48000))), BD_PULSE_FILTER = f(1 / f(f(0.1e-3) * 48000)), BD_RETRIG = f(1 - f(1 / f(f(0.05) * 48000)));
const diode = (x) => { if (x >= 0) return x; x = f(x * 2); return f(f(f(0.7) * x) / f(1 + Math.abs(x))); };
class AnalogBassDrum {
  a = new Float64Array(8);
  constructor() { this.resonator = new Svf(); this.oscillator = new SineOscillator(); }
  init() {
    this.pulseRemaining = 0; this.fmPulseRemaining = 0;
    this.pulse = 0; this.pulseHeight = 0; this.pulseLp = 0; this.fmPulseLp = 0; this.retrigPulse = 0; this.lpOut = 0; this.toneLp = 0; this.sustainGain = 0;
    this.resonator.init(); this.oscillator.init();
  }
  render(sustain, trigger, accent, f0, tone, decay, attackFmAmount, selfFmAmount, output) { const a = this.a; a[0] = accent; a[1] = f0; a[2] = tone;
  a[3] = decay; a[4] = attackFmAmount; a[5] = selfFmAmount; this.renderA(sustain, trigger, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sustain, trigger, output) {
    let accent = this.a[0], f0 = this.a[1], tone = this.a[2], decay = this.a[3], attackFmAmount = this.a[4], selfFmAmount = this.a[5];
    const size = output.length;
    const scale = f(f(0.001) / f0);
    const q = f(1500 * (STM[0] = f(decay * 80), semitonesToRatioCore(), STM[0]));
    const toneF = Math.min(f(f(4 * f0) * (STM[0] = f(tone * 108), semitonesToRatioCore(), STM[0])), 1);
    const exciterLeak = f(f(0.08) * f(tone + 0.25));
    if (trigger) {
      this.pulseRemaining = BD_TRIGGER_PULSE; this.fmPulseRemaining = BD_FM_PULSE;
      this.pulseHeight = f(3 + f(7 * accent)); this.lpOut = 0;
    }
    let sgmV = this.sustainGain, sgmI = f(f(f(accent * decay) - sgmV) / size);
    for (let n = 0; n < size; n++) {
      let p;
      if (this.pulseRemaining !== 0) {
        --this.pulseRemaining;
        p = this.pulseRemaining !== 0 ? this.pulseHeight : f(this.pulseHeight - 1);
        this.pulse = p;
      } else { this.pulse = f(this.pulse * BD_PULSE_DECAY); p = this.pulse; }
      if (sustain) p = 0;
      this.pulseLp = f(this.pulseLp + f(BD_PULSE_FILTER * f(p - this.pulseLp)));
      p = f(f(p - this.pulseLp) + f(p * f(0.044)));
      if (p < 0) { p = f(p * 2); p = f(f(f(0.7) * p) / f(1 + Math.abs(p))); }   // diode, written out (#2744)
      let fmPulse = 0;
      if (this.fmPulseRemaining !== 0) {
        --this.fmPulseRemaining;
        fmPulse = 1;
        this.retrigPulse = this.fmPulseRemaining !== 0 ? 0 : f(-0.8);
      } else this.retrigPulse = f(this.retrigPulse * BD_RETRIG);
      if (sustain) fmPulse = 0;
      this.fmPulseLp = f(this.fmPulseLp + f(BD_PULSE_FILTER * f(fmPulse - this.fmPulseLp)));
      let punchIn = f(f(10 * this.lpOut) - 1);
      if (punchIn < 0) { punchIn = f(punchIn * 2); punchIn = f(f(f(0.7) * punchIn) / f(1 + Math.abs(punchIn))); }   // diode
      const punch = f(f(0.7) + punchIn);
      const attackFm = f(f(this.fmPulseLp * f(1.7)) * attackFmAmount);
      const selfFm = f(f(punch * f(0.08)) * selfFmAmount);
      const fr = (STM[0] = f(f0 * f(f(1 + attackFm) + selfFm)), STM[0] < 0 ? 0 : STM[0] > f(0.4) ? f(0.4) : STM[0]);
      let resonatorOut;
      // nextQuadrature and process2 written out: they gave an array a sample (#2744)
      if (sustain) {
        const o = this.oscillator, amplitude = (sgmV = f(sgmV + sgmI));
        o.phase = f(o.phase + (fr >= 0.5 ? 0.5 : fr));
        if (o.phase >= 1) o.phase = f(o.phase - 1);
        resonatorOut = f(amplitude * (STM[0] = o.phase, sineNoWrapCore(), STM[0]));
        this.lpOut = f(amplitude * (STM[0] = f(o.phase + 0.25), sineNoWrapCore(), STM[0]));
      } else {
        const r = this.resonator;
        r.io[0] = fr; r.io[1] = f(1 + f(q * fr)); r.setFQCore(DIRTY);
        r.io[0] = f(f(p - f(this.retrigPulse * f(0.2))) * scale); r.processCore(BP);
        resonatorOut = r.io[0]; this.lpOut = r.lp;
      }
      this.toneLp = f(this.toneLp + f(toneF * f(f(f(p * exciterLeak) + resonatorOut) - this.toneLp)));
      output[n] = this.toneLp;
    }
    this.sustainGain = sgmV;   // the interpolated values back (Interp written out, #2744)
  }
}

class SyntheticBassDrum {
  a = new Float64Array(8);
  constructor(random) { this.random = random; this.clickFilter = new Svf(); }
  init() {
    this.phase = 0; this.phaseNoise = 0; this.f0State = 0; this.fm = 0; this.fmLp = 0; this.bodyEnvLp = 0; this.bodyEnv = 0;
    this.bodyEnvPulseWidth = 0; this.fmPulseWidth = 0; this.toneLp = 0; this.sustainGain = 0; this.clickLp = 0; this.clickHp = 0;
    this.transientEnv = this.transientEnv ?? 0; this.transientEnvLp = this.transientEnvLp ?? 0;
    this.clickFilter.init(); (this.clickFilter.io[0] = f(5000 / 48000), this.clickFilter.io[1] = 2, this.clickFilter.setFQCore(FAST));
    this.noiseLp = 0; this.noiseHp = 0; this.clickIn = 0; this.clickOut = 0; this.noiseOut = 0;
  }
  click(input) { this.clickIn = input; this.clickCore(); return this.clickOut; }
  noise() { this.noiseCore(); return this.noiseOut; }
  // click of this.clickIn into this.clickOut, noise into this.noiseOut; slope written out (#2744: no number into or out of a call)
  clickCore() {
    const e = f(this.clickIn - this.clickLp);
    this.clickLp = f(this.clickLp + f((e > 0 ? 0.5 : f(0.1)) * e));
    this.clickHp = f(this.clickHp + f(f(0.04) * f(this.clickLp - this.clickHp)));
    const c = this.clickFilter;
    c.io[0] = f(this.clickLp - this.clickHp); c.processCore(LP);
    this.clickOut = c.io[0];
  }
  noiseCore() {
    const s = (this.random.nextFloat(), this.random.float);
    this.noiseLp = f(this.noiseLp + f(f(0.05) * f(s - this.noiseLp)));
    this.noiseHp = f(this.noiseHp + f(f(0.005) * f(this.noiseLp - this.noiseHp)));
    this.noiseOut = f(this.noiseLp - this.noiseHp);
  }
  render(sustain, trigger, accent, f0, tone, decay, dirtiness, fmEnvelopeAmount, fmEnvelopeDecay, output) { const a = this.a; a[0] = accent; a[1] = f0;
  a[2] = tone; a[3] = decay; a[4] = dirtiness; a[5] = fmEnvelopeAmount; a[6] = fmEnvelopeDecay; this.renderA(sustain, trigger, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sustain, trigger, output) {
    let accent = this.a[0], f0 = this.a[1], tone = this.a[2], decay = this.a[3], dirtiness = this.a[4], fmEnvelopeAmount = this.a[5], fmEnvelopeDecay = this.a[6];
    const size = output.length;
    decay = f(decay * decay);
    fmEnvelopeDecay = f(fmEnvelopeDecay * fmEnvelopeDecay);
    let f0mV = this.f0State, f0mI = f(f(f0 - f0mV) / size);
    dirtiness = f(dirtiness * Math.max(f(1 - f(8 * f0)), 0));
    const fmDecay = f(1 - f(1 / f(f(f(0.008) * f(1 + f(fmEnvelopeDecay * 4))) * 48000)));
    const bodyEnvDecay = f(1 - f(f(1 / f(f(0.02) * 48000)) * (STM[0] = f(-decay * 60), semitonesToRatioCore(), STM[0])));
    const transientEnvDecay = f(1 - f(1 / f(f(0.005) * 48000)));
    const toneF = Math.min(f(f(4 * f0) * (STM[0] = f(tone * 108), semitonesToRatioCore(), STM[0])), 1);
    const transientLevel = tone;
    if (trigger) {
      this.fm = 1;
      this.bodyEnv = this.transientEnv = f(f(0.3) + f(f(0.7) * accent));
      this.bodyEnvPulseWidth = ((f(48000 * f(0.001))) | 0);
      this.fmPulseWidth = ((f(48000 * f(0.0013))) | 0);
    }
    let sgmV = this.sustainGain, sgmI = f(f(f(accent * decay) - sgmV) / size);
    for (let n = 0; n < size; n++) {
      this.phaseNoise = f(this.phaseNoise + f(f(0.002) * f(f((this.random.nextFloat(), this.random.float) - 0.5) - this.phaseNoise)));
      let mix = 0;
      if (sustain) {
        this.phase = f(this.phase + (f0mV = f(f0mV + f0mI)));
        if (this.phase >= 1) this.phase = f(this.phase - 1);
        BD[0] = this.phase; BD[1] = this.phaseNoise; BD[2] = dirtiness; distortedSineBdCore();
        BD[1] = (sgmV = f(sgmV + sgmI)); transistorVcaCore();
        mix = f(mix - BD[0]);
      } else {
        if (this.fmPulseWidth !== 0) { --this.fmPulseWidth; this.phase = 0.25; }
        else {
          this.fm = f(this.fm * fmDecay);
          const fmAmount = f(1 + f(f(fmEnvelopeAmount * f(3.5)) * this.fmLp));
          this.phase = f(this.phase + Math.min(f((f0mV = f(f0mV + f0mI)) * fmAmount), 0.5));
          if (this.phase >= 1) this.phase = f(this.phase - 1);
        }
        if (this.bodyEnvPulseWidth !== 0) --this.bodyEnvPulseWidth;
        else { this.bodyEnv = f(this.bodyEnv * bodyEnvDecay); this.transientEnv = f(this.transientEnv * transientEnvDecay); }
        const k = f(0.1);
        this.bodyEnvLp = f(this.bodyEnvLp + f(k * f(this.bodyEnv - this.bodyEnvLp)));
        this.transientEnvLp = f(this.transientEnvLp + f(k * f(this.transientEnv - this.transientEnvLp)));
        this.fmLp = f(this.fmLp + f(k * f(this.fm - this.fmLp)));
        BD[0] = this.phase; BD[1] = this.phaseNoise; BD[2] = dirtiness; distortedSineBdCore();
        BD[1] = this.bodyEnvLp; transistorVcaCore();
        const body = BD[0];
        this.clickIn = this.bodyEnvPulseWidth !== 0 ? 0 : 1; this.clickCore(); this.noiseCore();
        const transient = f(this.clickOut + this.noiseOut);
        mix = f(mix - body);
        mix = f(mix - f(f(transient * this.transientEnvLp) * transientLevel));
      }
      this.toneLp = f(this.toneLp + f(toneF * f(mix - this.toneLp)));
      output[n] = this.toneLp;
    }
    this.f0State = f0mV; this.sustainGain = sgmV;   // the interpolated values back (Interp written out, #2744)
  }
}
// distortedSineBd(BD[0], BD[1], BD[2]) and transistorVca(BD[0], BD[1]), into BD[0] (#2744: no number into or out of a call)
const BD = new Float64Array(3);
function distortedSineBdCore() {
  const noise = BD[1], dirtiness = BD[2];
  let p = f(BD[0] + f(noise * dirtiness));
  p = f(p - ((p) | 0));
  const triangle = f(f((p < 0.5 ? p : f(1 - p)) * 4) - 1);
  const s = f(f(2 * triangle) / f(1 + Math.abs(triangle)));
  const clean = (STM[0] = f(p + 0.75), sineCore(), STM[0]);
  BD[0] = f(s + f(f(1 - dirtiness) * f(clean - s)));
}
function transistorVcaCore() {
  const gain = BD[1], s = f(f(BD[0] - f(0.6)) * gain);
  BD[0] = f(f(f(3 * s) / f(2 + Math.abs(s))) + f(gain * f(0.3)));
}
function distortedSineBd(p, noise, dirtiness) {
  p = f(p + f(noise * dirtiness));
  p = f(p - ((p) | 0));
  const triangle = f(f((p < 0.5 ? p : f(1 - p)) * 4) - 1);
  const s = f(f(2 * triangle) / f(1 + Math.abs(triangle)));
  const clean = (STM[0] = f(p + 0.75), sineCore(), STM[0]);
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
    const f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    const attackFmAmount = Math.min(f(p.harmonics * 4), 1);
    const selfFmAmount = Math.max(Math.min(f(f(p.harmonics * 4) - 1), 1), 0);
    const drive = f(Math.max(f(f(p.harmonics * 2) - 1), 0) * Math.max(f(1 - f(16 * f0)), 0));
    const sustain = isSustain(p), trigger = isTrigger(p);
    (this.analog.a[0] = p.accent, this.analog.a[1] = f0, this.analog.a[2] = p.timbre, this.analog.a[3] = p.morph, this.analog.a[4] = attackFmAmount,
      this.analog.a[5] = selfFmAmount, this.analog.renderA(sustain, trigger, output));
    (this.overdrive.a[0] = f(0.5 + f(0.5 * drive)), this.overdrive.processA(output));
    (this.synthetic.a[0] = p.accent, this.synthetic.a[1] = f0, this.synthetic.a[2] = p.timbre, this.synthetic.a[3] = p.morph,
      this.synthetic.a[4] = sustain ? p.harmonics : f(f(0.4) - f(f(0.25 * p.morph) * p.morph)), this.synthetic.a[5] = Math.min(f(p.harmonics * 2), 1),
      this.synthetic.a[6] = Math.max(f(f(p.harmonics * 2) - 1), 0), this.synthetic.renderA(sustain, trigger, aux));
    return enveloped;
  }
}

const SD_PULSE_DECAY = f(1 - f(1 / f(f(0.1e-3) * 48000))), SD_TRIGGER_PULSE = ((f(f(1.0e-3) * 48000)) | 0);
const SD_MODES = Float32Array.from([1.00, 2.00, 3.18, 4.16, 5.62]);
class AnalogSnareDrum {
  a = new Float64Array(8);
  constructor(random) {
    this.random = random; this.resonator = Array.from({ length: 5 }, () => new Svf()); this.noiseFilter = new Svf();
    this.oscillator = Array.from({ length: 5 }, () => new SineOscillator()); this.f = new Float32Array(5); this.gain = new Float32Array(5);
  }
  init() {
    this.pulseRemaining = 0; this.pulse = 0; this.pulseHeight = 0; this.pulseLp = 0; this.noiseEnvelope = 0; this.sustainGain = 0;
    for (let i = 0; i < 5; i++) { this.resonator[i].init(); this.oscillator[i].init(); }
    this.noiseFilter.init();
  }
  render(sustain, trigger, accent, f0, tone, decay, snappy, output) { const a = this.a; a[0] = accent; a[1] = f0; a[2] = tone; a[3] = decay; a[4] = snappy; this.renderA(sustain, trigger, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sustain, trigger, output) {
    let accent = this.a[0], f0 = this.a[1], tone = this.a[2], decay = this.a[3], snappy = this.a[4];
    const size = output.length, fq = this.f, gain = this.gain;
    const decayXt = f(decay * f(1 + f(decay * f(decay - 1))));
    const q = f(2000 * (STM[0] = f(decayXt * 84), semitonesToRatioCore(), STM[0]));
    const noiseDecay = f(1 - f(f(0.0017) * (STM[0] = f(-decay * f(50 + f(snappy * 10))), semitonesToRatioCore(), STM[0])));
    const exciterLeak = f(f(snappy * f(2 - snappy)) * f(0.1));
    snappy = (STM[0] = f(f(snappy * f(1.1)) - f(0.05)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    if (trigger) { this.pulseRemaining = SD_TRIGGER_PULSE; this.pulseHeight = f(3 + f(7 * accent)); this.noiseEnvelope = 2; }
    for (let i = 0; i < 5; i++) {
      fq[i] = Math.min(f(f0 * SD_MODES[i]), f(0.499));
      (this.resonator[i].io[0] = fq[i], this.resonator[i].io[1] = f(1 + f(fq[i] * (i === 0 ? q : f(q * 0.25)))), this.resonator[i].setFQCore(FAST));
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
    const fNoise = (STM[0] = f(f0 * 16), STM[0] < 0 ? 0 : STM[0] > f(0.499) ? f(0.499) : STM[0]);
    (this.noiseFilter.io[0] = fNoise, this.noiseFilter.io[1] = f(1 + f(fNoise * 1.5)), this.noiseFilter.setFQCore(FAST));
    let sgmV = this.sustainGain, sgmI = f(f(f(accent * decay) - sgmV) / size);
    for (let n = 0; n < size; n++) {
      let p;
      if (this.pulseRemaining !== 0) {
        --this.pulseRemaining;
        p = this.pulseRemaining !== 0 ? this.pulseHeight : f(this.pulseHeight - 1);
        this.pulse = p;
      } else { this.pulse = f(this.pulse * SD_PULSE_DECAY); p = this.pulse; }
      const sgv = (sgmV = f(sgmV + sgmI));
      this.pulseLp = f(this.pulseLp + f(0.75 * f(p - this.pulseLp)));
      let shell = 0;
      for (let i = 0; i < 5; i++) {
        const excitation = i === 0 ? f(f(p - this.pulseLp) + f(f(0.006) * p)) : f(f(0.026) * p);
        let mode;
        if (sustain) {   // oscillator.next, written out (#2744)
          const o = this.oscillator[i];
          o.phase = f(o.phase + (fq[i] >= 0.5 ? 0.5 : fq[i]));
          if (o.phase >= 1) o.phase = f(o.phase - 1);
          mode = f(f((STM[0] = o.phase, sineNoWrapCore(), STM[0]) * sgv) * 0.25);
        } else {
          const r = this.resonator[i];
          r.io[0] = excitation; r.processCore(BP);
          mode = f(r.io[0] + f(excitation * exciterLeak));
        }
        shell = f(shell + f(gain[i] * mode));
      }
      shell = (STM[0] = shell, STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0]))));
      let noise = f(f(2 * (this.random.nextFloat(), this.random.float)) - 1);
      if (noise < 0) noise = 0;
      this.noiseEnvelope = f(this.noiseEnvelope * noiseDecay);
      noise = f(noise * f(f((sustain ? sgv : this.noiseEnvelope) * snappy) * 2));
      noise = (this.noiseFilter.io[0] = noise, this.noiseFilter.processCore(BP), this.noiseFilter.io[0]);
      output[n] = f(noise + f(shell * f(1 - snappy)));
    }
    this.sustainGain = sgmV;   // the interpolated values back (Interp written out, #2744)
  }
}

const distortedSineSd = (p) => { const tri = f(f((p < 0.5 ? p : f(1 - p)) * 4) - f(1.3)); return f(f(2 * tri) / f(1 + Math.abs(tri))); };
class SyntheticSnareDrum {
  a = new Float64Array(8);
  constructor(random) { this.random = random; this.phase = new Float32Array(2); this.drumLp = new OnePoleFilter(); this.snareHp = new OnePoleFilter(); this.snareLp = new Svf(); }
  init() {
    this.phase.fill(0); this.drumAmplitude = 0; this.snareAmplitude = 0; this.fm = 0; this.holdCounter = 0; this.sustainGain = 0;
    this.drumLp.init(); this.snareHp.init(); this.snareLp.init();
  }
  render(sustain, trigger, accent, f0, fmAmount, decay, snappy, output) { const a = this.a; a[0] = accent; a[1] = f0; a[2] = fmAmount; a[3] = decay;
  a[4] = snappy; this.renderA(sustain, trigger, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sustain, trigger, output) {
    let accent = this.a[0], f0 = this.a[1], fmAmount = this.a[2], decay = this.a[3], snappy = this.a[4];
    const size = output.length, ph = this.phase;
    const decayXt = f(decay * f(1 + f(decay * f(decay - 1))));
    fmAmount = f(fmAmount * fmAmount);
    const drumDecay = f(1 - f(f(1 / f(f(0.015) * 48000)) * (STM[0] = f(f(f(-decayXt * 72) - f(fmAmount * 12)) + f(snappy * 7)), semitonesToRatioCore(), STM[0])));
    const snareDecay = f(1 - f(f(1 / f(f(0.01) * 48000)) * (STM[0] = f(f(-decay * 60) - f(snappy * 7)), semitonesToRatioCore(), STM[0])));
    const fmDecay = f(1 - f(1 / f(f(0.007) * 48000)));
    snappy = (STM[0] = f(f(snappy * f(1.1)) - f(0.05)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    const drumLevel = f(Math.sqrt(f(1 - snappy))), snareLevel = f(Math.sqrt(snappy));
    const snareFMin = Math.min(f(10 * f0), 0.5), snareFMax = Math.min(f(35 * f0), 0.5);
    (this.snareHp.io[0] = snareFMin, this.snareHp.setFCore(FAST));
    (this.snareLp.io[0] = snareFMax, this.snareLp.io[1] = f(0.5 + f(2 * snappy)), this.snareLp.setFQCore(FAST));
    (this.drumLp.io[0] = f(3 * f0), this.drumLp.setFCore(FAST));
    if (trigger) {
      this.snareAmplitude = this.drumAmplitude = f(f(0.3) + f(f(0.7) * accent));
      this.fm = 1; ph[0] = 0; ph[1] = 0;
      this.holdCounter = ((f(f(f(0.04) + f(decay * f(0.03))) * 48000)) | 0);
    }
    let sgmV = this.sustainGain, sgmI = f(f(f(accent * decay) - sgmV) / size);
    for (let n = 0; n < size; n++) {
      const remaining = size - 1 - n;
      if (sustain) { this.snareAmplitude = (sgmV = f(sgmV + sgmI)); this.drumAmplitude = this.snareAmplitude; this.fm = 0; }
      else {
        this.drumAmplitude = f(this.drumAmplitude * (this.drumAmplitude > f(0.03) || (remaining & 1) === 0 ? drumDecay : 1));
        if (this.holdCounter !== 0) --this.holdCounter;
        else this.snareAmplitude = f(this.snareAmplitude * snareDecay);
        this.fm = f(this.fm * fmDecay);
      }
      let resetNoise = 0;
      let rna = (STM[0] = f(f(0.125 - f0) * 8), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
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
      let tri = f(f((ph[0] < 0.5 ? ph[0] : f(1 - ph[0])) * 4) - f(1.3));   // distortedSineSd, written out (#2744)
      drum = f(drum + f(f(f(2 * tri) / f(1 + Math.abs(tri))) * f(0.6)));
      tri = f(f((ph[1] < 0.5 ? ph[1] : f(1 - ph[1])) * 4) - f(1.3));
      drum = f(drum + f(f(f(2 * tri) / f(1 + Math.abs(tri))) * 0.25));
      drum = f(drum * f(this.drumAmplitude * drumLevel));
      drum = (this.drumLp.io[0] = drum, this.drumLp.processCore(LP), this.drumLp.io[0]);
      const noise = (this.random.nextFloat(), this.random.float);
      let snare = (this.snareLp.io[0] = noise, this.snareLp.processCore(LP), this.snareLp.io[0]);
      snare = (this.snareHp.io[0] = snare, this.snareHp.processCore(HP), this.snareHp.io[0]);
      snare = f(f(f(snare + f(0.1)) * f(this.snareAmplitude + this.fm)) * snareLevel);
      output[n] = f(snare + drum);
    }
    this.sustainGain = sgmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class SnareDrumEngine extends Engine {
  init(random) { this.analog = new AnalogSnareDrum(random); this.analog.init(); this.synthetic = new SyntheticSnareDrum(random); this.synthetic.init(); }
  render(p, output, aux, enveloped) {
    const f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]), sustain = isSustain(p), trigger = isTrigger(p);
    (this.analog.a[0] = p.accent, this.analog.a[1] = f0, this.analog.a[2] = p.timbre, this.analog.a[3] = p.morph, this.analog.a[4] = p.harmonics, this.analog.renderA(sustain, trigger, output));
    (this.synthetic.a[0] = p.accent, this.synthetic.a[1] = f0, this.synthetic.a[2] = p.timbre, this.synthetic.a[3] = p.morph, this.synthetic.a[4] = p.harmonics,
      this.synthetic.renderA(sustain, trigger, aux));
    return enveloped;
  }
}

const SQUARE_RATIOS = Float32Array.from([1.0, 1.304, 1.466, 1.787, 1.932, 2.536]);
class SquareNoise {
  a = new Float64Array(8);
  constructor() { this.phase = new Uint32Array(6); this.increment = new Uint32Array(6); }
  init() { this.phase.fill(0); }
  render(f0, temp1, temp2, output) { const a = this.a; a[0] = f0; this.renderA(temp1, temp2, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(temp1, temp2, output) {
    let f0 = this.a[0];
    for (let i = 0; i < 6; i++) {
      let fr = f(f0 * SQUARE_RATIOS[i]);
      if (fr >= f(0.499)) fr = f(0.499);
      this.increment[i] = (STM[0] = f(fr * 4294967296), !(STM[0] > 0) ? 0 : STM[0] >= 4294967296 ? 4294967295 : Math.floor(STM[0]) >>> 0);
    }
    for (let n = 0; n < output.length; n++) {
      let noise = 0;
      for (let i = 0; i < 6; i++) { this.phase[i] += this.increment[i]; noise += this.phase[i] >>> 31; }
      output[n] = f(f(f(0.33) * noise) - 1);
    }
  }
}
class RingModNoise {
  a = new Float64Array(8);
  constructor() { this.oscillator = Array.from({ length: 6 }, () => new Oscillator()); }
  init() { for (const o of this.oscillator) o.init(); }
  render(f0, temp1, temp2, output) { const a = this.a; a[0] = f0; this.renderA(temp1, temp2, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(temp1, temp2, output) {
    let f0 = this.a[0];
    const ratio = f(f0 / f(f(0.01) + f0)), o = this.oscillator;   // the pairs written out, no closure and no number into a call (#2744)
    output.fill(0);
    o[0].a[0] = f(f(200 / 48000) * ratio); o[1].a[0] = f(f(7530 / 48000) * ratio); this.renderPairA(0, temp1, temp2, output);
    o[2].a[0] = f(f(510 / 48000) * ratio); o[3].a[0] = f(f(8075 / 48000) * ratio); this.renderPairA(2, temp1, temp2, output);
    o[4].a[0] = f(f(730 / 48000) * ratio); o[5].a[0] = f(f(10500 / 48000) * ratio); this.renderPairA(4, temp1, temp2, output);
  }
  // the pair with the two frequencies already in the a[0] of its oscillators (#2744)
  renderPairA(index, temp1, temp2, output) {
    const o = this.oscillator;
    o[index].a[1] = 0.5; o[index].renderA(SQUARE, temp1);
    o[index + 1].a[1] = 0.5; o[index + 1].renderA(SAW, temp2);
    for (let n = 0; n < output.length; n++) output[n] = f(output[n] + f(temp1[n] * temp2[n]));
  }
}
class HiHat {
  a = new Float64Array(8);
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
  render(sustain, trigger, accent, f0, tone, decay, noisiness, temp1, temp2, output) { const a = this.a; a[0] = accent; a[1] = f0; a[2] = tone; a[3] = decay;
  a[4] = noisiness; this.renderA(sustain, trigger, temp1, temp2, output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sustain, trigger, temp1, temp2, output) {
    let accent = this.a[0], f0 = this.a[1], tone = this.a[2], decay = this.a[3], noisiness = this.a[4];
    const size = output.length;
    const envelopeDecay = f(1 - f(f(0.003) * (STM[0] = f(-decay * 84), semitonesToRatioCore(), STM[0])));
    const cutDecay = f(1 - f(f(0.0025) * (STM[0] = f(-decay * 36), semitonesToRatioCore(), STM[0])));
    if (trigger) this.envelope = f(f(1.5 + f(0.5 * f(1 - decay))) * f(f(0.3) + f(f(0.7) * accent)));
    (this.metallic.a[0] = f(2 * f0), this.metallic.renderA(temp1, temp2, output));
    let cutoff = f(f(150 / 48000) * (STM[0] = f(tone * 72), semitonesToRatioCore(), STM[0]));
    cutoff = cutoff < 0 ? 0 : cutoff > f(16000 / 48000) ? f(16000 / 48000) : cutoff;
    (this.coloration.io[0] = cutoff, this.coloration.io[1] = this.resonance ? f(3 + f(3 * tone)) : 1, this.coloration.setFQCore(ACCURATE));
    this.coloration.processBuffer(BP, output, output);
    noisiness = f(noisiness * noisiness);
    const noiseF = (STM[0] = f(f0 * f(16 + f(16 * f(1 - noisiness)))), STM[0] < 0 ? 0 : STM[0] > 0.5 ? 0.5 : STM[0]);
    for (let i = 0; i < size; i++) {
      this.noiseClock = f(this.noiseClock + noiseF);
      if (this.noiseClock >= 1) { this.noiseClock = f(this.noiseClock - 1); this.noiseSample = f((this.random.nextFloat(), this.random.float) - 0.5); }
      output[i] = f(output[i] + f(noisiness * f(this.noiseSample - output[i])));
    }
    let sgmV = this.sustainGain, sgmI = f(f(f(accent * decay) - sgmV) / size);
    for (let i = 0; i < size; i++) {
      this.envelope = f(this.envelope * (this.envelope > 0.5 || !this.twoStage ? envelopeDecay : cutDecay));
      output[i] = this.vca(output[i], sustain ? (sgmV = f(sgmV + sgmI)) : this.envelope);
    }
    (this.hpf.io[0] = cutoff, this.hpf.io[1] = 0.5, this.hpf.setFQCore(ACCURATE));
    this.hpf.processBuffer(HP, output, output);
    this.sustainGain = sgmV;   // the interpolated values back (Interp written out, #2744)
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
    const size = output.length, f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]), sustain = isSustain(p), trigger = isTrigger(p);
    const t1 = (this.tempViews ??= new Views(this.temp)).at(0, size), t2 = (this.tempViews ??= new Views(this.temp)).at(size, 2 * size);
    (this.hiHat1.a[0] = p.accent, this.hiHat1.a[1] = f0, this.hiHat1.a[2] = p.timbre, this.hiHat1.a[3] = p.morph, this.hiHat1.a[4] = p.harmonics,
      this.hiHat1.renderA(sustain, trigger, t1, t2, output));
    (this.hiHat2.a[0] = p.accent, this.hiHat2.a[1] = f0, this.hiHat2.a[2] = p.timbre, this.hiHat2.a[3] = p.morph, this.hiHat2.a[4] = p.harmonics, this.hiHat2.renderA(sustain, trigger, t1, t2, aux));
    return enveloped;
  }
}
