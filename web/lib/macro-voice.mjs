// Twin of src/Ample.Audio/Mutable/Plaits/Voice.cs (Plaits by Emilie Gillet, MIT; ported for the macro block): the voice of the module, 24 engines,
// the trigger delay, the decay and LPG envelopes and the 16-bit outputs.
import { f, trunc, constrain, clip16, semitonesToRatio, HysteresisQuantizer2, DelayLine, Limiter, STM, semitonesToRatioCore, viewsOf } from './macro-stmlib.mjs';
import { noteToFrequency, noteToFrequencyCore, LpgEnvelope, DecayEnvelope, LowPassGate, BLOCK_SIZE, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
import { tables } from './macro-tables.mjs';
import { createEngine } from './macro-engines.mjs';

export const MAX_ENGINES = 24;
export const TRIGGER_DELAY = 5;
/** The delay line writes before it reads, so Read(5) is heard 4 blocks later. */
export const HEARD_TRIGGER_DELAY = TRIGGER_DELAY - 1;
export const NO_ENVELOPE = 2;


import { T_LOW, T_RISING, T_UNPATCHED, T_HIGH } from './macro-trigger.mjs';
export { T_LOW, T_RISING, T_UNPATCHED, T_HIGH };

const SETTINGS = [
  [false, 1.0, 1.0], [false, 0.7, 0.7], [true, 1.0, 1.0], [true, 1.0, 1.0], [true, 1.0, 1.0], [false, 0.7, 0.7],
  [false, 0.8, 0.8], [false, 0.5, 0.5], [false, 0.8, 0.8], [false, 0.7, 0.6], [false, 0.6, 0.6], [false, 0.7, 0.6],
  [false, 0.8, 0.8], [false, 0.6, 0.6], [false, 0.8, 0.8], [false, -0.7, 0.8], [false, -3.0, 1.0], [false, -1.0, -1.0],
  [false, -2.0, 1.0], [true, -1.0, 0.8], [true, -1.0, 0.8], [true, 0.8, 0.8], [true, 0.8, 0.8], [true, 0.8, 0.8],
].map(([enveloped, out, aux]) => ({ alreadyEnveloped: enveloped, outGain: f(out), auxGain: f(aux) }));

/** A patch (the knobs) with the defaults of an empty C# struct. */
export const makePatch = (values = {}) => ({
  note: 0, harmonics: 0, timbre: 0, morph: 0, frequencyModulationAmount: 0, timbreModulationAmount: 0, morphModulationAmount: 0, engine: 0, decay: 0,
  lpgColour: 0, ...values,
});
/** The modulations (CV and patched flags) with the defaults of an empty C# struct. */
export const makeModulations = (values = {}) => ({
  engine: 0, note: 0, frequency: 0, harmonics: 0, timbre: 0, morph: 0, trigger: 0, level: 0, frequencyPatched: false, timbrePatched: false,
  morphPatched: false, triggerPatched: false, levelPatched: false, ...values,
});

class ChannelPostProcessor {
  constructor() { this.limiter = new Limiter(); this.lpg = new LowPassGate(); this.inputs = new Float64Array(4); }
  init() { this.lpg.init(); this.reset(); }
  reset() { this.limiter.init(); }
  process(gain, bypassLpg, lpgGain, lpgFrequency, lpgHfBleed, input, output) {
    const r = this.inputs;
    r[0] = gain; r[1] = lpgGain; r[2] = lpgFrequency; r[3] = lpgHfBleed;
    this.run(bypassLpg, input, output);
  }
  // process with [gain, lpgGain, lpgFrequency, lpgHfBleed] in this.inputs; the limiter (slope) and the bypass written out, the gate through its
  // register (#2744: a number into or out of a call that is not inlined is a box), the same steps
  run(bypassLpg, input, output) {
    const r = this.inputs, gain = r[0];
    if (gain < 0) {   // limiter.process(-gain, input)
      const preGain = -gain, limiter = this.limiter;
      let peak = limiter.peak;
      for (let i = 0; i < input.length; i++) {
        const s = f(input[i] * preGain), e = f(Math.abs(s) - peak);
        peak = f(peak + f((e > 0 ? f(0.05) : f(0.00002)) * e));
        const g = peak <= 1 ? 1 : f(1 / peak);
        input[i] = f(f(s * g) * f(0.8));
      }
      limiter.peak = peak;
    }
    const postGain = f((gain < 0 ? 1 : gain) * -32767);
    if (!bypassLpg) {
      const lpg = this.lpg.inputs;
      lpg[0] = f(postGain * r[1]); lpg[1] = r[2]; lpg[2] = r[3];
      this.lpg.runTo(input, output);
    } else {
      for (let i = 0; i < input.length; i++) {
        const v = 1 + (f(input[i] * postGain) | 0);
        output[i] = v < -32768 ? -32768 : v > 32767 ? 32767 : v;
      }
    }
  }
}

// applyModulations of MOD [base, amount, modulation, min, max] into MOD[0] (#2744: no number into or out of the call); the caller picks the modulation
const MOD = new Float64Array(5);
function modulate() {
  let amount = MOD[1];
  amount = f(amount * Math.max(f(Math.abs(amount) - f(0.05)), f(0.05)));
  amount = f(amount * f(1.05));
  const value = f(MOD[0] + f(amount * MOD[2])), min = MOD[3], max = MOD[4];
  MOD[0] = value < min ? min : value > max ? max : value;
}


export class Voice {
  /** `random` is a StmRandom (macro-stmlib.mjs). */
  constructor(random) {
    this.random = random;
    this.engines = new Array(MAX_ENGINES).fill(null);
    this.engineQuantizer = new HysteresisQuantizer2();
    this.engineQuantizer.init(MAX_ENGINES, 0.05, true);
    this.decayEnvelope = new DecayEnvelope(); this.decayEnvelope.init();
    this.lpgEnvelope = new LpgEnvelope(); this.lpgEnvelope.init();
    this.triggerDelay = new DelayLine(8); this.triggerDelay.init();
    this.outPost = new ChannelPostProcessor(); this.outPost.init();
    this.auxPost = new ChannelPostProcessor(); this.auxPost.init();
    this.outBuffer = new Float32Array(MAX_BLOCK_SIZE);
    this.auxBuffer = new Float32Array(MAX_BLOCK_SIZE);
    this.outViews = viewsOf(this.outBuffer); this.auxViews = viewsOf(this.auxBuffer);
    this.p = { trigger: 0, note: 0, timbre: 0, morph: 0, harmonics: 0, accent: 0 };
    this.previousEngineIndex = -1;
    this.engineCv = 0;
    this.triggerState = false;
    this.previousNote = 0;
    this.extendedChords = false;
    /** (engineIndex) => Uint8Array | null: the user data of an engine (the flash page of the module). */
    this.userData = null;
  }
  get activeEngine() { return this.previousEngineIndex; }

  getEngine(index) {
    if (index === 3 || index === 4) index = 2;
    if (this.engines[index]) return this.engines[index];
    const engine = createEngine(index);
    if (!engine) throw new Error(`Plaits engine ${index} is not ported`);
    engine.postProcessing = { ...SETTINGS[index] };
    engine.init(this.random);
    if ('extendedChords' in engine) engine.extendedChords = this.extendedChords;
    this.engines[index] = engine;
    return engine;
  }

  /** Renders one block: `output` and `aux` are Int16Arrays of the same length (at most 24). */
  render(patch, m, output, aux) {
    const size = output.length;
    const td = this.triggerDelay;   // write and readI written out (#2744: no number into or out of a call)
    td.line[td.writePtr] = m.trigger; td.writePtr = (td.writePtr - 1 + td.maxDelay) % td.maxDelay;
    const triggerValue = td.line[(td.writePtr + TRIGGER_DELAY) % td.maxDelay];
    const previousTriggerState = this.triggerState;
    if (!previousTriggerState) {
      if (triggerValue > f(0.3)) {
        this.triggerState = true;
        if (!m.levelPatched) this.lpgEnvelope.trigger();
        this.decayEnvelope.trigger();
        this.engineCv = m.engine;
      }
    } else if (triggerValue < f(0.1)) this.triggerState = false;
    if (!m.triggerPatched) this.engineCv = m.engine;

    let engineIndex = 0;
    {   // engineQuantizer.process(this.engineCv, patch.engine), written so no number goes into the call (#2744)
      const q = this.engineQuantizer;
      let value = f(this.engineCv * q.scale);
      value = f(value + q.offset);
      value = f(value + patch.engine);
      const sign = value > q.quantizedValue ? -1 : 1;
      engineIndex = f(f(value + f(sign * q.hysteresis)) + 0.5) | 0;
      engineIndex = engineIndex < 0 ? 0 : engineIndex > q.numSteps - 1 ? q.numSteps - 1 : engineIndex;
      q.quantizedValue = engineIndex;
    }
    const e = this.getEngine(engineIndex);
    if (engineIndex !== this.previousEngineIndex) {
      const data = (this.userData ? this.userData(engineIndex) : null) ?? (engineIndex >= 2 && engineIndex <= 4 ? tables().fmPatches[engineIndex - 2] : null);
      e.loadUserData(data);
      e.reset();
      this.outPost.reset();
      this.previousEngineIndex = engineIndex;
    }
    const p = this.p;   // one object a voice, reused (#2744)
    p.trigger = 0; p.note = 0; p.timbre = 0; p.morph = 0; p.harmonics = 0; p.accent = 0;
    const risingEdge = this.triggerState && !previousTriggerState;
    const note = f(f(m.note + this.previousNote) * 0.5);
    this.previousNote = m.note;
    const pp = e.postProcessing;
    p.trigger = m.triggerPatched ? (risingEdge ? T_RISING : T_LOW) | (this.triggerState ? T_HIGH : T_LOW) : T_UNPATCHED;
    STM[0] = f(-96 * patch.decay); semitonesToRatioCore();
    const shortDecay = f(f(0.05) * STM[0]);
    this.decayEnvelope.value = f(this.decayEnvelope.value * f(1 - f(shortDecay * 2)));   // decayEnvelope.process(shortDecay * 2)
    let compressedLevel = f(f(f(1.3) * m.level) / f(f(0.3) + Math.abs(m.level)));
    compressedLevel = compressedLevel < 0 ? 0 : compressedLevel > 1 ? 1 : compressedLevel;
    p.accent = m.levelPatched ? compressedLevel : f(0.8);
    const useInternalEnvelope = m.triggerPatched;

    const harmonics = f(patch.harmonics + m.harmonics);
    p.harmonics = harmonics < 0 ? 0 : harmonics > 1 ? 1 : harmonics;
    let internalAmplitude = 1, internalAmplitudeTimbre = 1;
    if (engineIndex === 15) {
      internalAmplitude = f(2 - f(p.harmonics * 6));
      internalAmplitude = internalAmplitude < 0 ? 0 : internalAmplitude > 1 ? 1 : internalAmplitude;
      e.prosodyAmount = !m.triggerPatched || m.frequencyPatched ? 0 : patch.frequencyModulationAmount;
      e.speed = !m.triggerPatched || m.morphPatched ? 0 : patch.morphModulationAmount;
    } else if (engineIndex === 7) {
      if (m.triggerPatched && !m.timbrePatched) {
        internalAmplitudeTimbre = 0;
        e.envelopeShape = patch.timbreModulationAmount;   // setEnvelopeShape
      } else e.envelopeShape = NO_ENVELOPE;
    }
    const envelope = this.decayEnvelope.value;
    MOD[0] = f(patch.note + note); MOD[1] = patch.frequencyModulationAmount; MOD[3] = -119; MOD[4] = 120;
    MOD[2] = m.frequencyPatched ? m.frequency : useInternalEnvelope ? f(f(f(internalAmplitude * envelope) * envelope) * 48) : 1;
    modulate(); p.note = MOD[0];
    MOD[0] = patch.timbre; MOD[1] = patch.timbreModulationAmount; MOD[3] = 0; MOD[4] = 1;
    MOD[2] = m.timbrePatched ? m.timbre : useInternalEnvelope ? f(internalAmplitudeTimbre * envelope) : 0;
    modulate(); p.timbre = MOD[0];
    MOD[0] = patch.morph; MOD[1] = patch.morphModulationAmount; MOD[3] = 0; MOD[4] = 1;
    MOD[2] = m.morphPatched ? m.morph : useInternalEnvelope ? f(internalAmplitude * envelope) : 0;
    modulate(); p.morph = MOD[0];

    const outBlock = this.outViews[size], auxBlock = this.auxViews[size];
    const alreadyEnveloped = e.render(p, outBlock, auxBlock, pp.alreadyEnveloped);
    const lpgBypass = alreadyEnveloped || (!m.levelPatched && !m.triggerPatched);
    if (!lpgBypass) {
      const hf = patch.lpgColour;
      STM[0] = f(f(-72 * patch.decay) + f(12 * hf)); semitonesToRatioCore();
      const decayTail = f(f(f(0.005) * STM[0]) - shortDecay);
      const env = this.lpgEnvelope;   // processLp and processPing written out (#2744)
      let level = compressedLevel;
      if (!m.levelPatched) {
        STM[0] = p.note; noteToFrequencyCore();
        const attack = f(f(STM[0] * BLOCK_SIZE) * 2);
        if (env.rampUp) {
          env.vactrolState = f(env.vactrolState + attack);
          if (env.vactrolState >= 1) { env.vactrolState = 1; env.rampUp = false; }
        }
        level = env.rampUp ? env.vactrolState : 0;
      }
      const vs = env.vactrolState, error = f(level - vs), vs2 = f(vs * vs), vs4 = f(vs2 * vs2), tail = f(1 - vs), tail2 = f(tail * tail);
      const coefficient = error > 0 ? f(0.6) : f(shortDecay + f(f(1 - vs4) * decayTail));
      env.vactrolState = f(vs + f(coefficient * error));
      env.gain = env.vactrolState;
      env.frequency = f(f(f(0.003) + f(f(0.3) * vs4)) + f(hf * f(0.04)));
      env.hfBleed = f(f(f(tail2 + f(f(1 - tail2) * hf)) * hf) * hf);
    } else this.lpgEnvelope.init();
    const l = this.lpgEnvelope;
    let r = this.outPost.inputs;
    r[0] = pp.outGain; r[1] = l.gain; r[2] = l.frequency; r[3] = l.hfBleed;
    this.outPost.run(lpgBypass, outBlock, output);
    r = this.auxPost.inputs;
    r[0] = pp.auxGain; r[1] = l.gain; r[2] = l.frequency; r[3] = l.hfBleed;
    this.auxPost.run(lpgBypass, auxBlock, aux);
  }
}
