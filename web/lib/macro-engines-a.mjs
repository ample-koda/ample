// Twin of the Plaits engines 0, 1, 8, 9 and 10 (Engine2Basic.cs, VirtualAnalogEngine.cs, WaveshapingEngine.cs, FmEngine.cs; Plaits by Emilie Gillet,
// MIT; ported for the macro block). Single-precision steps as in macro-stmlib.mjs.
import { f, trunc, constrain, interpolate, interpolateHermite, semitonesToRatio, Interp, Svf, FAST, LP, HP, softClip, onePole } from './macro-stmlib.mjs';
import {
  noteToFrequency, sine, sinePM, toUint, Downsampler, A0, MAX_BLOCK_SIZE, Oscillator, VariableShapeOscillator, VariableSawOscillator, SLOPE,
} from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';

/** The base of every engine: no user data, nothing to reset. */
export class Engine {
  constructor() { this.postProcessing = null; }
  init() {}
  reset() {}
  loadUserData() {}
}

export class VirtualAnalogVcfEngine extends Engine {
  constructor() { super(); this.svf = [new Svf(), new Svf()]; this.oscillator = new VariableShapeOscillator(); this.subOscillator = new VariableShapeOscillator(); }
  init() {
    this.oscillator.init(); this.subOscillator.init(); this.svf[0].init(); this.svf[1].init();
    this.previousSubGain = 0; this.previousCutoff = 0; this.previousStage2Gain = 0; this.previousQ = 0; this.previousGain = 0;
  }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = noteToFrequency(p.note);
    const shape = constrain(f(f(f(p.morph - 0.25) * 2) + 0.5), 0.5, 1);
    let pw = f(f(f(p.morph - 0.5) * 2) + 0.5);
    if (p.morph > 0.75) pw = f(2.5 - f(p.morph * 2));
    pw = constrain(pw, 0.5, f(0.98));
    const subGain = f(Math.max(f(Math.abs(f(p.morph - 0.5)) - f(0.3)), 0) * 5);
    this.oscillator.render(f0, pw, shape, output);
    this.subOscillator.render(f(f0 * f(0.501)), 0.5, 1, aux);
    const cutoffTarget = f(f0 * semitonesToRatio(f(f(p.timbre - f(0.2)) * 120)));
    const stage2GainTarget = constrain(f(1 - f(f(p.harmonics - f(0.4)) * 4)), 0, 1);
    const resonance = f(f(2.667) * Math.max(f(Math.abs(f(p.harmonics - 0.5)) - 0.125), 0));
    const resonanceSqr = f(resonance * resonance);
    const qTarget = f(f(resonanceSqr * resonanceSqr) * 48);
    const gainTarget = constrain(f(f(p.harmonics - f(0.7)) + f(0.85)), f(f(0.7) - f(resonanceSqr * f(0.3))), 1);
    const subGainM = new Interp(this, 'previousSubGain', subGain, size), cutoffM = new Interp(this, 'previousCutoff', cutoffTarget, size);
    const stage2M = new Interp(this, 'previousStage2Gain', stage2GainTarget, size), qM = new Interp(this, 'previousQ', qTarget, size);
    const gainM = new Interp(this, 'previousGain', gainTarget, size);
    for (let i = 0; i < size; i++) {
      const cutoff = Math.min(cutoffM.next(), 0.25), q = qM.next(), stage2Gain = stage2M.next();
      this.svf[0].setFQ(FAST, cutoff, f(0.5 + q));
      this.svf[1].setFQ(FAST, cutoff, f(0.5 + f(f(0.025) * q)));
      const gain = gainM.next();
      const input = softClip(f(f(output[i] + f(aux[i] * subGainM.next())) * gain));
      let [lp, hp] = this.svf[0].process2(LP, HP, input);
      lp = softClip(f(lp * gain));
      lp = f(lp + f(stage2Gain * f(softClip(this.svf[1].process(LP, lp)) - lp)));
      output[i] = lp;
      aux[i] = softClip(f(hp * gain));
    }
    return enveloped;
  }
}

export class PhaseDistortionEngine extends Engine {
  constructor() { super(); this.shaper = new VariableShapeOscillator(); this.modulator = new VariableShapeOscillator(); this.temp = new Float32Array(MAX_BLOCK_SIZE * 4); }
  init() { this.modulator.init(); this.shaper.init(); }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = f(0.5 * noteToFrequency(p.note));
    const modulatorF = Math.min(0.25, f(f0 * semitonesToRatio(interpolate(tables().fmFrequencyQuantizer, p.harmonics, 128))));
    const pw = f(0.5 + f(p.morph * f(0.49)));
    const amount = f(f(f(8 * p.timbre) * p.timbre) * f(1 - f(modulatorF * f(3.8))));
    const synced = this.temp.subarray(0, 2 * size), free = this.temp.subarray(2 * size, 4 * size);
    this.shaper.renderFull(true, true, f0, modulatorF, pw, 0, amount, synced);
    this.modulator.renderFull(false, true, f0, modulatorF, pw, 0, amount, free);
    for (let i = 0; i < size; i++) {
      output[i] = f(0.5 * sine(f(synced[2 * i] + 0.25)));
      output[i] = f(output[i] + f(0.5 * sine(f(synced[2 * i + 1] + 0.25))));
      aux[i] = f(0.5 * sine(f(free[2 * i] + 0.25)));
      aux[i] = f(aux[i] + f(0.5 * sine(f(free[2 * i + 1] + 0.25))));
    }
    return enveloped;
  }
}

const INTERVALS = Float32Array.from([0.0, 7.01, 12.01, 19.01, 24.01]);
const squash = (x) => f(f(x * x) * f(3 - f(2 * x)));
export function computeDetuning(detune) {
  detune = f(f(f(2.05) * detune) - f(1.025));
  detune = constrain(detune, -1, 1);
  const sign = detune < 0 ? -1 : 1;
  detune = f(f(detune * sign) * f(3.9999));
  const integral = trunc(detune), fractional = f(detune - integral);
  const a = INTERVALS[integral], b = INTERVALS[integral + 1];
  return f(f(a + f(f(b - a) * squash(squash(fractional)))) * sign);
}

export class VirtualAnalogEngine extends Engine {
  constructor() {
    super();
    this.primary = new VariableShapeOscillator(); this.auxiliary = new VariableShapeOscillator(); this.sync = new VariableShapeOscillator();
    this.variableSaw = new VariableSawOscillator(); this.temp = new Float32Array(MAX_BLOCK_SIZE);
  }
  init() {
    this.primary.init(); this.auxiliary.init(); this.auxiliary.setMasterPhase(0.25); this.sync.init(); this.variableSaw.init();
    this.auxiliaryAmount = 0; this.xmodAmount = 0;
  }
  render(p, output, aux, enveloped) {
    const size = output.length, temp = this.temp.subarray(0, size);
    const syncAmount = f(p.timbre * p.timbre);
    const auxDetune = computeDetuning(p.harmonics);
    const primaryF = noteToFrequency(p.note), auxiliaryF = noteToFrequency(f(p.note + auxDetune));
    const primarySyncF = noteToFrequency(f(p.note + f(syncAmount * 48)));
    const auxiliarySyncF = noteToFrequency(f(f(p.note + auxDetune) + f(syncAmount * 48)));
    const shape = constrain(f(p.morph * 1.5), 0, 1);
    const pw = constrain(f(0.5 + f(f(p.morph - f(0.66)) * f(1.46))), 0.5, f(0.995));
    this.primary.renderSync(primaryF, primarySyncF, pw, shape, output);
    this.auxiliary.renderSync(auxiliaryF, auxiliarySyncF, pw, shape, aux);
    for (let i = 0; i < size; i++) aux[i] = f(f(aux[i] - output[i]) * 0.5);
    const squarePw = constrain(f(f(f(1.3) * p.timbre) - f(0.15)), f(0.005), 0.5);
    const squareSyncRatio = p.timbre < 0.5 ? 0 : f(f(f(f(p.timbre - 0.5) * f(p.timbre - 0.5)) * 4) * 48);
    const squareGain = Math.min(f(p.timbre * 8), 1);
    let sawPw = p.morph < 0.5 ? f(p.morph + 0.5) : f(1 - f(f(p.morph - 0.5) * 2));
    sawPw = f(sawPw * f(1.1));
    sawPw = constrain(sawPw, f(0.005), 1);
    const sawShape = constrain(f(10 - f(21 * p.morph)), 0, 1);
    const sawGain = constrain(f(8 * f(1 - p.morph)), f(0.02), 1);
    const squareSyncF = noteToFrequency(f(p.note + squareSyncRatio));
    this.sync.renderSync(primaryF, squareSyncF, squarePw, 1, temp);
    this.variableSaw.render(auxiliaryF, sawPw, sawShape, output);
    const norm = f(1 / Math.max(squareGain, sawGain));
    const sqM = new Interp(this, 'auxiliaryAmount', f(f(squareGain * f(0.3)) * norm), size);
    const sawM = new Interp(this, 'xmodAmount', f(f(sawGain * 0.5) * norm), size);
    for (let i = 0; i < size; i++) output[i] = f(f(output[i] * sawM.next()) + f(sqM.next() * temp[i]));
    return enveloped;
  }
}

function tame(f0, harmonics, order) {
  f0 = f(f0 * harmonics);
  const maxF = f(0.5 / order);
  const maxAmount = constrain(f(1 - f(f(f0 - maxF) / f(0.5 - maxF))), 0, 1);
  return f(f(maxAmount * maxAmount) * maxAmount);
}
export class WaveshapingEngine extends Engine {
  constructor() { super(); this.slope = new Oscillator(); this.triangle = new Oscillator(); }
  init() { this.slope.init(); this.triangle.init(); this.previousShape = 0; this.previousWavefolderGain = 0; this.previousOvertoneGain = 0; }
  render(p, output, aux, enveloped) {
    const size = output.length, t = tables(), f0 = noteToFrequency(p.note);
    const pw = f(f(p.morph * f(0.45)) + 0.5);
    this.slope.render(SLOPE, f0, pw, output);
    this.triangle.render(SLOPE, f0, 0.5, aux);
    const slopeAmount = f(3 + f(Math.abs(f(p.morph - 0.5)) * 5));
    const shapeAmount = f(Math.abs(f(p.harmonics - 0.5)) * 2);
    const shapeAtt = tame(f0, slopeAmount, 16);
    const wfGain = p.timbre;
    const wfAtt = tame(f0, f(slopeAmount * f(3 + f(f(shapeAmount * shapeAtt) * 5))), 12);
    const shapeM = new Interp(this, 'previousShape', f(0.5 + f(f(p.harmonics - 0.5) * shapeAtt)), size);
    const wfM = new Interp(this, 'previousWavefolderGain', f(f(0.03) + f(f(f(0.46) * wfGain) * wfAtt)), size);
    const overtoneGain = f(p.timbre * f(2 - p.timbre));
    const otM = new Interp(this, 'previousOvertoneGain', f(overtoneGain * f(2 - overtoneGain)), size);
    for (let i = 0; i < size; i++) {
      const shape = f(shapeM.next() * f(3.9999));
      const si = trunc(shape), sf = f(shape - si);
      const s1 = t.waveshapers[si], s2 = t.waveshapers[si + 1];
      const wsIndex = f(f(127 * output[i]) + 128);
      let wi = trunc(wsIndex);
      const wf = f(wsIndex - wi);
      wi &= 255;
      const x0 = f(s1[wi] / 32768), x1 = f(s1[wi + 1] / 32768), x = f(x0 + f(f(x1 - x0) * wf));
      const y0 = f(s2[wi] / 32768), y1 = f(s2[wi + 1] / 32768), y = f(y0 + f(f(y1 - y0) * wf));
      const mix = f(x + f(f(y - x) * sf));
      const index = f(f(mix * wfM.next()) + 0.5);
      const fo = interpolateHermite(t.fold, index, 512, 1);
      const f2 = -interpolateHermite(t.fold2, index, 512, 1);
      const s = sine(f(f(aux[i] * 0.25) + 0.5));
      output[i] = fo;
      aux[i] = f(s + f(f(f2 - s) * otM.next()));
    }
    return enveloped;
  }
}

const MAX_UINT32 = 4294967296;
export class FmEngine extends Engine {
  init() {
    this.carrierPhase = 0; this.modulatorPhase = 0; this.subPhase = 0;
    this.previousCarrierFrequency = A0; this.previousModulatorFrequency = A0; this.previousAmount = 0; this.previousFeedback = 0; this.previousSample = 0;
    this.subFir = this.subFir ?? 0; this.carrierFir = this.carrierFir ?? 0;
  }
  render(p, output, aux, enveloped) {
    const size = output.length;
    const note = f(p.note - 24);
    const ratio = interpolate(tables().fmFrequencyQuantizer, p.harmonics, 128);
    const modulatorNote = f(note + ratio);
    const targetModulatorFrequency = constrain(noteToFrequency(modulatorNote), 0, 0.5);
    let hfTaming = constrain(f(1 - f(f(modulatorNote - 72) * f(0.025))), 0, 1);
    hfTaming = f(hfTaming * hfTaming);
    const cf = new Interp(this, 'previousCarrierFrequency', noteToFrequency(note), size);
    const mf = new Interp(this, 'previousModulatorFrequency', targetModulatorFrequency, size);
    const am = new Interp(this, 'previousAmount', f(f(f(2 * p.timbre) * p.timbre) * hfTaming), size);
    const fbm = new Interp(this, 'previousFeedback', f(f(2 * p.morph) - 1), size);
    const carrierDown = new Downsampler(this, 'carrierFir', 'carrierTail'), subDown = new Downsampler(this, 'subFir', 'subTail');
    for (let n = 0; n < size; n++) {
      const amount = am.next(), feedback = fbm.next();
      const phaseFeedback = feedback < 0 ? f(f(0.5 * feedback) * feedback) : 0;
      const carrierIncrement = toUint(f(MAX_UINT32 * cf.next()));
      const modulatorF = mf.next();
      for (let j = 0; j < 4; j++) {
        this.modulatorPhase = (this.modulatorPhase + toUint(f(f(MAX_UINT32 * modulatorF) * f(1 + f(this.previousSample * phaseFeedback))))) >>> 0;
        this.carrierPhase = (this.carrierPhase + carrierIncrement) >>> 0;
        this.subPhase = (this.subPhase + (carrierIncrement >>> 1)) >>> 0;
        const modulatorFb = feedback > 0 ? f(f(0.25 * feedback) * feedback) : 0;
        const modulator = sinePM(this.modulatorPhase, f(modulatorFb * this.previousSample));
        const carrier = sinePM(this.carrierPhase, f(amount * modulator));
        const sub = sinePM(this.subPhase, f(f(amount * carrier) * 0.25));
        this.previousSample = onePole(this.previousSample, carrier, f(0.05));
        carrierDown.accumulate(j, carrier);
        subDown.accumulate(j, sub);
      }
      output[n] = carrierDown.read();
      aux[n] = subDown.read();
    }
    return enveloped;
  }
}
