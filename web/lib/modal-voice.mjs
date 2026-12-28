// Twin of src/Ample.Audio/Mutable/Elements/ElementsVoice.cs and ElementsPart.cs (Elements by Emilie Gillet, MIT): one voice (envelope, exciters,
// tube, diffuser, resonator or strings) and the part (voices, mixdown, pre-clipping, panic meter, reverb). Float32 steps as the C# code.
import { f, DcBlocker, softLimitBlock, STM, semitonesToRatioCore } from './macro-stmlib.mjs';
import { exp } from './deterministic-math.mjs';
import * as T from './modal-tables.mjs';
import { Envelope, Exciter, Tube, RISING, FALLING, GATE, FLOW, GRANULAR, SAMPLE_PLAYER, PARTICLES, NOISE } from './modal-exciter.mjs';
import { Resonator, KarplusString } from './modal-resonator.mjs';
import { Diffuser, Reverb } from './modal-fx.mjs';
import { OminousVoice } from './modal-ominous.mjs';
// the whole buffer when a block fills it (every block but a last short one): no new view per block on the audio thread
const fit = (buffer, size) => (size === buffer.length ? buffer : buffer.subarray(0, size));

export const MODAL = 0, STRING = 1, STRINGS = 2, OMINOUS = 3;
export const SAMPLE_RATE = 32000, BLOCK_SIZE = 16;
const N_STRINGS = 5;
const CHORDS = [
  [0, -12, 0, 0.01, 12], [0, -12, 3, 7, 10], [0, -12, 3, 7, 12], [0, -12, 3, 7, 14], [0, -12, 3, 7, 17], [0, -12, 7, 12, 19],
  [0, -12, 4, 7, 17], [0, -12, 4, 7, 14], [0, -12, 4, 7, 12], [0, -12, 4, 7, 11], [0, -12, 5, 7, 12],
].map((c) => c.map(f));
const SPEAK_GAIN = 15;
const SPEAK_DECAY = f(exp(-1.0 / (0.06 * SAMPLE_RATE)));

/** The patch of the module (ElementsPatch): every knob 0..1 (space 0..2). */
export const makePatch = () => ({
  exciterEnvelopeShape: 0, exciterBowLevel: 0, exciterBowTimbre: 0, exciterBlowLevel: 0, exciterBlowMeta: 0, exciterBlowTimbre: 0,
  exciterStrikeLevel: 0, exciterStrikeMeta: 0, exciterStrikeTimbre: 0, exciterSignature: 0, resonatorGeometry: 0, resonatorBrightness: 0,
  resonatorDamping: 0, resonatorPosition: 0, resonatorModulationFrequency: 0, resonatorModulationOffset: 0, reverbDiffusion: 0, reverbLp: 0,
  space: 0, bowSpeak: 0,
});

export class Voice {
  constructor(random, steadyBow = false) {
    this.envelope = new Envelope(); this.tube = new Tube();
    this.bow = new Exciter(random); this.blow = new Exciter(random); this.strike = new Exciter(random);
    this.diffuser = new Diffuser(); this.resonator = new Resonator(steadyBow);
    this.strings = Array.from({ length: N_STRINGS }, () => new KarplusString(random));
    this.dcBlocker = new DcBlocker();
    this.bowBuffer = new Float32Array(BLOCK_SIZE); this.bowStrength = new Float32Array(BLOCK_SIZE);
    this.blowBuffer = new Float32Array(BLOCK_SIZE); this.strikeBuffer = new Float32Array(BLOCK_SIZE);
    this.inputs = new Float64Array(2);   // [frequency, strength] of the block: numbers into a call that is not inlined go in boxes (#2744)
  }
  init() {
    this.speak = 0;
    this.envelope.init(); this.bow.init(); this.blow.init(); this.strike.init(); this.diffuser.init(); this.tube.init();
    this.resetResonator();
    this.bow.model = FLOW; this.bow.parameter = f(0.7); this.bow.timbre = 0.5;
    this.blow.model = GRANULAR;
    this.envelope.setAdsr(0.5, 0.5, 0.5, 0.5);
    this.previousGate = false; this.strength = 0; this.exciterLevel = 0; this.envelopeValue = 0; this.chordIndex = 0; this.model = MODAL;
  }
  resetResonator() {
    this.resonator.init();
    for (const s of this.strings) s.init(true);
    this.dcBlocker.init(f(1 - f(10 / SAMPLE_RATE)));
    this.resonator.setResolution(52);
  }
  gateFlags(gateIn, retrigger) {
    let flags = 0;
    if (gateIn) {
      if (!this.previousGate || retrigger) flags |= RISING;
      flags |= GATE;
    } else if (this.previousGate) flags = FALLING;
    this.previousGate = gateIn;
    return flags;
  }
  process(patch, frequency, strengthIn, gateIn, retrigger, blowIn, strikeIn, raw, center, sides) {
    this.inputs[0] = frequency; this.inputs[1] = strengthIn;
    this.run(patch, gateIn, retrigger, blowIn, strikeIn, raw, center, sides);
  }
  // process with the frequency and the strength in this.inputs; setAdsr, setMeta and the envelope's return written so no number goes into or out of a
  // call (#2744), the same float steps
  run(patch, gateIn, retrigger, blowIn, strikeIn, raw, center, sides) {
    const frequency = this.inputs[0];
    let strengthIn = this.inputs[1];
    const size = raw.length;
    const flags = this.gateFlags(gateIn, retrigger);
    if (flags & RISING) this.speak = 1;
    let envelopeGain = 1;
    const shape = patch.exciterEnvelopeShape;
    const envelope = this.envelope, time = envelope.time;
    envelope.setAdsr(0, 0, 0, 0);   // the segments and shapes of an ADSR; its times and sustain written below
    if (shape < f(0.4)) {
      const a = f(f(shape * f(0.75)) + f(0.15)), dr = f(a * f(1.8));
      time[0] = a; time[1] = dr; envelope.level[2] = 0; time[2] = dr;
      envelopeGain = f(5 - f(shape * 10));
    } else if (shape < f(0.6)) {
      time[0] = f(0.45); time[1] = f(0.81); envelope.level[2] = f(f(shape - f(0.4)) * 5); time[2] = f(0.81);
    } else {
      const a = f(f(f(1 - shape) * f(0.75)) + f(0.15)), dr = f(a * f(1.8));
      time[0] = a; time[1] = dr; envelope.level[2] = 1; time[2] = dr;
    }
    envelope.step(flags);
    const newEnvelopeValue = f(envelope.value * envelopeGain);
    const envelopeIncrement = f(f(newEnvelopeValue - this.envelopeValue) / size);
    const brightnessFactor = f(f(0.4) + f(f(0.6) * patch.resonatorBrightness));
    this.bow.timbre = f(patch.exciterBowTimbre * brightnessFactor);
    this.blow.parameter = patch.exciterBlowMeta;
    this.blow.timbre = patch.exciterBlowTimbre;
    this.blow.signature = patch.exciterSignature;
    const strikeMeta = patch.exciterStrikeMeta;
    {   // strike.setMeta(meta, SAMPLE_PLAYER, PARTICLES)
      const meta = f((strikeMeta <= f(0.4) ? f(strikeMeta * f(0.625)) : f(f(strikeMeta * 1.25) - 0.25)) * (PARTICLES - SAMPLE_PLAYER + 1));
      const integral = meta !== meta ? 0 : meta >= 2147483647 ? 2147483647 : meta <= -2147483648 ? -2147483648 : Math.trunc(meta);
      this.strike.parameter = f(meta - integral);
      this.strike.model = Math.min(SAMPLE_PLAYER + integral, NOISE);
    }
    this.strike.timbre = patch.exciterStrikeTimbre;
    this.strike.signature = patch.exciterSignature;
    const bowOut = fit(this.bowBuffer, size), bowStrength = fit(this.bowStrength, size);
    const blowOut = fit(this.blowBuffer, size), strikeOut = fit(this.strikeBuffer, size);
    this.bow.process(flags, bowOut);
    let blowLevel = f(patch.exciterBlowLevel * 1.5);
    const tubeLevel = blowLevel > 1 ? f(f(blowLevel - 1) * 2) : 0;
    blowLevel = blowLevel < 1 ? f(blowLevel * f(0.4)) : f(0.4);
    this.blow.process(flags, blowOut);
    const tube = this.tube.inputs;
    tube[0] = frequency; tube[1] = newEnvelopeValue; tube[2] = patch.resonatorDamping; tube[3] = tubeLevel; tube[4] = f(tubeLevel * 0.5);
    this.tube.run(blowOut);
    for (let i = 0; i < size; i++) blowOut[i] = f(f(blowOut[i] * blowLevel) + blowIn[i]);
    this.diffuser.process(blowOut);
    this.strike.process(flags, strikeOut);
    let strikeLevel = f(patch.exciterStrikeLevel * 1.25);
    const strikeBleed = strikeLevel > 1 ? f(f(strikeLevel - 1) * 2) : 0;
    strikeLevel = strikeLevel < 1 ? strikeLevel : 1;
    strikeLevel = f(strikeLevel * 1.5);
    strengthIn = f(strengthIn * 256);
    const strengthIncrement = f(f(strengthIn - this.strength) / size);
    const speakAmount = f(SPEAK_GAIN * patch.bowSpeak);
    for (let i = 0; i < size; i++) {
      this.strength = f(this.strength + strengthIncrement);
      this.envelopeValue = f(this.envelopeValue + envelopeIncrement);
      let inputSample = 0;
      let e = this.envelopeValue;
      // toInt written out (a number into a call that is not inlined is a box, #2744)
      const strengthLut = this.strength;
      const strengthIntegral = strengthLut !== strengthLut ? 0 : strengthLut >= 2147483647 ? 2147483647
        : strengthLut <= -2147483648 ? -2147483648 : Math.trunc(strengthLut);
      const strengthFractional = f(strengthLut - strengthIntegral), fine = f(256 * strengthFractional);
      const fineIndex = fine !== fine ? 0 : fine >= 2147483647 ? 2147483647 : fine <= -2147483648 ? -2147483648 : Math.trunc(fine);
      const accent = f(T.accentGainCoarse[strengthIntegral] * T.accentGainFine[fineIndex]);
      bowStrength[i] = f(e * patch.exciterBowLevel);
      strikeOut[i] = f(strikeOut[i] * accent);
      e = f(e * accent);
      const bowPart = f(f(f(f(bowOut[i] * bowStrength[i]) * f(0.125)) * accent) * f(1 + f(speakAmount * this.speak)));
      inputSample = f(inputSample + bowPart);
      this.speak = f(this.speak * SPEAK_DECAY);
      inputSample = f(inputSample + f(blowOut[i] * e));
      inputSample = f(inputSample + f(strikeOut[i] * strikeLevel));
      inputSample = f(inputSample + strikeIn[i]);
      raw[i] = f(inputSample * 0.5);
    }
    for (let i = 0; i < size; i++) {
      const error = f(f(raw[i] * raw[i]) - this.exciterLevel);
      this.exciterLevel = f(this.exciterLevel + f(error * (error > 0 ? 0.5 : f(0.001))));
    }
    let damping = patch.resonatorDamping;
    damping = f(damping - f(f(this.strike.damping * strikeLevel) * 0.125));
    damping = f(damping - f(f(f(1 - bowStrength[0]) * patch.exciterBowLevel) * 0.0625));
    if (damping <= 0) damping = 0;
    if (this.model === MODAL) {
      const r = this.resonator;
      r.frequency = frequency; r.geometry = patch.resonatorGeometry; r.brightness = patch.resonatorBrightness; r.position = patch.resonatorPosition;
      r.damping = damping; r.modulationFrequency = patch.resonatorModulationFrequency; r.modulationOffset = patch.resonatorModulationOffset;
      r.process(bowStrength, raw, center, sides);
    } else {
      const notes = this.model === STRING ? 1 : N_STRINGS;
      const normalization = f(1 / notes);
      this.dcBlocker.process(raw);
      for (let i = 0; i < size; i++) raw[i] = f(raw[i] * normalization);
      const chord = f(patch.resonatorGeometry * 10);
      const hysteresis = chord > this.chordIndex ? f(-0.1) : f(0.1);
      const nearest = f(f(chord + hysteresis) + 0.5);   // toInt(nearest) written out
      const index = Math.min(10, Math.max(0, nearest !== nearest ? 0 : nearest >= 2147483647 ? 2147483647 : nearest <= -2147483648 ? -2147483648 : Math.trunc(nearest)));
      this.chordIndex = index;
      center.fill(0); sides.fill(0);
      for (let i = 0; i < notes; i++) {
        const s = this.strings[i];
        STM[0] = CHORDS[index][i]; semitonesToRatioCore();   // semitonesToRatio and setDispersion written so no number is boxed (#2744)
        s.frequency = f(frequency * STM[0]);
        s.brightness = patch.resonatorBrightness; s.position = patch.resonatorPosition; s.damping = damping;
        const b = patch.resonatorBrightness, v = notes === 1 ? patch.resonatorGeometry : (b < 0.5 ? 0 : f(f(b - 0.5) * f(-0.4)));
        s.dispersion = v < f(0.24) ? f(f(v - f(0.24)) * f(4.166)) : (v > f(0.26) ? f(f(v - f(0.26)) * f(1.35135)) : 0);
        s.process(raw, center, sides);
      }
      for (let i = 0; i < size; i++) {
        const left = center[i], right = sides[i];
        center[i] = f(left - right);
        sides[i] = f(left + right);
      }
    }
    for (let i = 0; i < size; i++) center[i] = f(center[i] + f(strikeBleed * strikeOut[i]));
  }
}

/** The midi pitch as a frequency in cycles per sample at 32 kHz (ElementsPart.Frequency). */
export function frequencyOf(midiPitch) { STM[0] = midiPitch; frequencyCore(); return STM[0]; }

/** frequencyOf(STM[0]), into STM[0]. */
function frequencyCore() {
  const x = f(f(STM[0] + 48) * 256);
  let pitch = (x !== x ? 0 : x >= 2147483647 ? 2147483647 : x <= -2147483648 ? -2147483648 : Math.trunc(x));
  pitch = Math.min(65535, Math.max(0, pitch));
  STM[0] = f(T.midiToFHigh[pitch >> 8] * T.midiToFLow[pitch & 0xff]);
}

export class Part {
  constructor(voiceCount, random, steadyBow = false) {
    this.voices = Array.from({ length: voiceCount }, () => new Voice(random, steadyBow));
    this.ominous = Array.from({ length: voiceCount }, () => new OminousVoice());
    this.voicePeak = new Float32Array(voiceCount);
    this.silence = new Float32Array(BLOCK_SIZE);
    this.reverb = new Reverb();
    this.rawBuffer = new Float32Array(BLOCK_SIZE); this.centerBuffer = new Float32Array(BLOCK_SIZE); this.sidesBuffer = new Float32Array(BLOCK_SIZE);
    this.patch = makePatch();
    this.panic = false; this.easterEgg = false; this.resonatorLevel = 0;
  }
  init(model) {
    const p = this.patch;
    Object.assign(p, {
      exciterEnvelopeShape: 1, exciterBowLevel: 0, exciterBowTimbre: 0.5, exciterBlowLevel: 0, exciterBlowMeta: 0.5, exciterBlowTimbre: 0.5,
      exciterStrikeLevel: f(0.8), exciterStrikeMeta: 0.5, exciterStrikeTimbre: 0.5, exciterSignature: 0, resonatorGeometry: f(0.2),
      resonatorBrightness: 0.5, resonatorDamping: 0.25, resonatorPosition: f(0.3), resonatorModulationFrequency: f(0.5 / SAMPLE_RATE),
      resonatorModulationOffset: f(0.1), reverbDiffusion: 0.625, reverbLp: f(0.7), space: 0.5,
    });
    for (const v of this.voices) { v.init(); v.model = model === OMINOUS ? MODAL : model; }
    for (const v of this.ominous) v.init();
    this.easterEgg = model === OMINOUS;
    this.reverb.init();
    this.resonatorLevel = 0;
    this.panic = false;
  }
  /** Part::Seed with the words of a serial number. */
  seed(words) {
    let signature = 0xf0cacc1a;
    for (const word of words) {
      signature = (signature ^ word) >>> 0;
      signature = (Math.imul(signature, 1664525) + 1013904223) >>> 0;
    }
    const next = () => { const x = f((signature & 7) / 8); signature >>>= 3; return x; };
    const p = this.patch;
    p.resonatorModulationFrequency = f(f(f(0.4) + f(f(0.8) * next())) / SAMPLE_RATE);
    p.resonatorModulationOffset = f(f(0.05) + f(f(0.1) * next()));
    p.reverbDiffusion = f(f(0.55) + f(f(0.15) * next()));
    p.reverbLp = f(f(0.7) + f(f(0.2) * next()));
    p.exciterSignature = next();
  }
  isQuiet(voice) { return this.voicePeak[voice] < f(1e-6); }
  process(gates, notes, strengths, retriggers, asleep, modulation, activeVoice, blowIn, strikeIn, main, aux) {
    this.modulation = modulation;
    this.run(gates, notes, strengths, retriggers, asleep, activeVoice, blowIn, strikeIn, main, aux);
  }
  // process with the modulation in this.modulation (a number into a call that is not inlined goes in a box, #2744)
  run(gates, notes, strengths, retriggers, asleep, activeVoice, blowIn, strikeIn, main, aux) {
    const modulation = this.modulation;
    const size = main.length;
    if (this.panic) {
      for (const v of this.voices) v.resetResonator();
      this.resonatorLevel = 0;
      this.panic = false;
      aux.set(blowIn);
      main.set(strikeIn);
      return;
    }
    main.fill(0); aux.fill(0);
    const p = this.patch;
    let space = p.space >= 1 ? 1 : p.space;
    const rawGain = space <= f(0.05) ? 1 : (space <= f(0.1) ? f(2 - f(space * 20)) : 0);
    space = space >= f(0.1) ? f(space - f(0.1)) : 0;
    const spread = space <= f(0.7) ? space : f(0.7);
    const reverbAmount = space >= 0.5 ? f(1 * f(space - 0.5)) : 0;
    const reverbTime = f(f(0.35) + f(f(1.2) * reverbAmount));
    const raw = fit(this.rawBuffer, size), center = fit(this.centerBuffer, size), sides = fit(this.sidesBuffer, size);
    const silence = fit(this.silence, size);
    for (let v = 0; v < this.voices.length; v++) {
      this.voicePeak[v] = 0;
      if (asleep[v]) continue;
      const blow = v === activeVoice ? blowIn : silence, strike = v === activeVoice ? strikeIn : silence;
      const midiPitch = f(notes[v] + modulation);
      if (this.easterEgg) {
        const o = this.ominous[v];
        o.inputs[0] = midiPitch; o.inputs[1] = strengths[v];
        o.run(p, gates[v], retriggers[v], blow, strike, raw, center, sides);
      } else {
        const voice = this.voices[v];
        STM[0] = midiPitch; frequencyCore();   // frequencyOf(midiPitch), with no number into or out of a call (#2744)
        voice.inputs[0] = STM[0]; voice.inputs[1] = strengths[v];
        voice.run(p, gates[v], retriggers[v], blow, strike, raw, center, sides);
      }
      let peak = this.voicePeak[v];
      for (let j = 0; j < size; j++) {
        const side = f(sides[j] * spread), r = f(center[j] - side), l = f(center[j] + side);
        main[j] = f(main[j] + r);
        aux[j] = f(aux[j] + f(l + f(f(raw[j] - l) * rawGain)));
        peak = Math.max(peak, Math.max(Math.abs(raw[j]), Math.max(Math.abs(center[j]), Math.abs(sides[j]))));
      }
      this.voicePeak[v] = peak;
    }
    if (!this.easterEgg) { softLimitBlock(main, size); softLimitBlock(aux, size); }
    let level = this.resonatorLevel;
    for (let i = 0; i < size; i++) {
      const error = f(f(main[i] * main[i]) - level);
      level = f(level + f(error * (error > 0 ? f(0.05) : f(0.0005))));
    }
    this.resonatorLevel = level;
    if (level >= 200) this.panic = true;
    const r = this.reverb;
    r.amount = reverbAmount;
    r.diffusion = p.reverbDiffusion;
    if (p.space >= 1.75) { r.reverbTime = 1; r.inputGain = 0; r.lpValue = 1; }
    else { r.reverbTime = reverbTime; r.inputGain = f(0.2); r.lpValue = p.reverbLp; }
    r.process(main, aux);
  }
}
