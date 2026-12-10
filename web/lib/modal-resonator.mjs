// Twin of src/Ample.Audio/Mutable/Elements/ElementsResonator.cs and ElementsString.cs (Elements by Emilie Gillet, MIT): the modal resonator and
// the string of the modal block. Float32 steps as the C# code, so the same bits.
import { f, Svf, DelayLine, DcBlocker, CosineOscillator, interpolate, crossfade, semitonesToRatio, LP, BP, BPN, FAST, ACCURATE } from './macro-stmlib.mjs';
import * as T from './modal-tables.mjs';
import { toInt, clampF } from './modal-exciter.mjs';

const MAX_MODES = 64, MAX_BOWED_MODES = 8, MAX_DELAY_LINE_SIZE = 1024;

function bowTable(x, velocity) {
  x = f(f(f(0.13) * velocity) - x);
  let bow = f(x * 6);
  bow = f(Math.abs(bow) + 0.75);   // a double sum in the C# code, then (float)
  bow = f(bow * bow);
  bow = f(bow * bow);
  bow = f(0.25 / bow);
  if (bow < f(0.0025)) bow = f(0.0025);
  if (bow > f(0.245)) bow = f(0.245);
  return f(x * bow);
}

export class Resonator {
  constructor() {
    this.f = Array.from({ length: MAX_MODES }, () => new Svf());
    this.fBow = Array.from({ length: MAX_BOWED_MODES }, () => new Svf());
    this.dBow = Array.from({ length: MAX_BOWED_MODES }, () => new DelayLine(MAX_DELAY_LINE_SIZE));
    this.amplitudes = new CosineOscillator();
    this.auxAmplitudes = new CosineOscillator();
    this.frequency = 0; this.geometry = 0; this.brightness = 0; this.position = 0; this.previousPosition = 0; this.damping = 0;
    this.modulationFrequency = 0; this.modulationOffset = 0; this.lfoPhase = 0; this.bowSignal = 0; this.resolution = 0; this.clockDivider = 0;
  }
  init() {
    for (const s of this.f) s.init();
    for (let i = 0; i < MAX_BOWED_MODES; i++) { this.fBow[i].init(); this.dBow[i].init(); }
    this.frequency = f(220 / 32000); this.geometry = 0.25; this.brightness = 0.5; this.damping = f(0.3); this.position = f(0.999);
    this.previousPosition = 0;
    this.setResolution(MAX_MODES);
    this.bowSignal = 0; this.lfoPhase = 0; this.clockDivider = 0;
  }
  setResolution(value) { this.resolution = Math.min(value, MAX_MODES); }
  computeFilters() {
    ++this.clockDivider;
    let stiffness = interpolate(T.stiffness, this.geometry, 256);
    let harmonic = this.frequency, stretchFactor = 1;
    let q = f(500 * interpolate(T.fourDecades, f(this.damping * f(0.8)), 256));
    let brightnessAttenuation = f(1 - this.geometry);
    brightnessAttenuation = f(brightnessAttenuation * brightnessAttenuation);
    brightnessAttenuation = f(brightnessAttenuation * brightnessAttenuation);
    brightnessAttenuation = f(brightnessAttenuation * brightnessAttenuation);
    const b = f(this.brightness * f(1 - f(f(0.2) * brightnessAttenuation)));
    let qLoss = f(f(f(b * f(2 - b)) * f(0.85)) + f(0.15));
    const qLossDampingRate = f(f(this.geometry * f(2 - this.geometry)) * f(0.1));
    let modes = 0;
    const count = Math.min(MAX_MODES, this.resolution);
    for (let i = 0; i < count; i++) {
      const update = i <= 24 || (i & 1) === (this.clockDivider & 1);
      let partialFrequency = f(harmonic * stretchFactor);
      if (partialFrequency >= f(0.49)) partialFrequency = f(0.49);
      else modes = i + 1;
      if (update) {
        this.f[i].setFQ(FAST, partialFrequency, f(1 + f(partialFrequency * q)));
        if (i < MAX_BOWED_MODES) {
          let period = toInt(f(1 / partialFrequency));
          while (period >= MAX_DELAY_LINE_SIZE) period >>= 1;
          this.dBow[i].setDelay(period);
          this.fBow[i].setGQ(this.f[i].g, f(1 + f(partialFrequency * 1500)));
        }
      }
      stretchFactor = f(stretchFactor + stiffness);
      stiffness = f(stiffness * (stiffness < 0 ? f(0.93) : f(0.98)));
      qLoss = f(qLoss + f(qLossDampingRate * f(1 - qLoss)));
      harmonic = f(harmonic + this.frequency);
      q = f(q * qLoss);
    }
    return modes;
  }
  process(bowStrength, input, center, sides) {
    const modes = this.computeFilters();
    const banded = Math.min(MAX_BOWED_MODES, modes);
    const positionIncrement = f(f(this.position - this.previousPosition) / input.length);
    for (let n = 0; n < input.length; n++) {
      this.lfoPhase = f(this.lfoPhase + this.modulationFrequency);
      if (this.lfoPhase >= 1) this.lfoPhase = f(this.lfoPhase - 1);
      this.previousPosition = f(this.previousPosition + positionIncrement);
      const lfo = this.lfoPhase > 0.5 ? f(1 - this.lfoPhase) : this.lfoPhase;
      this.amplitudes.initApproximate(this.previousPosition);
      this.auxAmplitudes.initApproximate(f(this.modulationOffset + lfo));
      let x = f(input[n] * 0.125);
      let sumCenter = 0, sumSide = 0;
      this.amplitudes.start();
      this.auxAmplitudes.start();
      // Svf.process(BP) and the two CosineOscillator.next inlined, the same float steps: a call per mode returned a boxed number
      // (about 2 million a second per voice), which made the live twin allocate and collect all the time
      const amp = this.amplitudes, aux = this.auxAmplitudes, filters = this.f;
      let a0 = amp.y0, a1 = amp.y1, b0 = aux.y0, b1 = aux.y1;
      const aIir = amp.iir, bIir = aux.iir;
      for (let i = 0; i < modes; i++) {
        const sv = filters[i], g = sv.g, s1 = sv.s1, s2 = sv.s2;
        const hp = f(f(f(f(x - f(sv.r * s1)) - f(g * s1)) - s2) * sv.h);
        const s = f(f(g * hp) + s1);
        sv.s1 = f(f(g * hp) + s);
        const lp = f(f(g * s) + s2);
        sv.s2 = f(f(g * s) + lp);
        const ta = a0; a0 = f(f(aIir * a0) - a1); a1 = ta;
        const tb = b0; b0 = f(f(bIir * b0) - b1); b1 = tb;
        sumCenter = f(sumCenter + f(s * f(ta + 0.5)));
        sumSide = f(sumSide + f(s * f(tb + 0.5)));
      }
      amp.y0 = a0; amp.y1 = a1; aux.y0 = b0; aux.y1 = b1;
      sides[n] = f(sumSide - sumCenter);
      let bow = 0;
      x = f(x + this.bowSignal);
      this.amplitudes.start();
      for (let i = 0; i < banded; i++) {
        let s = f(f(0.99) * this.dBow[i].read());
        bow = f(bow + s);
        s = this.fBow[i].process(BPN, f(x + s));
        this.dBow[i].write(s);
        sumCenter = f(sumCenter + f(f(s * this.amplitudes.next()) * 8));
      }
      this.bowSignal = bowTable(bow, bowStrength[n]);
      center[n] = sumCenter;
    }
  }
}

class DampingFilter {
  constructor() { this.init(); }
  init() { this.x = 0; this.xx = 0; this.brightness = 0; this.brightnessIncrement = 0; this.damping = 0; this.dampingIncrement = 0; }
  configure(newDamping, newBrightness, size) {
    if (size === 0) {
      this.damping = newDamping; this.brightness = newBrightness; this.dampingIncrement = 0; this.brightnessIncrement = 0;
    } else {
      const step = f(1 / size);
      this.dampingIncrement = f(f(newDamping - this.damping) * step);
      this.brightnessIncrement = f(f(newBrightness - this.brightness) * step);
    }
  }
  process(input) {
    const h0 = f(f(1 + this.brightness) * 0.5), h1 = f(f(1 - this.brightness) * 0.25);
    const y = f(this.damping * f(f(h0 * this.x) + f(h1 * f(input + this.xx))));
    this.xx = this.x; this.x = input;
    this.brightness = f(this.brightness + this.brightnessIncrement);
    this.damping = f(this.damping + this.dampingIncrement);
    return y;
  }
}

const STRING_SIZE = 2048;
export class KarplusString {
  constructor(random) {
    this.random = random;
    this.line = new DelayLine(STRING_SIZE); this.stretch = new DelayLine(STRING_SIZE / 2);
    this.fir = new DampingFilter(); this.iir = new Svf(); this.dcBlocker = new DcBlocker();
    this.one = new Float32Array(1);
  }
  init(withDispersion) {
    this.enableDispersion = withDispersion;
    this.line.init(); this.stretch.init(); this.fir.init(); this.iir.init();
    this.frequency = f(220 / 32000);
    this.setDispersion(0.25);
    this.brightness = 0.5; this.damping = f(0.3); this.position = f(0.8);
    this.delay = f(1 / this.frequency);
    this.clampedPosition = 0; this.previousDispersion = 0; this.dispersionNoise = 0; this.curvedBridge = 0; this.previousDampingCompensation = 0;
    this.srcPhase = 0; this.outSample0 = this.outSample1 = 0; this.auxSample0 = this.auxSample1 = 0;
    this.dcBlocker.init(f(1 - f(20 / 32000)));
  }
  setDispersion(v) {
    this.dispersion = v < f(0.24) ? f(f(v - f(0.24)) * f(4.166)) : (v > f(0.26) ? f(f(v - f(0.26)) * f(1.35135)) : 0);
  }
  process(input, output, aux) {
    const size = input.length;
    let newDelay = f(1 / this.frequency);
    newDelay = clampF(newDelay, 4, STRING_SIZE - 4);
    let srcRatio = f(newDelay * this.frequency);
    if (srcRatio >= f(0.9999)) { this.srcPhase = 1; srcRatio = 1; }
    const newClampedPosition = f(0.5 - f(f(0.98) * Math.abs(f(this.position - 0.5))));
    let delayValue = this.delay;
    const delayIncrement = f(f(newDelay - this.delay) / size);
    let positionValue = this.clampedPosition;
    const positionIncrement = f(f(newClampedPosition - this.clampedPosition) / size);
    let dispersionValue = this.previousDispersion;
    const dispersionIncrement = f(f(this.dispersion - this.previousDispersion) / size);
    const damping = this.damping, brightness = this.brightness;
    const lfDamping = f(damping * f(2 - damping));
    const rt60 = f(f(f(0.07) * semitonesToRatio(f(lfDamping * 96))) * 32000);
    const rt60Base2To12 = Math.max(f(f(f(-120 * newDelay) / srcRatio) / rt60), -127);
    let dampingCoefficient = semitonesToRatio(rt60Base2To12);
    let b = f(brightness * brightness);
    const noiseFilter = semitonesToRatio(f(f(brightness - 1) * 48));
    let dampingCutoff = Math.min(f(f(24 + f(f(damping * damping) * 48)) + f(f(brightness * brightness) * 24)), 84);
    let dampingF = Math.min(f(this.frequency * semitonesToRatio(dampingCutoff)), f(0.499));
    if (damping >= f(0.95)) {
      const toInfinite = f(20 * f(damping - f(0.95)));
      dampingCoefficient = f(dampingCoefficient + f(toInfinite * f(1 - dampingCoefficient)));
      b = f(b + f(toInfinite * f(1 - b)));
      dampingF = f(dampingF + f(toInfinite * f(f(0.4999) - dampingF)));
      dampingCutoff = f(dampingCutoff + f(toInfinite * f(128 - dampingCutoff)));
    }
    this.fir.configure(dampingCoefficient, b, size);
    this.iir.setFQ(ACCURATE, dampingF, 0.5);
    const compensationTarget = f(1 - interpolate(T.svfShift, dampingCutoff, 1));
    let compensationValue = this.previousDampingCompensation;
    const compensationIncrement = f(f(compensationTarget - this.previousDampingCompensation) / size);
    const one = this.one;
    for (let n = 0; n < size; n++) {
      this.srcPhase = f(this.srcPhase + srcRatio);
      if (this.srcPhase > 1) {
        this.srcPhase = f(this.srcPhase - 1);
        delayValue = f(delayValue + delayIncrement);
        positionValue = f(positionValue + positionIncrement);
        let d = delayValue;
        const combDelay = f(d * positionValue);
        compensationValue = f(compensationValue + compensationIncrement);
        d = f(d * compensationValue);
        d = f(d - 1);
        let s;
        if (this.enableDispersion) {
          let noise = f(f(2 * this.random.getFloat()) - 1);
          noise = f(noise * f(1 / f(f(0.2) + noiseFilter)));
          this.dispersionNoise = f(this.dispersionNoise + f(noiseFilter * f(noise - this.dispersionNoise)));
          dispersionValue = f(dispersionValue + dispersionIncrement);
          const disp = dispersionValue;
          const stretchPoint = disp <= 0 ? 0 : f(f(disp * f(2 - disp)) * f(0.475));
          let noiseAmount = disp > 0.75 ? f(4 * f(disp - 0.75)) : 0;
          let bridgeCurving = disp < 0 ? -disp : 0;
          noiseAmount = f(f(noiseAmount * noiseAmount) * f(0.025));
          const acBlockingAmount = bridgeCurving;
          bridgeCurving = f(f(bridgeCurving * bridgeCurving) * f(0.01));
          const apGain = f(f(f(-0.618) * disp) / f(f(0.15) + Math.abs(disp)));
          let delayFm = 1;
          delayFm = f(delayFm + f(this.dispersionNoise * noiseAmount));
          delayFm = f(delayFm - f(this.curvedBridge * bridgeCurving));
          d = f(d * delayFm);
          const apDelay = f(d * stretchPoint), mainDelay = f(d - apDelay);
          if (apDelay >= 4 && mainDelay >= 4) {
            s = this.line.readHermite(mainDelay);
            s = this.stretch.allpass(s, toInt(apDelay), apGain);
          } else {
            s = this.line.readHermite(d);
          }
          one[0] = s;
          this.dcBlocker.process(one);
          s = f(s + f(acBlockingAmount * f(one[0] - s)));
          const value = f(Math.abs(s) - f(0.025));
          const sign = s > 0 ? 1 : -1.5;
          this.curvedBridge = f(f(Math.abs(value) + value) * sign);
        } else {
          s = this.line.readHermite(d);
        }
        s = f(s + input[n]);
        s = this.fir.process(s);
        s = this.iir.process(LP, s);
        this.line.write(s);
        this.outSample1 = this.outSample0; this.auxSample1 = this.auxSample0;
        this.outSample0 = s;
        this.auxSample0 = this.line.readF(combDelay);
      }
      output[n] = f(output[n] + crossfade(this.outSample1, this.outSample0, this.srcPhase));
      aux[n] = f(aux[n] + crossfade(this.auxSample1, this.auxSample0, this.srcPhase));
    }
    this.delay = delayValue;
    this.clampedPosition = positionValue;
    this.previousDispersion = dispersionValue;
    this.previousDampingCompensation = compensationValue;
  }
}
