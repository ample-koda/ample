// Twin of src/Ample.Audio/Mutable/Elements/ElementsResonator.cs and ElementsString.cs (Elements by Emilie Gillet, MIT): the modal resonator and
// the string of the modal block. Float32 steps as the C# code, so the same bits.
import { f, PI_F, FAST_A, FAST_B, STM, semitonesToRatioCore, tanApproxCore, Svf, DelayLine, DcBlocker, CosineOscillator, interpolate, crossfade, semitonesToRatio, LP, BP, BPN, ACCURATE } from './macro-stmlib.mjs';
import * as T from './modal-tables.mjs';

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

// CosineOscillator.initApproximate of a frequency, here so the caller's number goes in no box (#2744)
// initApproximate with the frequency in APPROXIMATE[0]: no number into the call (#2744: a number passed to a call that V8 does not inline is
// a box, about two a sample)
const APPROXIMATE = new Float64Array(1);
function approximate(o) {
  let sign = 16, frequency = APPROXIMATE[0];
  frequency = f(frequency - 0.25);
  if (frequency < 0) frequency = -frequency;
  else if (frequency > 0.5) frequency = f(frequency - 0.5);
  else sign = -16;
  o.iir = f(f(sign * frequency) * f(1 - f(2 * frequency)));
  o.initialAmplitude = f(o.iir * 0.25);
}

export class Resonator {
  constructor(steady = false) {
    this.steady = steady; this.loopGain = new Float32Array(MAX_BOWED_MODES);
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
  // the filters of the modes, once a block. tanApprox, setFQ, setGQ and interpolate written out (#2744): a call that is not inlined takes and gives its
  // numbers in boxes, 64 modes a block; the same float steps
  computeFilters() {
    ++this.clockDivider;
    let index = f(this.geometry * 256), integral = (index | 0), fractional = f(index - integral);
    let stiffness = f(T.stiffness[integral] + f(f(T.stiffness[integral + 1] - T.stiffness[integral]) * fractional));
    let harmonic = this.frequency, stretchFactor = 1;
    index = f(f(this.damping * f(0.8)) * 256); integral = (index | 0); fractional = f(index - integral);
    let q = f(500 * f(T.fourDecades[integral] + f(f(T.fourDecades[integral + 1] - T.fourDecades[integral]) * fractional)));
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
        const sv = this.f[i], f2 = f(partialFrequency * partialFrequency);
        const g = f(partialFrequency * f(PI_F + f(f2 * f(FAST_A + f(FAST_B * f2)))));   // tanApprox(FAST, partialFrequency)
        sv.g = g; sv.r = f(1 / f(1 + f(partialFrequency * q))); sv.h = f(1 / f(f(1 + f(sv.r * g)) + f(g * g)));
        if (i < MAX_BOWED_MODES) {
          const reciprocal = f(1 / partialFrequency);
          let period = reciprocal !== reciprocal ? 0 : reciprocal >= 2147483647 ? 2147483647 : reciprocal <= -2147483648 ? -2147483648 : Math.trunc(reciprocal);
          while (period >= MAX_DELAY_LINE_SIZE) period >>= 1;
          this.dBow[i].setDelay(period);
          this.loopGain[i] = this.steady && period < 9 ? 0.75 : 0.99;   // BowLoop: a short whole delay could give the loop a gain above 1
          const bowed = this.fBow[i];   // setGQ(g, 1 + partialFrequency * 1500)
          bowed.g = g; bowed.r = f(1 / f(1 + f(partialFrequency * 1500))); bowed.h = f(1 / f(f(1 + f(bowed.r * g)) + f(g * g)));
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
      APPROXIMATE[0] = this.previousPosition; approximate(this.amplitudes);   // initApproximate, written so no number is passed (#2744)
      APPROXIMATE[0] = f(this.modulationOffset + lfo); approximate(this.auxAmplitudes);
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
      // the bowed modes: DelayLine read and write, Svf.process(BPN) and CosineOscillator.next written out (#2744), the same float steps
      a0 = amp.initialAmplitude; a1 = 0.5;   // amplitudes.start(): y1 = initialAmplitude, y0 = 0.5
      for (let i = 0; i < banded; i++) {
        const line = this.dBow[i], sv = this.fBow[i], g = sv.g;
        let s = f(this.loopGain[i] * line.line[(line.writePtr + line.delay) % line.maxDelay]);
        bow = f(bow + s);
        const input = f(x + s), s1 = sv.s1, s2 = sv.s2;
        const hp = f(f(f(f(input - f(sv.r * s1)) - f(g * s1)) - s2) * sv.h);
        const bp = f(f(g * hp) + s1);
        sv.s1 = f(f(g * hp) + bp);
        const lp = f(f(g * bp) + s2);
        sv.s2 = f(f(g * bp) + lp);
        sv.hp = hp; sv.bp = bp; sv.lp = lp;
        s = f(bp * sv.r);
        line.line[line.writePtr] = s; line.writePtr = (line.writePtr - 1 + line.maxDelay) % line.maxDelay;
        const ta = a1; a1 = f(f(aIir * a1) - a0); a0 = ta;
        sumCenter = f(sumCenter + f(f(s * f(ta + 0.5)) * 8));
      }
      amp.y1 = a0; amp.y0 = a1;
      // bowTable(bow, bowStrength[n])
      let bx = f(f(f(0.13) * bowStrength[n]) - bow), bt = f(bx * 6);
      bt = f(Math.abs(bt) + 0.75); bt = f(bt * bt); bt = f(bt * bt); bt = f(0.25 / bt);
      if (bt < f(0.0025)) bt = f(0.0025);
      if (bt > f(0.245)) bt = f(0.245);
      this.bowSignal = f(bx * bt);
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
// the places of the string's numbers in its state
const S_DELAY = 0, S_CLAMPED_POSITION = 1, S_PREVIOUS_DISPERSION = 2, S_DISPERSION_NOISE = 3, S_CURVED_BRIDGE = 4, S_PREVIOUS_DAMPING_COMPENSATION = 5;
const S_SRC_PHASE = 6, S_OUT_SAMPLE0 = 7, S_OUT_SAMPLE1 = 8, S_AUX_SAMPLE0 = 9, S_AUX_SAMPLE1 = 10;
export class KarplusString {
  constructor(random) {
    this.random = random;
    this.line = new DelayLine(STRING_SIZE); this.stretch = new DelayLine(STRING_SIZE / 2);
    this.fir = new DampingFilter(); this.iir = new Svf(); this.dcBlocker = new DcBlocker();
    // the numbers that run from block to block, in locals over a block and here between blocks (#2744)
    this.state = new Float64Array(11);
  }
  init(withDispersion) {
    this.enableDispersion = withDispersion;
    this.line.init(); this.stretch.init(); this.fir.init(); this.iir.init();
    this.frequency = f(220 / 32000);
    this.setDispersion(0.25);
    this.brightness = 0.5; this.damping = f(0.3); this.position = f(0.8);
    this.state.fill(0);
    this.state[S_DELAY] = f(1 / this.frequency);
    this.dcBlocker.init(f(1 - f(20 / 32000)));
  }
  setDispersion(v) {
    this.dispersion = v < f(0.24) ? f(f(v - f(0.24)) * f(4.166)) : (v > f(0.26) ? f(f(v - f(0.26)) * f(1.35135)) : 0);
  }
  // the steps of the string over a block. semitonesToRatio, tanApprox and the DelayLine, DampingFilter, Svf, DcBlocker and random steps written out
  // (#2744): a number into or out of a call that is not inlined is a box, about a dozen a sample for each of five strings; the same float steps
  process(input, output, aux) {
    const size = input.length;
    let newDelay = f(1 / this.frequency);
    newDelay = newDelay < 4 ? 4 : newDelay > STRING_SIZE - 4 ? STRING_SIZE - 4 : newDelay;
    let srcRatio = f(newDelay * this.frequency);
    const st = this.state;
    let srcPhase = st[S_SRC_PHASE], dispersionNoise = st[S_DISPERSION_NOISE], curvedBridge = st[S_CURVED_BRIDGE];
    let outSample0 = st[S_OUT_SAMPLE0], outSample1 = st[S_OUT_SAMPLE1], auxSample0 = st[S_AUX_SAMPLE0], auxSample1 = st[S_AUX_SAMPLE1];
    if (srcRatio >= f(0.9999)) { srcPhase = 1; srcRatio = 1; }
    const newClampedPosition = f(0.5 - f(f(0.98) * Math.abs(f(this.position - 0.5))));
    let delayValue = st[S_DELAY];
    const delayIncrement = f(f(newDelay - delayValue) / size);
    let positionValue = st[S_CLAMPED_POSITION];
    const positionIncrement = f(f(newClampedPosition - positionValue) / size);
    let dispersionValue = st[S_PREVIOUS_DISPERSION];
    const dispersionIncrement = f(f(this.dispersion - dispersionValue) / size);
    const damping = this.damping, brightness = this.brightness;
    const lfDamping = f(damping * f(2 - damping));
    STM[0] = f(lfDamping * 96); semitonesToRatioCore();
    const rt60 = f(f(f(0.07) * STM[0]) * 32000);
    const rt60Base2To12 = Math.max(f(f(f(-120 * newDelay) / srcRatio) / rt60), -127);
    STM[0] = rt60Base2To12; semitonesToRatioCore();
    let dampingCoefficient = STM[0];
    let b = f(brightness * brightness);
    STM[0] = f(f(brightness - 1) * 48); semitonesToRatioCore();
    const noiseFilter = STM[0];
    let dampingCutoff = Math.min(f(f(24 + f(f(damping * damping) * 48)) + f(f(brightness * brightness) * 24)), 84);
    STM[0] = dampingCutoff; semitonesToRatioCore();
    let dampingF = Math.min(f(this.frequency * STM[0]), f(0.499));
    if (damping >= f(0.95)) {
      const toInfinite = f(20 * f(damping - f(0.95)));
      dampingCoefficient = f(dampingCoefficient + f(toInfinite * f(1 - dampingCoefficient)));
      b = f(b + f(toInfinite * f(1 - b)));
      dampingF = f(dampingF + f(toInfinite * f(f(0.4999) - dampingF)));
      dampingCutoff = f(dampingCutoff + f(toInfinite * f(128 - dampingCutoff)));
    }
    const fir = this.fir;   // fir.configure(dampingCoefficient, b, size)
    if (size === 0) {
      fir.damping = dampingCoefficient; fir.brightness = b; fir.dampingIncrement = 0; fir.brightnessIncrement = 0;
    } else {
      const step = f(1 / size);
      fir.dampingIncrement = f(f(dampingCoefficient - fir.damping) * step);
      fir.brightnessIncrement = f(f(b - fir.brightness) * step);
    }
    const iir = this.iir;   // iir.setFQ(ACCURATE, dampingF, 0.5)
    STM[0] = dampingF; tanApproxCore(ACCURATE);
    iir.g = STM[0]; iir.r = f(1 / 0.5); iir.h = f(1 / f(f(1 + f(iir.r * iir.g)) + f(iir.g * iir.g)));
    const shift = f(dampingCutoff * 1), shiftIntegral = (shift | 0), shiftFractional = f(shift - shiftIntegral);   // interpolate(T.svfShift, .., 1)
    const shiftA = T.svfShift[shiftIntegral], shiftB = T.svfShift[shiftIntegral + 1];
    const compensationTarget = f(1 - f(shiftA + f(f(shiftB - shiftA) * shiftFractional)));
    let compensationValue = st[S_PREVIOUS_DAMPING_COMPENSATION];
    const compensationIncrement = f(f(compensationTarget - compensationValue) / size);
    const random = this.random, line = this.line.line, stretch = this.stretch.line, dc = this.dcBlocker;
    const m = STRING_SIZE, half = STRING_SIZE / 2;
    let wp = this.line.writePtr, sp = this.stretch.writePtr;
    for (let n = 0; n < size; n++) {
      srcPhase = f(srcPhase + srcRatio);
      if (srcPhase > 1) {
        srcPhase = f(srcPhase - 1);
        delayValue = f(delayValue + delayIncrement);
        positionValue = f(positionValue + positionIncrement);
        let d = delayValue;
        const combDelay = f(d * positionValue);
        compensationValue = f(compensationValue + compensationIncrement);
        d = f(d * compensationValue);
        d = f(d - 1);
        let s = 0, readDelay = d;
        let dispersed = false, apDelayInt = 0, apGain = 0, acBlockingAmount = 0;
        if (this.enableDispersion) {
          const state = (Math.imul(random.state, 1664525) + 1013904223) >>> 0;   // random.getFloat()
          random.state = state;
          let noise = f(f(2 * f(f(state) / 4294967296)) - 1);
          noise = f(noise * f(1 / f(f(0.2) + noiseFilter)));
          dispersionNoise = f(dispersionNoise + f(noiseFilter * f(noise - dispersionNoise)));
          dispersionValue = f(dispersionValue + dispersionIncrement);
          const disp = dispersionValue;
          const stretchPoint = disp <= 0 ? 0 : f(f(disp * f(2 - disp)) * f(0.475));
          let noiseAmount = disp > 0.75 ? f(4 * f(disp - 0.75)) : 0;
          let bridgeCurving = disp < 0 ? -disp : 0;
          noiseAmount = f(f(noiseAmount * noiseAmount) * f(0.025));
          acBlockingAmount = bridgeCurving;
          bridgeCurving = f(f(bridgeCurving * bridgeCurving) * f(0.01));
          apGain = f(f(f(-0.618) * disp) / f(f(0.15) + Math.abs(disp)));
          let delayFm = 1;
          delayFm = f(delayFm + f(dispersionNoise * noiseAmount));
          delayFm = f(delayFm - f(curvedBridge * bridgeCurving));
          d = f(d * delayFm);
          const apDelay = f(d * stretchPoint), mainDelay = f(d - apDelay);
          if (apDelay >= 4 && mainDelay >= 4) {
            readDelay = mainDelay; dispersed = true;
            apDelayInt = apDelay !== apDelay ? 0 : apDelay >= 2147483647 ? 2147483647 : apDelay <= -2147483648 ? -2147483648 : Math.trunc(apDelay);
          } else readDelay = d;
        }
        {   // line.readHermite(readDelay)
          const integral = (readDelay | 0), fr = f(readDelay - integral), t = wp + integral + m;
          const xm1 = line[(t - 1) % m], x0 = line[t % m], x1 = line[(t + 1) % m], x2 = line[(t + 2) % m];
          const c = f(f(x1 - xm1) * 0.5), v = f(x0 - x1), w = f(c + v);
          const a = f(f(w + v) + f(f(x2 - x0) * 0.5)), bNeg = f(w + a);
          s = f(f(f(f(f(f(f(a * fr) - bNeg) * fr) + c)) * fr) + x0);
        }
        if (this.enableDispersion) {
          if (dispersed) {   // stretch.allpass(s, apDelayInt, apGain)
            const read = stretch[(sp + apDelayInt) % half];
            const w = f(s + f(apGain * read));
            stretch[sp] = w; sp = (sp - 1 + half) % half;
            s = f(f(-w * apGain) + read);
          }
          const old = dc.x;   // the DcBlocker over one sample
          dc.x = s;
          dc.y = f(f(f(dc.y * dc.pole) + s) - old);
          s = f(s + f(acBlockingAmount * f(dc.y - s)));
          const value = f(Math.abs(s) - f(0.025));
          const sign = s > 0 ? 1 : -1.5;
          curvedBridge = f(f(Math.abs(value) + value) * sign);
        }
        s = f(s + input[n]);
        {   // fir.process(s)
          const h0 = f(f(1 + fir.brightness) * 0.5), h1 = f(f(1 - fir.brightness) * 0.25);
          const y = f(fir.damping * f(f(h0 * fir.x) + f(h1 * f(s + fir.xx))));
          fir.xx = fir.x; fir.x = s;
          fir.brightness = f(fir.brightness + fir.brightnessIncrement);
          fir.damping = f(fir.damping + fir.dampingIncrement);
          s = y;
        }
        {   // iir.process(LP, s)
          const g = iir.g;
          const hp = f(f(f(f(s - f(iir.r * iir.s1)) - f(g * iir.s1)) - iir.s2) * iir.h);
          const bp = f(f(g * hp) + iir.s1);
          iir.s1 = f(f(g * hp) + bp);
          const lp = f(f(g * bp) + iir.s2);
          iir.s2 = f(f(g * bp) + lp);
          iir.hp = hp; iir.bp = bp; iir.lp = lp;
          s = lp;
        }
        line[wp] = s; wp = (wp - 1 + m) % m;   // line.write(s)
        outSample1 = outSample0; auxSample1 = auxSample0;
        outSample0 = s;
        {   // line.readF(combDelay)
          const integral = (combDelay | 0), fractional = f(combDelay - integral);
          const a = line[(wp + integral) % m], b2 = line[(wp + integral + 1) % m];
          auxSample0 = f(a + f(f(b2 - a) * fractional));
        }
      }
      // crossfade(sample1, sample0, srcPhase)
      output[n] = f(output[n] + f(outSample1 + f(f(outSample0 - outSample1) * srcPhase)));
      aux[n] = f(aux[n] + f(auxSample1 + f(f(auxSample0 - auxSample1) * srcPhase)));
    }
    this.line.writePtr = wp; this.stretch.writePtr = sp;
    st[S_DELAY] = delayValue; st[S_CLAMPED_POSITION] = positionValue; st[S_PREVIOUS_DISPERSION] = dispersionValue;
    st[S_PREVIOUS_DAMPING_COMPENSATION] = compensationValue; st[S_SRC_PHASE] = srcPhase; st[S_DISPERSION_NOISE] = dispersionNoise;
    st[S_CURVED_BRIDGE] = curvedBridge; st[S_OUT_SAMPLE0] = outSample0; st[S_OUT_SAMPLE1] = outSample1; st[S_AUX_SAMPLE0] = auxSample0;
    st[S_AUX_SAMPLE1] = auxSample1;
  }
}
