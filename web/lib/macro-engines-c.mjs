// Twin of the Plaits engines 16 (SwarmEngine.cs), 17 and 18 (NoiseEngines.cs) (Plaits by Emilie Gillet, MIT; ported for the macro block).
import {
  f, trunc, constrain, semitonesToRatio, sqrtF, Interp, Svf, ACCURATE, DIRTY, BP, LP, onePole, thisBlepSample, nextBlepSample, STM, semitonesToRatioCore, tanApproxCore,
  Views} from './macro-stmlib.mjs';
import { noteToFrequency, sine, FastSineOscillator, MAX_FREQUENCY as IMPORTED_MAX_FREQUENCY, MAX_BLOCK_SIZE, noteToFrequencyCore, sineCore } from './macro-oscillators.mjs';
import { Diffuser } from './macro-fx.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';
// imported numbers kept as constants of this module: an imported binding is read from its cell in hot code, and a double read that way can be
// a box (#2744)
const MAX_FREQUENCY = IMPORTED_MAX_FREQUENCY;

export class AdditiveSawOscillator {
  a = new Float64Array(8);
  init() { this.phase = 0; this.nextSample = 0; this.frequency = f(0.01); this.gain = 0; }
  render(fr, level, output) { const a = this.a; a[0] = fr; a[1] = level; this.renderA(output); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(output) {
    let fr = this.a[0], level = this.a[1];
    const size = output.length;
    if (fr >= MAX_FREQUENCY) fr = MAX_FREQUENCY;
    let fmV = this.frequency, fmI = f(f(fr - fmV) / size), gV = this.gain, gI = f(f(level - gV) / size);
    let next = this.nextSample, p = this.phase;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fq = (fmV = f(fmV + fmI));
      p = f(p + fq);
      if (p >= 1) { p = f(p - 1); const t = f(p / fq); ts = f(ts - (STM[0] = t, f(f(0.5 * STM[0]) * STM[0]))); next = f(next - (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0]))); }
      next = f(next + p);
      output[n] = f(output[n] + f(f(f(2 * ts) - 1) * (gV = f(gV + gI))));
    }
    this.phase = p; this.nextSample = next;
    this.frequency = fmV; this.gain = gV;   // the interpolated values back (Interp written out, #2744)
  }
}

class SwarmVoice {
  a = new Float64Array(8);
  constructor(random) { this.random = random; this.saw = new AdditiveSawOscillator(); this.sine = new FastSineOscillator(); }
  init(rank) {
    this.rateIn = 0; this.sizeRatioIn = 0;
    this.rank = rank; this.from = 0; this.interval = 1; this.phase = 1; this.fm = 0; this.amplitude = 0.5; this.previousSizeRatio = 0; this.filterCoefficient = 0;
    this.saw.init(); this.sine.init();
  }
  render(f0, density, burstMode, startBurst, spread, sizeRatio, sawOut, sineOut) { const a = this.a; a[0] = f0; a[1] = density; a[2] = spread; a[3] = sizeRatio;
  this.renderA(burstMode, startBurst, sawOut, sineOut); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(burstMode, startBurst, sawOut, sineOut) {
    let f0 = this.a[0], density = this.a[1], spread = this.a[2], sizeRatio = this.a[3];
    this.rateIn = density; this.stepIn(burstMode, startBurst);   // no number into or out of the calls (#2744)
    this.sizeRatioIn = sizeRatio; this.amplitudeIn();
    const amp = f(this.amplitude * 0.125);
    const expoAmount = sizeRatio < 1 ? f(f(2 * f(this.from + f(this.interval * this.phase))) - 1) : this.from;
    f0 = f(f0 * (STM[0] = f(f(f(48 * expoAmount) * spread) * this.rank), semitonesToRatioCore(), STM[0]));
    const linearAmount = f(f(f(this.rank * f(this.rank + f(0.01))) * spread) * 0.25);
    f0 = f(f0 * f(1 + linearAmount));
    this.saw.a[0] = f0; this.saw.a[1] = amp; this.saw.renderA(sawOut);
    (this.sine.a[0] = f0, this.sine.a[1] = amp, this.sine.renderInternalA(1, sineOut, null));
  }
  step(rate, burstMode, startBurst) { this.rateIn = rate; this.stepIn(burstMode, startBurst); }
  amplitudeOf(sizeRatio) { this.sizeRatioIn = sizeRatio; this.amplitudeIn(); return this.amplitude; }
  stepIn(burstMode, startBurst) {
    const rate = this.rateIn;
    let randomize = false;
    if (startBurst) { this.phase = 0.5; this.fm = 16; randomize = true; }
    else {
      this.phase = f(this.phase + f(rate * this.fm));
      if (this.phase >= 1) { this.phase = f(this.phase - ((this.phase) | 0)); randomize = true; }
    }
    if (randomize) {
      this.from = f(this.from + this.interval);
      this.interval = f((this.random.nextFloat(), this.random.float) - this.from);
      if (burstMode) this.fm = f(this.fm * f(f(0.8) + f(f(0.2) * (this.random.nextFloat(), this.random.float))));
      else this.fm = f(0.5 + f(1.5 * (this.random.nextFloat(), this.random.float)));
    }
  }
  amplitudeIn() {
    const sizeRatio = this.sizeRatioIn;
    let target = 1;
    if (sizeRatio >= 1) {
      const p = (STM[0] = f(f(this.phase - 0.5) * sizeRatio), STM[0] < -1 ? -1 : STM[0] > 1 ? 1 : STM[0]);
      const e = (STM[0] = f(f(0.5 * p) + 1.25), sineCore(), STM[0]);
      target = f(0.5 * f(e + 1));
    }
    if ((sizeRatio >= 1) !== (this.previousSizeRatio >= 1)) this.filterCoefficient = 0.5;
    this.filterCoefficient = f(this.filterCoefficient * f(0.95));
    this.previousSizeRatio = sizeRatio;
    this.amplitude = f(this.amplitude + f(f(0.5 - this.filterCoefficient) * f(target - this.amplitude)));   // onePole
  }
}

export class SwarmEngine extends Engine {
  constructor() { super(); this.voices = []; }
  init(random) { this.voices = Array.from({ length: 8 }, () => new SwarmVoice(random)); }
  reset() { for (let i = 0; i < 8; i++) this.voices[i].init(f(f(i - 3) / 3)); }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    const density = f(f((STM[0] = f(p.timbre * 120), noteToFrequencyCore(), STM[0]) * f(0.025)) * size);
    const spread = f(f(p.harmonics * p.harmonics) * p.harmonics);
    let sizeRatio = f(0.25 * (STM[0] = f(f(1 - p.morph) * 84), semitonesToRatioCore(), STM[0]));
    const burstMode = (p.trigger & T_UNPATCHED) === 0, startBurst = (p.trigger & T_RISING) !== 0;
    output.fill(0); aux.fill(0);
    for (let i = 0; i < 8; i++) {
      (this.voices[i].a[0] = f0, this.voices[i].a[1] = density, this.voices[i].a[2] = spread, this.voices[i].a[3] = sizeRatio, this.voices[i].renderA(burstMode, startBurst, output, aux));
      sizeRatio = f(sizeRatio * f(0.97));
    }
    return enveloped;
  }
}

export class ClockedNoise {
  constructor(random) { this.random = random; }
  init() { this.phase = 0; this.sample = 0; this.nextSample = 0; this.frequency = f(0.001); this.frIn = 0; }
  render(sync, fr, output) { this.frIn = fr; this.run(sync, output); }
  // render with the frequency in this.frIn (#2744)
  run(sync, output) {
    const size = output.length;
    const fr = (STM[0] = this.frIn, STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    let fmV = this.frequency, fmI = f(f(fr - fmV) / size);
    let next = this.nextSample, s = this.sample;
    if (sync) this.phase = 1;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fq = (fmV = f(fmV + fmI));
      const raw = f(f((this.random.nextFloat(), this.random.float) * 2) - 1);
      const rawAmount = (STM[0] = f(4 * f(fq - 0.25)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
      this.phase = f(this.phase + fq);
      if (this.phase >= 1) {
        this.phase = f(this.phase - 1);
        const t = f(this.phase / fq), d = f(raw - s);
        ts = f(ts + f(d * (STM[0] = t, f(f(0.5 * STM[0]) * STM[0])))); next = f(next + f(d * (STM[0] = f(1 - (t)), f(f(-0.5 * STM[0]) * STM[0]))));
        s = raw;
      }
      next = f(next + s);
      output[n] = f(ts + f(rawAmount * f(raw - ts)));
    }
    this.nextSample = next; this.sample = s;
    this.frequency = fmV;   // the interpolated values back (Interp written out, #2744)
  }
}

export class NoiseEngine extends Engine {
  constructor() {
    super();
    this.clocked = []; this.lpHp = new Svf(); this.bp = [new Svf(), new Svf()]; this.temp = new Float32Array(MAX_BLOCK_SIZE);
    this.one = new Float32Array(1); this.oneOut = new Float32Array(1);
  }
  init(random) {
    this.clocked = [new ClockedNoise(random), new ClockedNoise(random)];
    this.clocked[0].init(); this.clocked[1].init(); this.lpHp.init(); this.bp[0].init(); this.bp[1].init();
    this.previousF0 = 0; this.previousF1 = 0; this.previousQ = 0; this.previousMode = 0;
  }
  render(p, output, aux, enveloped) {
    const size = output.length;
    const f0Target = (STM[0] = p.note, noteToFrequencyCore(), STM[0]), f1Target = (STM[0] = f(f(p.note + f(p.harmonics * 48)) - 24), noteToFrequencyCore(), STM[0]);
    const lowest = (p.trigger & T_UNPATCHED) !== 0 ? 0 : -24;
    const clockF = (STM[0] = f(f(p.timbre * f(128 - lowest)) + lowest), noteToFrequencyCore(), STM[0]);
    const qTarget = f(0.5 * (STM[0] = f(p.morph * 120), semitonesToRatioCore(), STM[0]));
    const sync = (p.trigger & T_RISING) !== 0;
    const temp = (this.tempViews ??= new Views(this.temp)).at(0, size);
    this.clocked[0].frIn = clockF; this.clocked[0].run(sync, aux);
    this.clocked[1].frIn = f(f(clockF * f1Target) / f0Target); this.clocked[1].run(sync, temp);
    let f0mV = this.previousF0, f0mI = f(f(f0Target - f0mV) / size), f1mV = this.previousF1, f1mI = f(f(f1Target - f1mV) / size);
    let qmV = this.previousQ, qmI = f(f(qTarget - qmV) / size), mmV = this.previousMode, mmI = f(f(p.harmonics - mmV) / size);
    for (let i = 0; i < size; i++) {
      const f0 = (f0mV = f(f0mV + f0mI)), f1 = (f1mV = f(f1mV + f1mI)), q = (qmV = f(qmV + qmI));
      const gain = f(1 / f(Math.sqrt(f(f(f(0.5 + q) * 40) * f0))));
      (this.lpHp.io[0] = f0, this.lpHp.io[1] = q, this.lpHp.setFQCore(ACCURATE));
      (this.bp[0].io[0] = f0, this.bp[0].io[1] = q, this.bp[0].setFQCore(ACCURATE));
      (this.bp[1].io[0] = f1, this.bp[1].io[1] = q, this.bp[1].setFQCore(ACCURATE));
      const in1 = f(aux[i] * gain), in2 = f(temp[i] * gain);
      {   // lpHp.processMultimodeLpToHp of one sample, written out (#2744: no number into a call that is not inlined)
        const mode = (mmV = f(mmV + mmI)), sv = this.lpHp;
        const hpGain = Math.min(f(f(-mode * 2) + 1), 0);
        const bpGain = f(1 - f(2 * Math.abs(f(mode - 0.5))));
        const lpGain = Math.max(f(1 - f(mode * 2)), 0);
        sv.io[0] = in1; sv.processCore(LP);
        output[i] = f(f(f(hpGain * sv.hp) + f(bpGain * sv.bp)) + f(lpGain * sv.lp));
      }
      aux[i] = f((this.bp[0].io[0] = in1, this.bp[0].processCore(BP), this.bp[0].io[0]) + (this.bp[1].io[0] = in2, this.bp[1].processCore(BP), this.bp[1].io[0]));
    }
    this.previousF0 = f0mV; this.previousF1 = f1mV; this.previousQ = qmV; this.previousMode = mmV;   // the interpolated values back (Interp written out, #2744)
    return enveloped;
  }
}

class Particle {
  a = new Float64Array(8);
  constructor(random) { this.random = random; this.filter = new Svf(); this.preGain = 0; }
  init() { this.preGain = 0; this.filter.init(); }
  render(sync, density, gain, frequency, spread, q, output, aux) { const a = this.a; a[0] = density; a[1] = gain; a[2] = frequency; a[3] = spread; a[4] = q; this.renderA(sync, output, aux); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sync, output, aux) {
    let density = this.a[0], gain = this.a[1], frequency = this.a[2], spread = this.a[3], q = this.a[4];
    let u = (this.random.nextFloat(), this.random.float);
    if (sync) u = density;
    let canRandomize = true;
    for (let n = 0; n < output.length; n++) {
      let s = 0;
      if (u <= density) {
        s = f(u * gain);
        if (canRandomize) {
          const v = f(f(2 * (this.random.nextFloat(), this.random.float)) - 1);
          const fr = Math.min(f((STM[0] = f(spread * v), semitonesToRatioCore(), STM[0]) * frequency), 0.25);
          this.preGain = f(0.5 / f(Math.sqrt(f(f(q * fr) * f(Math.sqrt(density))))));
          // setFQCore(DIRTY) of the filter written out: this branch runs a few hundred times a second, too seldom for V8 to inline the call or
          // to compile setFQCore soon, and until it did, the call ran unoptimized and boxed its numbers for some 20 seconds (#2744); the same steps
          const filter = this.filter;
          STM[0] = fr; tanApproxCore(DIRTY);
          const g = STM[0];
          filter.io[0] = fr; filter.io[1] = q; filter.g = g; filter.r = f(1 / filter.io[1]); filter.h = f(1 / f(f(1 + f(filter.r * g)) + f(g * g)));
          canRandomize = false;
        }
      }
      aux[n] = f(aux[n] + s);
      output[n] = f(output[n] + (this.filter.io[0] = f(this.preGain * s), this.filter.processCore(BP), this.filter.io[0]));
      u = (this.random.nextFloat(), this.random.float);
    }
  }
}

export class ParticleEngine extends Engine {
  constructor() { super(); this.particles = []; this.diffuser = new Diffuser(); this.postFilter = new Svf(); }
  init(random) {
    this.particles = Array.from({ length: 6 }, () => { const p = new Particle(random); p.init(); return p; });
    this.diffuser.init(); this.postFilter.init();
  }
  reset() { this.diffuser.reset(); }
  render(p, output, aux, enveloped) {
    const f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    const densitySqrt = (STM[0] = f(60 + f(f(p.timbre * p.timbre) * 72)), noteToFrequencyCore(), STM[0]);
    const density = f(f(densitySqrt * densitySqrt) * f(1 / 6));
    const gain = f(1 / density);
    const qSqrt = (STM[0] = p.morph >= 0.5 ? f(f(p.morph - 0.5) * 120) : 0, semitonesToRatioCore(), STM[0]);
    const q = f(0.5 + f(qSqrt * qSqrt));
    const spread = f(f(48 * p.harmonics) * p.harmonics);
    const rawSqrt = f(2 * Math.abs(f(p.morph - 0.5)));
    const raw = f(rawSqrt * rawSqrt);
    const diffusion = p.morph < 0.5 ? raw : 0;
    const sync = (p.trigger & T_RISING) !== 0;
    output.fill(0); aux.fill(0);
    for (let i = 0; i < 6; i++) (this.particles[i].a[0] = density, this.particles[i].a[1] = gain, this.particles[i].a[2] = f0, this.particles[i].a[3] = spread,
      this.particles[i].a[4] = q, this.particles[i].renderA(sync, output, aux));
    (this.postFilter.io[0] = Math.min(f0, f(0.49)), this.postFilter.io[1] = 0.5, this.postFilter.setFQCore(DIRTY));
    this.postFilter.processBuffer(LP, output, output);
    this.diffuser.amountIn = f(f(f(0.8) * diffusion) * diffusion); this.diffuser.rtIn = f(f(0.5 * diffusion) + 0.25); this.diffuser.run(output);
    return enveloped;
  }
}
