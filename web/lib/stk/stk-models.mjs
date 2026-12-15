// Twin of PhysicalModels (src/Ample.Audio/Engine/PhysicalRenderer.cs and its group files) and of PhysicalPlayer.cs: the models of the physical block by
// name, and the player that turns notes into samples as the take and the Pulse twin do. The build, the vectors (physical-song.mjs) and the live
// AudioWorklet (physical-worklet.mjs) all play through PhysicalPlayer. No browser objects in here. @ample:physical
import { StkRandom, Voicer, frequencyOf, numberOf, percentOf } from './stk-core.mjs';
import { addPilot } from './stk-pilot.mjs';
import { addGroup1, FLUTE_PRESETS } from './stk-group1.mjs';
import { addGroup2 } from './stk-group2.mjs';
import { isAutomation } from '../automation-model.mjs';

/** { name: { make(text, rate, random), frequency?(text), velocityScale?(text), poly?(text, rate, random, voices) } } */
export const MODELS = {};
addPilot(MODELS);
addGroup1(MODELS);
addGroup2(MODELS);

export const DEFAULT_MODEL = 'clarinet', MAX_VOICES = 16;

/** PhysicalRenderer.Knobs.Of: the options every model reads. */
export function knobsOf(text) {
  const pressure = text('pressure'), model = text('model');
  return {
    model: Object.hasOwn(MODELS, model) ? model : DEFAULT_MODEL,
    voices: Math.trunc(Math.min(MAX_VOICES, Math.max(1, numberOf(text('voices'), model === 'flute' && Object.hasOwn(FLUTE_PRESETS, text('preset')) ? 1 : 8)))),
    release: percentOf(text, 'release', 50),
    pressure: pressure === '' || pressure === 'velocity' || isAutomation(pressure) ? null : percentOf(text, 'pressure', 85),
  };
}

/** PhysicalRenderer.SeedOf: the seed of the generator for a render seed (a BigInt, 0 is 1). */
export const seedOf = (seed) => {
  const s = BigInt.asUintN(64, BigInt(seed));
  return s === 0n ? 1 : Number(BigInt.asUintN(32, s ^ (s >> 32n)));
};

/** The voices of a model: its own hand-out (guitar) or STK's Voicer of `voices` instruments. */
export function voicerOf(model, text, rate, random, count) {
  if (model.poly) return model.poly(text, rate, random, count);
  const voices = [];
  for (let v = 0; v < count; v++) voices.push(model.make(text, rate, random));
  return new Voicer(voices, rate);
}

// Math.Round(x, MidpointRounding.AwayFromZero), then FixedAudio.Clip
function roundClip(x) {
  let r = Math.trunc(x);
  if (Math.abs(x - r) >= 0.5) r += Math.sign(x);
  return Math.min(32767, Math.max(-32768, r));
}

/**
 * The physical block sample by sample (PhysicalPlayer.cs): notes { start, held, pitch, velocity } in samples of the take, a breath curve in percent per
 * sample or null, the gain applied to every sample. At one sample a note-off comes before a note-on. Live notes play on the same voices.
 */
export class PhysicalPlayer {
  constructor(knobs, text, notes, rate, seed, length, pressure, gain) {
    this.knobs = knobs;
    const model = MODELS[knobs.model];
    this.voicer = voicerOf(model, text, rate, new StkRandom(seedOf(seed)), knobs.voices);
    const f = model.frequency ? model.frequency(text) : null;
    this.hasFixedFrequency = f !== null;
    this.fixedFrequency = f ?? 0;
    this.velocityScale = model.velocityScale ? model.velocityScale(text) : 1.0;
    this.gain = gain;
    this.length = length;
    this.notes = notes;
    this.pressure = pressure;
    this.tags = new Array(notes.length).fill(0);
    this.liveTags = new Array(128).fill(-1);
    this.live = [];
    this.position = 0;
    this.out = 0;
    this.nextEvent = 0;
    const events = [];
    for (let n = 0; n < notes.length; n++) {
      const start = Math.max(0, notes[n].start);
      if (start >= length) continue;
      events.push([start, 1, n]);
      events.push([Math.max(start + 1, notes[n].start + Math.max(1, notes[n].held)), 0, n]);
    }
    events.sort((a, b) => (a[0] !== b[0] ? a[0] - b[0] : a[1] !== b[1] ? a[1] - b[1] : a[2] - b[2]));
    this.eventAt = Float64Array.from(events, (e) => e[0]);
    this.eventNote = Int32Array.from(events, (e) => (e[1] ? e[2] : ~e[2]));
  }

  /** Plays the next sample, as a double (the gain applied). */
  next() { this.run(); return this.out; }

  /** Plays the next sample into this.out (the sample path: no number returned, so none is boxed per sample, #2744). */
  run() {
    const i = this.position++, v = this.voicer;
    while (this.nextEvent < this.eventAt.length && this.eventAt[this.nextEvent] === i) {
      const id = this.eventNote[this.nextEvent++];
      if (id < 0) { v.noteOff(this.tags[~id], this.knobs.release * 128); continue; }
      const note = this.notes[id];
      this.tags[id] = this.start(note.pitch, note.velocity);
    }
    if (this.pressure !== null && i < this.pressure.length) {
      for (let k = 0; k < v.count; k++) {
        const voice = v.isHeld(k) ? v.voice(k) : null;
        if (voice && voice.breath) voice.setPressure(this.pressure[i] / 100.0);
      }
    }
    v.run();
    this.out = v.out * this.gain;
  }

  /** The next sample as the engine's integer, as the take writes it. */
  nextSample() { this.run(); return roundClip(this.out); }

  /** Plays a live note now (taken at the next takeLive); fine is in cents (the browser only, the C# twin has no fine for a live note). */
  liveNoteOn(pitch, velocity, fine = 0) { this.live.push([Math.min(127, Math.max(0, Math.round(pitch))), Math.min(127, Math.max(1, velocity)), fine]); }

  /** Lets go of a live note. */
  liveNoteOff(pitch) { this.live.push([Math.min(127, Math.max(0, Math.round(pitch))), 0, 0]); }

  /** Lets go of every live note. */
  allOff() { for (let p = 0; p < 128; p++) if (this.liveTags[p] >= 0) this.liveNoteOff(p); }

  /** Takes the live notes asked for since the last call (before a buffer). */
  takeLive() {
    for (const [pitch, velocity, fine] of this.live) {
      if (this.liveTags[pitch] >= 0) { this.voicer.noteOff(this.liveTags[pitch], this.knobs.release * 128); this.liveTags[pitch] = -1; }
      if (velocity > 0) this.liveTags[pitch] = this.start(pitch + ((fine || 0) / 100), velocity);
    }
    this.live.length = 0;
  }

  start(pitch, velocity) {
    const v = Math.min(127, Math.max(1, velocity)) * this.velocityScale;
    const tag = this.hasFixedFrequency ? this.voicer.noteOn(pitch, this.fixedFrequency, v) : this.voicer.noteOn(pitch, frequencyOf(pitch), v);
    if (this.knobs.pressure !== null) {
      const voice = this.voicer.voice(this.voiceOf(tag));
      if (voice && voice.breath) voice.startBlowing(this.knobs.pressure, v / 128.0 * 0.005);
    }
    return tag;
  }

  voiceOf(tag) {
    for (let k = 0; k < this.voicer.count; k++) if (this.voicer.tag(k) === tag) return k;
    return 0;
  }
}
