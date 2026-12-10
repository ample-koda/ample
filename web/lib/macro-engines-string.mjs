// Twin of src/Ample.Audio/Mutable/Plaits/StringEngine.cs (engine 19, Karplus-Strong strings; Plaits by Emilie Gillet, MIT; ported for the macro block).
import {
  f, trunc, constrain, interpolate, semitonesToRatio, Interp, Svf, DcBlocker, DelayLine, DIRTY, FAST, LP, onePole, crossfade,
} from './macro-stmlib.mjs';
import { noteToFrequency, dust, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { Engine } from './macro-engines-a.mjs';
import { T_RISING, T_UNPATCHED } from './macro-trigger.mjs';

const LINE = 1024;
export class KarplusString {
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
    if (nonLinearity <= 0) this.processInternal(false, f0, -nonLinearity, brightness, damping, input, output);
    else this.processInternal(true, f0, nonLinearity, brightness, damping, input, output);
  }
  processInternal(dispersion, f0, nl, brightness, damping, input, output) {
    const d = constrain(f(1 / f0), 4, LINE - 4);
    let srcRatio = f(d * f0);
    if (srcRatio >= f(0.9999)) { this.srcPhase = 1; srcRatio = 1; }
    let dampingCutoff = Math.min(f(f(12 + f(f(damping * damping) * 60)) + f(brightness * 24)), 84);
    let dampingF = Math.min(f(f0 * semitonesToRatio(dampingCutoff)), f(0.499));
    if (damping >= f(0.95)) {
      const toInfinite = f(20 * f(damping - f(0.95)));
      brightness = f(brightness + f(toInfinite * f(1 - brightness)));
      dampingF = f(dampingF + f(toInfinite * f(f(0.4999) - dampingF)));
      dampingCutoff = f(dampingCutoff + f(toInfinite * f(128 - dampingCutoff)));
    }
    this.damping.setFQ(FAST, dampingF, 0.5);
    const compensation = interpolate(tables().svfShift, dampingCutoff, 1);
    const dm = new Interp(this, 'delay', f(d * compensation), output.length);
    const stretchPoint = f(f(f(nl * f(2 - nl)) * f(0.225)));
    const stretchCorrection = constrain(f(f(160 / 48000) * d), 1, f(2.1));
    const noiseSqrt = nl > 0.75 ? f(4 * f(nl - 0.75)) : 0;
    const noiseAmount = f(f(noiseSqrt * noiseSqrt) * f(0.1));
    const noiseFilter = f(f(0.06) + f(f(f(0.94) * brightness) * brightness));
    const bridgeCurving = f(f(nl * nl) * f(0.01));
    const apGain = f(f(f(-0.618) * nl) / f(f(0.15) + Math.abs(nl)));
    for (let n = 0; n < output.length; n++) {
      this.srcPhase = f(this.srcPhase + srcRatio);
      if (this.srcPhase > 1) {
        this.srcPhase = f(this.srcPhase - 1);
        let dl = dm.next(), s;
        if (dispersion) {
          const noise = f(this.random.getFloat() - 0.5);
          this.dispersionNoise = onePole(this.dispersionNoise, noise, noiseFilter);
          dl = f(dl * f(1 + f(this.dispersionNoise * noiseAmount)));
          const apDelay = f(dl * stretchPoint);
          const mainDelay = f(dl - f(f(apDelay * f(f(0.408) - f(stretchPoint * f(0.308)))) * stretchCorrection));
          if (apDelay >= 4 && mainDelay >= 4) {
            s = this.line.readF(mainDelay);
            s = this.stretch.allpass(s, trunc(apDelay), apGain);
          } else s = this.line.readHermite(dl);
        } else {
          dl = f(dl * f(1 - f(this.curvedBridge * bridgeCurving)));
          s = this.line.readHermite(dl);
          const value = f(Math.abs(s) - f(0.025));
          const sign = s > 0 ? 1 : -1.5;
          this.curvedBridge = f(f(Math.abs(value) + value) * sign);
        }
        s = f(s + input[n]);
        s = constrain(s, -20, 20);
        this.one[0] = s;
        this.dc.process(this.one);
        s = this.damping.process(LP, this.one[0]);
        this.line.write(s);
        this.outSample[1] = this.outSample[0];
        this.outSample[0] = s;
      }
      output[n] = f(output[n] + crossfade(this.outSample[1], this.outSample[0], this.srcPhase));
    }
  }
}

class StringVoice {
  constructor(random) { this.random = random; this.excitationFilter = new Svf(); this.str = new KarplusString(random); this.remainingNoiseSamples = 0; }
  init() { this.excitationFilter.init(); this.str.init(); this.remainingNoiseSamples = 0; }
  reset() { this.str.reset(); }
  render(sustain, trigger, accent, f0, structure, brightness, damping, temp, output, aux) {
    const size = output.length;
    const density = f(brightness * brightness);
    brightness = f(brightness + f(f(f(0.25 * accent) * f(1 - brightness))));
    damping = f(damping + f(f(f(0.25 * accent) * f(1 - damping))));
    if (trigger || sustain) {
      const fr = f(4 * f0);
      const cutoff = Math.min(f(fr * semitonesToRatio(f(f(f(brightness * f(2 - brightness)) - 0.5) * 72))), f(0.499));
      const q = sustain ? 1 : 0.5;
      this.remainingNoiseSamples = trunc(f(1 / f0));
      this.excitationFilter.setFQ(DIRTY, cutoff, q);
    }
    if (sustain) {
      const dustF = f(f(0.00005) + f(f(f(0.99995) * density) * density));
      for (let i = 0; i < size; i++) temp[i] = f(f(dust(this.random, dustF) * f(8 - f(dustF * 6))) * accent);
    } else if (this.remainingNoiseSamples !== 0) {
      const noiseSamples = Math.min(this.remainingNoiseSamples, size);
      this.remainingNoiseSamples -= noiseSamples;
      for (let i = 0; i < size; i++) temp[i] = i < noiseSamples ? f(f(2 * this.random.getFloat()) - 1) : 0;
    } else temp.fill(0);
    this.excitationFilter.processBuffer(LP, temp, temp);
    for (let i = 0; i < size; i++) aux[i] = f(aux[i] + temp[i]);
    const nonLinearity = structure < f(0.24) ? f(f(structure - f(0.24)) * f(4.166)) : structure > f(0.26) ? f(f(structure - f(0.26)) * f(1.35135)) : 0;
    this.str.process(f0, nonLinearity, brightness, damping, temp, output);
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
    const fr = noteToFrequency(p.note);
    this.f0[this.activeString] = fr;
    this.f0Delay.write(fr);
    output.fill(0); aux.fill(0);
    const temp = this.temp.subarray(0, output.length);
    for (let i = 0; i < 3; i++) {
      this.voices[i].render((p.trigger & T_UNPATCHED) !== 0 && i === this.activeString, (p.trigger & T_RISING) !== 0 && i === this.activeString,
        p.accent, this.f0[i], p.harmonics, f(p.timbre * p.timbre), p.morph, temp, output, aux);
    }
    return enveloped;
  }
}
