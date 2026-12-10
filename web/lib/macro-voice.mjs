// Twin of src/Ample.Audio/Mutable/Plaits/Voice.cs (Plaits by Emilie Gillet, MIT; ported for the macro block): the voice of the module, 24 engines,
// the trigger delay, the decay and LPG envelopes and the 16-bit outputs.
import { f, trunc, constrain, clip16, semitonesToRatio, HysteresisQuantizer2, DelayLine, Limiter } from './macro-stmlib.mjs';
import { noteToFrequency, LpgEnvelope, DecayEnvelope, LowPassGate, BLOCK_SIZE, MAX_BLOCK_SIZE } from './macro-oscillators.mjs';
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
  constructor() { this.limiter = new Limiter(); this.lpg = new LowPassGate(); }
  init() { this.lpg.init(); this.reset(); }
  reset() { this.limiter.init(); }
  process(gain, bypassLpg, lpgGain, lpgFrequency, lpgHfBleed, input, output) {
    if (gain < 0) this.limiter.process(-gain, input);
    const postGain = f((gain < 0 ? 1 : gain) * -32767);
    if (!bypassLpg) this.lpg.processTo(f(postGain * lpgGain), lpgFrequency, lpgHfBleed, input, output);
    else for (let i = 0; i < input.length; i++) output[i] = clip16(1 + trunc(f(input[i] * postGain)));
  }
}

function applyModulations(base, amount, useExternal, external, useInternalEnvelope, envelope, defaultInternal, min, max) {
  let value = base;
  amount = f(amount * Math.max(f(Math.abs(amount) - f(0.05)), f(0.05)));
  amount = f(amount * f(1.05));
  const modulation = useExternal ? external : useInternalEnvelope ? envelope : defaultInternal;
  value = f(value + f(amount * modulation));
  return constrain(value, min, max);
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
    this.triggerDelay.write(m.trigger);
    const triggerValue = this.triggerDelay.readI(TRIGGER_DELAY);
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

    const engineIndex = this.engineQuantizer.process(this.engineCv, patch.engine);
    const e = this.getEngine(engineIndex);
    if (engineIndex !== this.previousEngineIndex) {
      const data = (this.userData ? this.userData(engineIndex) : null) ?? (engineIndex >= 2 && engineIndex <= 4 ? tables().fmPatches[engineIndex - 2] : null);
      e.loadUserData(data);
      e.reset();
      this.outPost.reset();
      this.previousEngineIndex = engineIndex;
    }
    const p = { trigger: 0, note: 0, timbre: 0, morph: 0, harmonics: 0, accent: 0 };
    const risingEdge = this.triggerState && !previousTriggerState;
    const note = f(f(m.note + this.previousNote) * 0.5);
    this.previousNote = m.note;
    const pp = e.postProcessing;
    p.trigger = m.triggerPatched ? (risingEdge ? T_RISING : T_LOW) | (this.triggerState ? T_HIGH : T_LOW) : T_UNPATCHED;
    const shortDecay = f(f(0.05) * semitonesToRatio(f(-96 * patch.decay)));
    this.decayEnvelope.process(f(shortDecay * 2));
    let compressedLevel = f(f(f(1.3) * m.level) / f(f(0.3) + Math.abs(m.level)));
    compressedLevel = constrain(compressedLevel, 0, 1);
    p.accent = m.levelPatched ? compressedLevel : f(0.8);
    const useInternalEnvelope = m.triggerPatched;

    p.harmonics = constrain(f(patch.harmonics + m.harmonics), 0, 1);
    let internalAmplitude = 1, internalAmplitudeTimbre = 1;
    if (engineIndex === 15) {
      internalAmplitude = constrain(f(2 - f(p.harmonics * 6)), 0, 1);
      e.prosodyAmount = !m.triggerPatched || m.frequencyPatched ? 0 : patch.frequencyModulationAmount;
      e.speed = !m.triggerPatched || m.morphPatched ? 0 : patch.morphModulationAmount;
    } else if (engineIndex === 7) {
      if (m.triggerPatched && !m.timbrePatched) {
        internalAmplitudeTimbre = 0;
        e.setEnvelopeShape(patch.timbreModulationAmount);
      } else e.setEnvelopeShape(NO_ENVELOPE);
    }
    const envelope = this.decayEnvelope.value;
    p.note = applyModulations(f(patch.note + note), patch.frequencyModulationAmount, m.frequencyPatched, m.frequency, useInternalEnvelope,
      f(f(f(internalAmplitude * envelope) * envelope) * 48), 1, -119, 120);
    p.timbre = applyModulations(patch.timbre, patch.timbreModulationAmount, m.timbrePatched, m.timbre, useInternalEnvelope,
      f(internalAmplitudeTimbre * envelope), 0, 0, 1);
    p.morph = applyModulations(patch.morph, patch.morphModulationAmount, m.morphPatched, m.morph, useInternalEnvelope,
      f(internalAmplitude * envelope), 0, 0, 1);

    const outBlock = this.outBuffer.subarray(0, size), auxBlock = this.auxBuffer.subarray(0, size);
    const alreadyEnveloped = e.render(p, outBlock, auxBlock, pp.alreadyEnveloped);
    const lpgBypass = alreadyEnveloped || (!m.levelPatched && !m.triggerPatched);
    if (!lpgBypass) {
      const hf = patch.lpgColour;
      const decayTail = f(f(f(0.005) * semitonesToRatio(f(f(-72 * patch.decay) + f(12 * hf)))) - shortDecay);
      if (m.levelPatched) this.lpgEnvelope.processLp(compressedLevel, shortDecay, decayTail, hf);
      else {
        const attack = f(f(noteToFrequency(p.note) * BLOCK_SIZE) * 2);
        this.lpgEnvelope.processPing(attack, shortDecay, decayTail, hf);
      }
    } else this.lpgEnvelope.init();
    const l = this.lpgEnvelope;
    this.outPost.process(pp.outGain, lpgBypass, l.gain, l.frequency, l.hfBleed, outBlock, output);
    this.auxPost.process(pp.auxGain, lpgBypass, l.gain, l.frequency, l.hfBleed, auxBlock, aux);
  }
}
