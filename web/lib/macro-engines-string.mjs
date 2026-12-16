// Twin of src/Ample.Audio/Mutable/Plaits/StringEngine.cs (engine 19, Karplus-Strong strings; Plaits by Emilie Gillet, MIT; ported for the macro block).
import {
  f, trunc, constrain, interpolate, semitonesToRatio, Interp, Svf, DcBlocker, DelayLine, DIRTY, FAST, LP, onePole, crossfade, STM, semitonesToRatioCore,
    interpolateCore, Views} from './macro-stmlib.mjs';
import { noteToFrequency, dust, MAX_BLOCK_SIZE, noteToFrequencyCore } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';

const LINE = 1024;
export class KarplusString {
  a = new Float64Array(8);
  constructor(random) {
    this.random = random; this.line = new DelayLine(LINE); this.stretch = new DelayLine(LINE / 4); this.damping = new Svf(); this.dc = new DcBlocker();
    this.outSample = new Float32Array(2); this.one = new Float32Array(1); this.delay = 0; this.dispersionNoise = 0; this.curvedBridge = 0; this.srcPhase = 0;
  }
  init() { this.delay = 100; this.reset(); }
  reset() {
    this.line.reset(); this.stretch.reset(); this.damping.init(); this.dc.init(f(1 - f(20 / 48000)));
    this.dispersionNoise = 0; this.curvedBridge = 0; this.outSample.fill(0); this.srcPhase = 0;
  }
  process(f0, nonLinearity, brightness, damping, input, output) {
    const a = this.a;
    a[0] = f0; a[1] = nonLinearity; a[2] = brightness; a[3] = damping;
    this.processA(input, output);
  }
  // process with [f0, nonLinearity, brightness, damping] in this.a (#2744)
  processA(input, output) {
    const a = this.a, nonLinearity = a[1];
    if (nonLinearity <= 0) { a[1] = -nonLinearity; this.processInternalA(false, input, output); }
    else this.processInternalA(true, input, output);
  }
  processInternal(dispersion, f0, nl, brightness, damping, input, output) { const a = this.a; a[0] = f0; a[1] = nl; a[2] = brightness; a[3] = damping;
  this.processInternalA(dispersion, input, output); }
  // processInternal with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  processInternalA(dispersion, input, output) {
    let f0 = this.a[0], nl = this.a[1], brightness = this.a[2], damping = this.a[3];
    let d = f(1 / f0);   // constrain, written out (#2744)
    d = d < 4 ? 4 : d > LINE - 4 ? LINE - 4 : d;
    let srcRatio = f(d * f0);
    if (srcRatio >= f(0.9999)) { this.srcPhase = 1; srcRatio = 1; }
    let dampingCutoff = Math.min(f(f(12 + f(f(damping * damping) * 60)) + f(brightness * 24)), 84);
    let dampingF = Math.min(f(f0 * (STM[0] = dampingCutoff, semitonesToRatioCore(), STM[0])), f(0.499));
    if (damping >= f(0.95)) {
      const toInfinite = f(20 * f(damping - f(0.95)));
      brightness = f(brightness + f(toInfinite * f(1 - brightness)));
      dampingF = f(dampingF + f(toInfinite * f(f(0.4999) - dampingF)));
      dampingCutoff = f(dampingCutoff + f(toInfinite * f(128 - dampingCutoff)));
    }
    (this.damping.io[0] = dampingF, this.damping.io[1] = 0.5, this.damping.setFQCore(FAST));
    const compensation = (STM[0] = dampingCutoff, interpolateCore(tables().svfShift, 1, 0), STM[0]);
    let dmV = this.delay, dmI = f(f(f(d * compensation) - dmV) / output.length);
    const stretchPoint = f(f(f(nl * f(2 - nl)) * f(0.225)));
    const stretchCorrection = (STM[0] = f(f(160 / 48000) * d), STM[0] < 1 ? 1 : STM[0] > f(2.1) ? f(2.1) : STM[0]);
    const noiseSqrt = nl > 0.75 ? f(4 * f(nl - 0.75)) : 0;
    const noiseAmount = f(f(noiseSqrt * noiseSqrt) * f(0.1));
    const noiseFilter = f(f(0.06) + f(f(f(0.94) * brightness) * brightness));
    const bridgeCurving = f(f(nl * nl) * f(0.01));
    const apGain = f(f(f(-0.618) * nl) / f(f(0.15) + Math.abs(nl)));
    const line = this.line, stretch = this.stretch;   // the delay lines through their registers (#2744)
    for (let n = 0; n < output.length; n++) {
      this.srcPhase = f(this.srcPhase + srcRatio);
      if (this.srcPhase > 1) {
        this.srcPhase = f(this.srcPhase - 1);
        let dl = (dmV = f(dmV + dmI)), s;
        if (dispersion) {
          const noise = f((this.random.nextFloat(), this.random.float) - 0.5);
          this.dispersionNoise = f(this.dispersionNoise + f(noiseFilter * f(noise - this.dispersionNoise)));
          dl = f(dl * f(1 + f(this.dispersionNoise * noiseAmount)));
          const apDelay = f(dl * stretchPoint);
          const mainDelay = f(dl - f(f(apDelay * f(f(0.408) - f(stretchPoint * f(0.308)))) * stretchCorrection));
          if (apDelay >= 4 && mainDelay >= 4) {
            line.io[0] = mainDelay; line.readFCore();
            stretch.io[0] = line.io[0]; stretch.io[1] = apGain; stretch.allpassCore(apDelay | 0);
            s = stretch.io[0];
          } else { line.io[0] = dl; line.readHermiteCore(); s = line.io[0]; }
        } else {
          dl = f(dl * f(1 - f(this.curvedBridge * bridgeCurving)));
          line.io[0] = dl; line.readHermiteCore(); s = line.io[0];
          const value = f(Math.abs(s) - f(0.025));
          const sign = s > 0 ? 1 : -1.5;
          this.curvedBridge = f(f(Math.abs(value) + value) * sign);
        }
        s = f(s + input[n]);
        s = (STM[0] = s, STM[0] < -20 ? -20 : STM[0] > 20 ? 20 : STM[0]);
        this.one[0] = s;
        this.dc.process(this.one);
        s = (this.damping.io[0] = this.one[0], this.damping.processCore(LP), this.damping.io[0]);
        line.io[0] = s; line.writeCore();
        this.outSample[1] = this.outSample[0];
        this.outSample[0] = s;
      }
      const o = this.outSample;
      output[n] = f(output[n] + f(o[1] + f(f(o[0] - o[1]) * this.srcPhase)));   // crossfade, written out
    }
    this.delay = dmV;   // the interpolated values back (Interp written out, #2744)
  }
}

class StringVoice {
  a = new Float64Array(8);
  constructor(random) { this.random = random; this.excitationFilter = new Svf(); this.str = new KarplusString(random); this.remainingNoiseSamples = 0; }
  init() { this.excitationFilter.init(); this.str.init(); this.remainingNoiseSamples = 0; }
  reset() { this.str.reset(); }
  render(sustain, trigger, accent, f0, structure, brightness, damping, temp, output, aux) { const a = this.a; a[0] = accent; a[1] = f0; a[2] = structure;
  a[3] = brightness; a[4] = damping; this.renderA(sustain, trigger, temp, output, aux); }
  // render with its numbers in this.a (#2744: a number into a call that is not inlined is a box)
  renderA(sustain, trigger, temp, output, aux) {
    let accent = this.a[0], f0 = this.a[1], structure = this.a[2], brightness = this.a[3], damping = this.a[4];
    const size = output.length;
    const density = f(brightness * brightness);
    brightness = f(brightness + f(f(f(0.25 * accent) * f(1 - brightness))));
    damping = f(damping + f(f(f(0.25 * accent) * f(1 - damping))));
    if (trigger || sustain) {
      const fr = f(4 * f0);
      const cutoff = Math.min(f(fr * (STM[0] = f(f(f(brightness * f(2 - brightness)) - 0.5) * 72), semitonesToRatioCore(), STM[0])), f(0.499));
      const q = sustain ? 1 : 0.5;
      this.remainingNoiseSamples = ((f(1 / f0)) | 0);
      (this.excitationFilter.io[0] = cutoff, this.excitationFilter.io[1] = q, this.excitationFilter.setFQCore(DIRTY));
    }
    if (sustain) {
      const dustF = f(f(0.00005) + f(f(f(0.99995) * density) * density));
      const inv = f(1 / dustF), random = this.random;   // dust, written out
      for (let i = 0; i < size; i++) {
        random.nextFloat();
        const u = random.float;
        temp[i] = f(f((u < dustF ? f(u * inv) : 0) * f(8 - f(dustF * 6))) * accent);
      }
    } else if (this.remainingNoiseSamples !== 0) {
      const noiseSamples = Math.min(this.remainingNoiseSamples, size);
      this.remainingNoiseSamples -= noiseSamples;
      for (let i = 0; i < size; i++) temp[i] = i < noiseSamples ? f(f(2 * (this.random.nextFloat(), this.random.float)) - 1) : 0;
    } else temp.fill(0);
    this.excitationFilter.processBuffer(LP, temp, temp);
    for (let i = 0; i < size; i++) aux[i] = f(aux[i] + temp[i]);
    const nonLinearity = structure < f(0.24) ? f(f(structure - f(0.24)) * f(4.166)) : structure > f(0.26) ? f(f(structure - f(0.26)) * f(1.35135)) : 0;
    const sa = this.str.a;
    sa[0] = f0; sa[1] = nonLinearity; sa[2] = brightness; sa[3] = damping; this.str.processA(temp, output);
  }
}

export class StringEngine extends Engine {
  constructor() { super(); this.voices = []; this.f0 = new Float32Array(3); this.f0Delay = new DelayLine(16); this.temp = new Float32Array(MAX_BLOCK_SIZE); }
  init(random) {
    this.voices = [];
    for (let i = 0; i < 3; i++) { const v = new StringVoice(random); v.init(); this.voices.push(v); this.f0[i] = f(0.01); }
    this.activeString = 2;
    this.f0Delay.init();
  }
  reset() { this.f0Delay.reset(); for (const v of this.voices) v.reset(); }
  render(p, output, aux, enveloped) {
    if (p.trigger & T_RISING) {
      this.f0[this.activeString] = this.f0Delay.readI(14);
      this.activeString = (this.activeString + 1) % 3;
    }
    const fr = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    this.f0[this.activeString] = fr;
    this.f0Delay.io[0] = fr; this.f0Delay.writeCore();
    output.fill(0); aux.fill(0);
    const temp = (this.tempViews ??= new Views(this.temp)).at(0, output.length);
    for (let i = 0; i < 3; i++) {
      (this.voices[i].a[0] = p.accent, this.voices[i].a[1] = this.f0[i], this.voices[i].a[2] = p.harmonics, this.voices[i].a[3] = f(p.timbre * p.timbre),
        this.voices[i].a[4] = p.morph,
        this.voices[i].renderA((p.trigger & T_UNPATCHED) !== 0 && i === this.activeString, (p.trigger & T_RISING) !== 0 && i === this.activeString, temp,
        output, aux));
    }
    return enveloped;
  }
}
