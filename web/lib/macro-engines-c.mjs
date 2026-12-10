// Twin of the Plaits engines 16 (SwarmEngine.cs), 17 and 18 (NoiseEngines.cs) (Plaits by Emilie Gillet, MIT; ported for the macro block).
import {
  f, trunc, constrain, semitonesToRatio, sqrtF, Interp, Svf, ACCURATE, DIRTY, BP, LP, onePole, thisBlepSample, nextBlepSample,
} from './macro-stmlib.mjs';
import { noteToFrequency, sine, FastSineOscillator, MAX_FREQUENCY, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
import { Diffuser } from './macro-fx.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';

export class AdditiveSawOscillator {
  init() { this.phase = 0; this.nextSample = 0; this.frequency = f(0.01); this.gain = 0; }
  render(fr, level, output) {
    const size = output.length;
    if (fr >= MAX_FREQUENCY) fr = MAX_FREQUENCY;
    const fm = new Interp(this, 'frequency', fr, size), g = new Interp(this, 'gain', level, size);
    let next = this.nextSample, p = this.phase;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fq = fm.next();
      p = f(p + fq);
      if (p >= 1) { p = f(p - 1); const t = f(p / fq); ts = f(ts - thisBlepSample(t)); next = f(next - nextBlepSample(t)); }
      next = f(next + p);
      output[n] = f(output[n] + f(f(f(2 * ts) - 1) * g.next()));
    }
    this.phase = p; this.nextSample = next;
  }
}

class SwarmVoice {
  constructor(random) { this.random = random; this.saw = new AdditiveSawOscillator(); this.sine = new FastSineOscillator(); }
  init(rank) {
    this.rank = rank; this.from = 0; this.interval = 1; this.phase = 1; this.fm = 0; this.amplitude = 0.5; this.previousSizeRatio = 0; this.filterCoefficient = 0;
    this.saw.init(); this.sine.init();
  }
  render(f0, density, burstMode, startBurst, spread, sizeRatio, sawOut, sineOut) {
    this.step(density, burstMode, startBurst);
    const amp = f(this.amplitudeOf(sizeRatio) * 0.125);
    const expoAmount = sizeRatio < 1 ? f(f(2 * f(this.from + f(this.interval * this.phase))) - 1) : this.from;
    f0 = f(f0 * semitonesToRatio(f(f(f(48 * expoAmount) * spread) * this.rank)));
    const linearAmount = f(f(f(this.rank * f(this.rank + f(0.01))) * spread) * 0.25);
    f0 = f(f0 * f(1 + linearAmount));
    this.saw.render(f0, amp, sawOut);
    this.sine.renderAdd(f0, amp, sineOut);
  }
  step(rate, burstMode, startBurst) {
    let randomize = false;
    if (startBurst) { this.phase = 0.5; this.fm = 16; randomize = true; }
    else {
      this.phase = f(this.phase + f(rate * this.fm));
      if (this.phase >= 1) { this.phase = f(this.phase - trunc(this.phase)); randomize = true; }
    }
    if (randomize) {
      this.from = f(this.from + this.interval);
      this.interval = f(this.random.getFloat() - this.from);
      if (burstMode) this.fm = f(this.fm * f(f(0.8) + f(f(0.2) * this.random.getFloat())));
      else this.fm = f(0.5 + f(1.5 * this.random.getFloat()));
    }
  }
  amplitudeOf(sizeRatio) {
    let target = 1;
    if (sizeRatio >= 1) {
      const p = constrain(f(f(this.phase - 0.5) * sizeRatio), -1, 1);
      const e = sine(f(f(0.5 * p) + 1.25));
      target = f(0.5 * f(e + 1));
    }
    if ((sizeRatio >= 1) !== (this.previousSizeRatio >= 1)) this.filterCoefficient = 0.5;
    this.filterCoefficient = f(this.filterCoefficient * f(0.95));
    this.previousSizeRatio = sizeRatio;
    this.amplitude = onePole(this.amplitude, target, f(0.5 - this.filterCoefficient));
    return this.amplitude;
  }
}

export class SwarmEngine extends Engine {
  constructor() { super(); this.voices = []; }
  init(random) { this.voices = Array.from({ length: 8 }, () => new SwarmVoice(random)); }
  reset() { for (let i = 0; i < 8; i++) this.voices[i].init(f(f(i - 3) / 3)); }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = noteToFrequency(p.note);
    const density = f(f(noteToFrequency(f(p.timbre * 120)) * f(0.025)) * size);
    const spread = f(f(p.harmonics * p.harmonics) * p.harmonics);
    let sizeRatio = f(0.25 * semitonesToRatio(f(f(1 - p.morph) * 84)));
    const burstMode = (p.trigger & T_UNPATCHED) === 0, startBurst = (p.trigger & T_RISING) !== 0;
    output.fill(0); aux.fill(0);
    for (let i = 0; i < 8; i++) {
      this.voices[i].render(f0, density, burstMode, startBurst, spread, sizeRatio, output, aux);
      sizeRatio = f(sizeRatio * f(0.97));
    }
    return enveloped;
  }
}

export class ClockedNoise {
  constructor(random) { this.random = random; }
  init() { this.phase = 0; this.sample = 0; this.nextSample = 0; this.frequency = f(0.001); }
  render(sync, fr, output) {
    const size = output.length;
    fr = constrain(fr, 0, 1);
    const fm = new Interp(this, 'frequency', fr, size);
    let next = this.nextSample, s = this.sample;
    if (sync) this.phase = 1;
    for (let n = 0; n < size; n++) {
      let ts = next;
      next = 0;
      const fq = fm.next();
      const raw = f(f(this.random.getFloat() * 2) - 1);
      const rawAmount = constrain(f(4 * f(fq - 0.25)), 0, 1);
      this.phase = f(this.phase + fq);
      if (this.phase >= 1) {
        this.phase = f(this.phase - 1);
        const t = f(this.phase / fq), d = f(raw - s);
        ts = f(ts + f(d * thisBlepSample(t))); next = f(next + f(d * nextBlepSample(t)));
        s = raw;
      }
      next = f(next + s);
      output[n] = f(ts + f(rawAmount * f(raw - ts)));
    }
    this.nextSample = next; this.sample = s;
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
    const f0Target = noteToFrequency(p.note), f1Target = noteToFrequency(f(f(p.note + f(p.harmonics * 48)) - 24));
    const lowest = (p.trigger & T_UNPATCHED) !== 0 ? 0 : -24;
    const clockF = noteToFrequency(f(f(p.timbre * f(128 - lowest)) + lowest));
    const qTarget = f(0.5 * semitonesToRatio(f(p.morph * 120)));
    const sync = (p.trigger & T_RISING) !== 0;
    const temp = this.temp.subarray(0, size);
    this.clocked[0].render(sync, clockF, aux);
    this.clocked[1].render(sync, f(f(clockF * f1Target) / f0Target), temp);
    const f0m = new Interp(this, 'previousF0', f0Target, size), f1m = new Interp(this, 'previousF1', f1Target, size);
    const qm = new Interp(this, 'previousQ', qTarget, size), mm = new Interp(this, 'previousMode', p.harmonics, size);
    for (let i = 0; i < size; i++) {
      const f0 = f0m.next(), f1 = f1m.next(), q = qm.next();
      const gain = f(1 / sqrtF(f(f(f(0.5 + q) * 40) * f0)));
      this.lpHp.setFQ(ACCURATE, f0, q);
      this.bp[0].setFQ(ACCURATE, f0, q);
      this.bp[1].setFQ(ACCURATE, f1, q);
      const in1 = f(aux[i] * gain), in2 = f(temp[i] * gain);
      this.one[0] = in1;
      this.lpHp.processMultimodeLpToHp(this.one, this.oneOut, mm.next(), 1);
      output[i] = this.oneOut[0];
      aux[i] = f(this.bp[0].process(BP, in1) + this.bp[1].process(BP, in2));
    }
    return enveloped;
  }
}

class Particle {
  constructor(random) { this.random = random; this.filter = new Svf(); this.preGain = 0; }
  init() { this.preGain = 0; this.filter.init(); }
  render(sync, density, gain, frequency, spread, q, output, aux) {
    let u = this.random.getFloat();
    if (sync) u = density;
    let canRandomize = true;
    for (let n = 0; n < output.length; n++) {
      let s = 0;
      if (u <= density) {
        s = f(u * gain);
        if (canRandomize) {
          const v = f(f(2 * this.random.getFloat()) - 1);
          const fr = Math.min(f(semitonesToRatio(f(spread * v)) * frequency), 0.25);
          this.preGain = f(0.5 / sqrtF(f(f(q * fr) * sqrtF(density))));
          this.filter.setFQ(DIRTY, fr, q);
          canRandomize = false;
        }
      }
      aux[n] = f(aux[n] + s);
      output[n] = f(output[n] + this.filter.process(BP, f(this.preGain * s)));
      u = this.random.getFloat();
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
    const f0 = noteToFrequency(p.note);
    const densitySqrt = noteToFrequency(f(60 + f(f(p.timbre * p.timbre) * 72)));
    const density = f(f(densitySqrt * densitySqrt) * f(1 / 6));
    const gain = f(1 / density);
    const qSqrt = semitonesToRatio(p.morph >= 0.5 ? f(f(p.morph - 0.5) * 120) : 0);
    const q = f(0.5 + f(qSqrt * qSqrt));
    const spread = f(f(48 * p.harmonics) * p.harmonics);
    const rawSqrt = f(2 * Math.abs(f(p.morph - 0.5)));
    const raw = f(rawSqrt * rawSqrt);
    const diffusion = p.morph < 0.5 ? raw : 0;
    const sync = (p.trigger & T_RISING) !== 0;
    output.fill(0); aux.fill(0);
    for (let i = 0; i < 6; i++) this.particles[i].render(sync, density, gain, f0, spread, q, output, aux);
    this.postFilter.setFQ(DIRTY, Math.min(f0, f(0.49)), 0.5);
    this.postFilter.processBuffer(LP, output, output);
    this.diffuser.process(f(f(f(0.8) * diffusion) * diffusion), f(f(0.5 * diffusion) + 0.25), output);
    return enveloped;
  }
}
