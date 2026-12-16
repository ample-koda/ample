// Twin of the Plaits engines 0, 1, 8, 9 and 10 (Engine2Basic.cs, VirtualAnalogEngine.cs, WaveshapingEngine.cs, FmEngine.cs; Plaits by Emilie Gillet,
// MIT; ported for the macro block). Single-precision steps as in macro-stmlib.mjs.
import { f, trunc, constrain, interpolate, interpolateHermite, semitonesToRatio, Interp, Svf, FAST, LP, HP, softClip, onePole, STM, semitonesToRatioCore, interpolateCore, Views, interpolateHermiteCore } from './macro-stmlib.mjs';
import {
  noteToFrequency, sine, sinePM, toUint, Downsampler, A0 as IMPORTED_A0, MAX_BLOCK_SIZE, Oscillator, VariableShapeOscillator, VariableSawOscillator, SLOPE,
    noteToFrequencyCore, sineCore} from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
// imported numbers kept as constants of this module: an imported binding is read from its cell in hot code, and a double read that way can be
// a box (#2744)
const A0 = IMPORTED_A0;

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
    const size = output.length, f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    const shape = (STM[0] = f(f(f(p.morph - 0.25) * 2) + 0.5), STM[0] < 0.5 ? 0.5 : STM[0] > 1 ? 1 : STM[0]);
    let pw = f(f(f(p.morph - 0.5) * 2) + 0.5);
    if (p.morph > 0.75) pw = f(2.5 - f(p.morph * 2));
    pw = (STM[0] = pw, STM[0] < 0.5 ? 0.5 : STM[0] > f(0.98) ? f(0.98) : STM[0]);
    const subGain = f(Math.max(f(Math.abs(f(p.morph - 0.5)) - f(0.3)), 0) * 5);
    (this.oscillator.a[0] = 0, this.oscillator.a[1] = f0, this.oscillator.a[2] = pw, this.oscillator.a[3] = shape, this.oscillator.a[4] = 0, this.oscillator.renderFullA(false, false, output));
    (this.subOscillator.a[0] = 0, this.subOscillator.a[1] = f(f0 * f(0.501)), this.subOscillator.a[2] = 0.5, this.subOscillator.a[3] = 1,
      this.subOscillator.a[4] = 0, this.subOscillator.renderFullA(false, false, aux));
    const cutoffTarget = f(f0 * (STM[0] = f(f(p.timbre - f(0.2)) * 120), semitonesToRatioCore(), STM[0]));
    const stage2GainTarget = (STM[0] = f(1 - f(f(p.harmonics - f(0.4)) * 4)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    const resonance = f(f(2.667) * Math.max(f(Math.abs(f(p.harmonics - 0.5)) - 0.125), 0));
    const resonanceSqr = f(resonance * resonance);
    const qTarget = f(f(resonanceSqr * resonanceSqr) * 48);
    const gainLow = f(f(0.7) - f(resonanceSqr * f(0.3)));   // constrain, written out (#2744)
    let gainTarget = f(f(p.harmonics - f(0.7)) + f(0.85));
    gainTarget = gainTarget < gainLow ? gainLow : gainTarget > 1 ? 1 : gainTarget;
    let subGainMV = this.previousSubGain, subGainMI = f(f(subGain - subGainMV) / size);
    let cutoffMV = this.previousCutoff, cutoffMI = f(f(cutoffTarget - cutoffMV) / size);
    let stage2MV = this.previousStage2Gain, stage2MI = f(f(stage2GainTarget - stage2MV) / size);
    let qMV = this.previousQ, qMI = f(f(qTarget - qMV) / size);
    let gainMV = this.previousGain, gainMI = f(f(gainTarget - gainMV) / size);
    for (let i = 0; i < size; i++) {
      const cutoff = Math.min((cutoffMV = f(cutoffMV + cutoffMI)), 0.25), q = (qMV = f(qMV + qMI)), stage2Gain = (stage2MV = f(stage2MV + stage2MI));
      (this.svf[0].io[0] = cutoff, this.svf[0].io[1] = f(0.5 + q), this.svf[0].setFQCore(FAST));
      (this.svf[1].io[0] = cutoff, this.svf[1].io[1] = f(0.5 + f(f(0.025) * q)), this.svf[1].setFQCore(FAST));
      const gain = (gainMV = f(gainMV + gainMI));
      const input = (STM[0] = f(f(output[i] + f(aux[i] * (subGainMV = f(subGainMV + subGainMI)))) * gain),
        STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0]))));
      const svf0 = this.svf[0];   // process2(LP, HP, input) through the register: an array a sample before (#2744)
      svf0.io[0] = input; svf0.processCore(LP);
      let lp = svf0.io[0];
      const hp = svf0.hp;
      lp = (STM[0] = f(lp * gain), STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0]))));
      lp = f(lp + f(stage2Gain * f((STM[0] = (this.svf[1].io[0] = lp, this.svf[1].processCore(LP), this.svf[1].io[0]),
        STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0])))) - lp)));
      output[i] = lp;
      aux[i] = (STM[0] = f(hp * gain), STM[0] < -3 ? -1 : STM[0] > 3 ? 1 : f(f(STM[0] * f(27 + f(STM[0] * STM[0]))) / f(27 + f(f(9 * STM[0]) * STM[0]))));
    }
    // the interpolated values back (Interp written out, #2744)
    this.previousSubGain = subGainMV; this.previousCutoff = cutoffMV; this.previousStage2Gain = stage2MV; this.previousQ = qMV; this.previousGain = gainMV;
    return enveloped;
  }
}

export class PhaseDistortionEngine extends Engine {
  constructor() { super(); this.shaper = new VariableShapeOscillator(); this.modulator = new VariableShapeOscillator(); this.temp = new Float32Array(MAX_BLOCK_SIZE * 4); }
  init() { this.modulator.init(); this.shaper.init(); }
  render(p, output, aux, enveloped) {
    const size = output.length, f0 = f(0.5 * (STM[0] = p.note, noteToFrequencyCore(), STM[0]));
    const modulatorF = Math.min(0.25, f(f0 * (STM[0] = (STM[0] = p.harmonics, interpolateCore(tables().fmFrequencyQuantizer, 128, 0), STM[0]), semitonesToRatioCore(), STM[0])));
    const pw = f(0.5 + f(p.morph * f(0.49)));
    const amount = f(f(f(8 * p.timbre) * p.timbre) * f(1 - f(modulatorF * f(3.8))));
    const synced = (this.tempViews ??= new Views(this.temp)).at(0, 2 * size), free = (this.tempViews ??= new Views(this.temp)).at(2 * size, 4 * size);
    (this.shaper.a[0] = f0, this.shaper.a[1] = modulatorF, this.shaper.a[2] = pw, this.shaper.a[3] = 0, this.shaper.a[4] = amount, this.shaper.renderFullA(true, true, synced));
    (this.modulator.a[0] = f0, this.modulator.a[1] = modulatorF, this.modulator.a[2] = pw, this.modulator.a[3] = 0, this.modulator.a[4] = amount, this.modulator.renderFullA(false, true, free));
    for (let i = 0; i < size; i++) {
      output[i] = f(0.5 * (STM[0] = f(synced[2 * i] + 0.25), sineCore(), STM[0]));
      output[i] = f(output[i] + f(0.5 * (STM[0] = f(synced[2 * i + 1] + 0.25), sineCore(), STM[0])));
      aux[i] = f(0.5 * (STM[0] = f(free[2 * i] + 0.25), sineCore(), STM[0]));
      aux[i] = f(aux[i] + f(0.5 * (STM[0] = f(free[2 * i + 1] + 0.25), sineCore(), STM[0])));
    }
    return enveloped;
  }
}

const INTERVALS = Float32Array.from([0.0, 7.01, 12.01, 19.01, 24.01]);
const squash = (x) => f(f(x * x) * f(3 - f(2 * x)));
export function computeDetuning(detune) { STM[0] = detune; computeDetuningCore(); return STM[0]; }
/** computeDetuning of STM[0], into STM[0]; squash written out (#2744). */
function computeDetuningCore() {
  let detune = f(f(f(2.05) * STM[0]) - f(1.025));
  detune = (STM[0] = detune, STM[0] < -1 ? -1 : STM[0] > 1 ? 1 : STM[0]);
  const sign = detune < 0 ? -1 : 1;
  detune = f(f(detune * sign) * f(3.9999));
  const integral = ((detune) | 0), fractional = f(detune - integral);
  const a = INTERVALS[integral], b = INTERVALS[integral + 1];
  const s1 = f(f(fractional * fractional) * f(3 - f(2 * fractional))), s2 = f(f(s1 * s1) * f(3 - f(2 * s1)));
  STM[0] = f(f(a + f(f(b - a) * s2)) * sign);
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
    const size = output.length, temp = (this.tempViews ??= new Views(this.temp)).at(0, size);
    const syncAmount = f(p.timbre * p.timbre);
    const auxDetune = (STM[0] = p.harmonics, computeDetuningCore(), STM[0]);
    const primaryF = (STM[0] = p.note, noteToFrequencyCore(), STM[0]), auxiliaryF = (STM[0] = f(p.note + auxDetune), noteToFrequencyCore(), STM[0]);
    const primarySyncF = (STM[0] = f(p.note + f(syncAmount * 48)), noteToFrequencyCore(), STM[0]);
    const auxiliarySyncF = (STM[0] = f(f(p.note + auxDetune) + f(syncAmount * 48)), noteToFrequencyCore(), STM[0]);
    const shape = (STM[0] = f(p.morph * 1.5), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    const pw = (STM[0] = f(0.5 + f(f(p.morph - f(0.66)) * f(1.46))), STM[0] < 0.5 ? 0.5 : STM[0] > f(0.995) ? f(0.995) : STM[0]);
    (this.primary.a[0] = primaryF, this.primary.a[1] = primarySyncF, this.primary.a[2] = pw, this.primary.a[3] = shape, this.primary.a[4] = 0, this.primary.renderFullA(true, false, output));
    (this.auxiliary.a[0] = auxiliaryF, this.auxiliary.a[1] = auxiliarySyncF, this.auxiliary.a[2] = pw, this.auxiliary.a[3] = shape, this.auxiliary.a[4] = 0,
      this.auxiliary.renderFullA(true, false, aux));
    for (let i = 0; i < size; i++) aux[i] = f(f(aux[i] - output[i]) * 0.5);
    const squarePw = (STM[0] = f(f(f(1.3) * p.timbre) - f(0.15)), STM[0] < f(0.005) ? f(0.005) : STM[0] > 0.5 ? 0.5 : STM[0]);
    const squareSyncRatio = p.timbre < 0.5 ? 0 : f(f(f(f(p.timbre - 0.5) * f(p.timbre - 0.5)) * 4) * 48);
    const squareGain = Math.min(f(p.timbre * 8), 1);
    let sawPw = p.morph < 0.5 ? f(p.morph + 0.5) : f(1 - f(f(p.morph - 0.5) * 2));
    sawPw = f(sawPw * f(1.1));
    sawPw = (STM[0] = sawPw, STM[0] < f(0.005) ? f(0.005) : STM[0] > 1 ? 1 : STM[0]);
    const sawShape = (STM[0] = f(10 - f(21 * p.morph)), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    const sawGain = (STM[0] = f(8 * f(1 - p.morph)), STM[0] < f(0.02) ? f(0.02) : STM[0] > 1 ? 1 : STM[0]);
    const squareSyncF = (STM[0] = f(p.note + squareSyncRatio), noteToFrequencyCore(), STM[0]);
    (this.sync.a[0] = primaryF, this.sync.a[1] = squareSyncF, this.sync.a[2] = squarePw, this.sync.a[3] = 1, this.sync.a[4] = 0, this.sync.renderFullA(true, false, temp));
    (this.variableSaw.a[0] = auxiliaryF, this.variableSaw.a[1] = sawPw, this.variableSaw.a[2] = sawShape, this.variableSaw.renderA(output));
    const norm = f(1 / Math.max(squareGain, sawGain));
    let sqMV = this.auxiliaryAmount, sqMI = f(f(f(f(squareGain * f(0.3)) * norm) - sqMV) / size);
    let sawMV = this.xmodAmount, sawMI = f(f(f(f(sawGain * 0.5) * norm) - sawMV) / size);
    for (let i = 0; i < size; i++) output[i] = f(f(output[i] * (sawMV = f(sawMV + sawMI))) + f((sqMV = f(sqMV + sqMI)) * temp[i]));
    this.auxiliaryAmount = sqMV; this.xmodAmount = sawMV;   // the interpolated values back (Interp written out, #2744)
    return enveloped;
  }
}

// tame(f0, harmonics, order) with f0 and harmonics in TAME, into TAME[0] (#2744)
const TAME = new Float64Array(2);
function tameCore(order) {
  const f0 = f(TAME[0] * TAME[1]);
  const maxF = f(0.5 / order);
  const maxAmount = (STM[0] = f(1 - f(f(f0 - maxF) / f(0.5 - maxF))), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
  TAME[0] = f(f(maxAmount * maxAmount) * maxAmount);
}
export class WaveshapingEngine extends Engine {
  constructor() { super(); this.slope = new Oscillator(); this.triangle = new Oscillator(); }
  init() { this.slope.init(); this.triangle.init(); this.previousShape = 0; this.previousWavefolderGain = 0; this.previousOvertoneGain = 0; }
  render(p, output, aux, enveloped) {
    const size = output.length, t = tables(), f0 = (STM[0] = p.note, noteToFrequencyCore(), STM[0]);
    const pw = f(f(p.morph * f(0.45)) + 0.5);
    (this.slope.a[0] = f0, this.slope.a[1] = pw, this.slope.renderA(SLOPE, output));
    (this.triangle.a[0] = f0, this.triangle.a[1] = 0.5, this.triangle.renderA(SLOPE, aux));
    const slopeAmount = f(3 + f(Math.abs(f(p.morph - 0.5)) * 5));
    const shapeAmount = f(Math.abs(f(p.harmonics - 0.5)) * 2);
    TAME[0] = f0; TAME[1] = slopeAmount; tameCore(16);
    const shapeAtt = TAME[0];
    const wfGain = p.timbre;
    TAME[0] = f0; TAME[1] = f(slopeAmount * f(3 + f(f(shapeAmount * shapeAtt) * 5))); tameCore(12);
    const wfAtt = TAME[0];
    let shapeMV = this.previousShape, shapeMI = f(f(f(0.5 + f(f(p.harmonics - 0.5) * shapeAtt)) - shapeMV) / size);
    let wfMV = this.previousWavefolderGain, wfMI = f(f(f(f(0.03) + f(f(f(0.46) * wfGain) * wfAtt)) - wfMV) / size);
    const overtoneGain = f(p.timbre * f(2 - p.timbre));
    let otMV = this.previousOvertoneGain, otMI = f(f(f(overtoneGain * f(2 - overtoneGain)) - otMV) / size);
    for (let i = 0; i < size; i++) {
      const shape = f((shapeMV = f(shapeMV + shapeMI)) * f(3.9999));
      const si = ((shape) | 0), sf = f(shape - si);
      const s1 = t.waveshapers[si], s2 = t.waveshapers[si + 1];
      const wsIndex = f(f(127 * output[i]) + 128);
      let wi = ((wsIndex) | 0);
      const wf = f(wsIndex - wi);
      wi &= 255;
      const x0 = f(s1[wi] / 32768), x1 = f(s1[wi + 1] / 32768), x = f(x0 + f(f(x1 - x0) * wf));
      const y0 = f(s2[wi] / 32768), y1 = f(s2[wi + 1] / 32768), y = f(y0 + f(f(y1 - y0) * wf));
      const mix = f(x + f(f(y - x) * sf));
      const index = f(f(mix * (wfMV = f(wfMV + wfMI))) + 0.5);
      const fo = (STM[0] = index, interpolateHermiteCore(t.fold, 512, 1), STM[0]);
      const f2 = -(STM[0] = index, interpolateHermiteCore(t.fold2, 512, 1), STM[0]);
      const s = (STM[0] = f(f(aux[i] * 0.25) + 0.5), sineCore(), STM[0]);
      output[i] = fo;
      aux[i] = f(s + f(f(f2 - s) * (otMV = f(otMV + otMI))));
    }
    this.previousShape = shapeMV; this.previousWavefolderGain = wfMV; this.previousOvertoneGain = otMV;   // the interpolated values back (Interp written out, #2744)
    return enveloped;
  }
}

const MAX_UINT32 = 4294967296;
export class FmEngine extends Engine {
  init() {
    this.carrierPhase = 0; this.modulatorPhase = 0; this.subPhase = 0;
    this.previousCarrierFrequency = A0; this.previousModulatorFrequency = A0; this.previousAmount = 0; this.previousFeedback = 0; this.previousSample = 0;
    this.subFir = this.subFir ?? 0; this.carrierFir = this.carrierFir ?? 0; this.subTail = 0; this.carrierTail = 0;
    this.phases = this.phases ?? new Uint32Array(4);   // modulator, carrier, sub, carrier increment: uint32 registers (#2744)
  }
  render(p, output, aux, enveloped) {
    const size = output.length;
    const note = f(p.note - 24);
    const ratio = (STM[0] = p.harmonics, interpolateCore(tables().fmFrequencyQuantizer, 128, 0), STM[0]);
    const modulatorNote = f(note + ratio);
    const targetModulatorFrequency = (STM[0] = (STM[0] = modulatorNote, noteToFrequencyCore(), STM[0]), STM[0] < 0 ? 0 : STM[0] > 0.5 ? 0.5 : STM[0]);
    let hfTaming = (STM[0] = f(1 - f(f(modulatorNote - 72) * f(0.025))), STM[0] < 0 ? 0 : STM[0] > 1 ? 1 : STM[0]);
    hfTaming = f(hfTaming * hfTaming);
    let cfV = this.previousCarrierFrequency, cfI = f(f((STM[0] = note, noteToFrequencyCore(), STM[0]) - cfV) / size);
    let mfV = this.previousModulatorFrequency, mfI = f(f(targetModulatorFrequency - mfV) / size);
    let amV = this.previousAmount, amI = f(f(f(f(f(2 * p.timbre) * p.timbre) * hfTaming) - amV) / size);
    let fbmV = this.previousFeedback, fbmI = f(f(f(f(2 * p.morph) - 1) - fbmV) / size);
    // the 4x downsamplers, sinePM, toUint and onePole written out, the state in locals for the block: a number into or out of a call that is not
    // inlined is a box (#2744); the same steps in the same order
    const t = tables().sine, fir = tables().downsampler4xFir, ph = this.phases;
    let carrierFir = this.carrierFir, carrierTail = 0, subFir = this.subFir, subTail = 0, previousSample = this.previousSample;
    ph[0] = this.modulatorPhase; ph[1] = this.carrierPhase; ph[2] = this.subPhase;
    for (let n = 0; n < size; n++) {
      const amount = (amV = f(amV + amI)), feedback = (fbmV = f(fbmV + fbmI));
      const phaseFeedback = feedback < 0 ? f(f(0.5 * feedback) * feedback) : 0;
      let x = f(MAX_UINT32 * (cfV = f(cfV + cfI)));
      ph[3] = !(x > 0) ? 0 : x >= 4294967296 ? 4294967295 : Math.floor(x);
      const modulatorF = (mfV = f(mfV + mfI));
      for (let j = 0; j < 4; j++) {
        x = f(f(MAX_UINT32 * modulatorF) * f(1 + f(previousSample * phaseFeedback)));
        ph[0] += !(x > 0) ? 0 : x >= 4294967296 ? 4294967295 : Math.floor(x);
        ph[1] += ph[3];
        ph[2] += ph[3] >>> 1;
        const modulatorFb = feedback > 0 ? f(f(0.25 * feedback) * feedback) : 0;
        // sinePM(phase, pm): phase + (uint) ((pm + 32) * 2^26) * 64, the top 9 bits the index, the next 23 the fraction
        x = f(f(f(modulatorFb * previousSample) + 32) * 67108864);
        let phase = (ph[0] + Math.imul(!(x > 0) ? 0 : x >= 4294967296 ? 4294967295 : Math.floor(x) >>> 0, 64)) >>> 0;
        let integral = phase >>> 23, a = t[integral];
        const modulator = f(a + f(f(t[integral + 1] - a) * f(f((phase << 9) >>> 0) / 4294967296)));
        x = f(f(f(amount * modulator) + 32) * 67108864);
        phase = (ph[1] + Math.imul(!(x > 0) ? 0 : x >= 4294967296 ? 4294967295 : Math.floor(x) >>> 0, 64)) >>> 0;
        integral = phase >>> 23; a = t[integral];
        const carrier = f(a + f(f(t[integral + 1] - a) * f(f((phase << 9) >>> 0) / 4294967296)));
        x = f(f(f(f(amount * carrier) * 0.25) + 32) * 67108864);
        phase = (ph[2] + Math.imul(!(x > 0) ? 0 : x >= 4294967296 ? 4294967295 : Math.floor(x) >>> 0, 64)) >>> 0;
        integral = phase >>> 23; a = t[integral];
        const sub = f(a + f(f(t[integral + 1] - a) * f(f((phase << 9) >>> 0) / 4294967296)));
        previousSample = f(previousSample + f(f(0.05) * f(carrier - previousSample)));
        carrierFir = f(carrierFir + f(carrier * fir[3 - j])); carrierTail = f(carrierTail + f(carrier * fir[j]));
        subFir = f(subFir + f(sub * fir[3 - j])); subTail = f(subTail + f(sub * fir[j]));
      }
      output[n] = carrierFir; carrierFir = carrierTail; carrierTail = 0;
      aux[n] = subFir; subFir = subTail; subTail = 0;
    }
    this.modulatorPhase = ph[0]; this.carrierPhase = ph[1]; this.subPhase = ph[2];
    this.carrierFir = carrierFir; this.carrierTail = 0; this.subFir = subFir; this.subTail = 0; this.previousSample = previousSample;
    this.previousCarrierFrequency = cfV; this.previousModulatorFrequency = mfV; this.previousAmount = amV; this.previousFeedback = fbmV;   // the interpolated values back (Interp written out, #2744)
    return enveloped;
  }
}
