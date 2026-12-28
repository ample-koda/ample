// Twin of src/Ample.Audio/Engine/ModalRenderer.cs: the modal block (Elements by Emilie Gillet, MIT) played by notes. The module runs at 32 kHz in
// blocks of 16 samples; the shared windowed-sinc resampler (mutable-resampler.mjs) takes it to the take's rate. Float32 steps as the C# code, so
// the same bits.
import { f, StmRandom, softLimitHalf } from './macro-stmlib.mjs';
import { Part, MODAL, STRING, STRINGS, OMINOUS, SAMPLE_RATE, BLOCK_SIZE } from './modal-voice.mjs';
import { toInt } from './modal-exciter.mjs';
import { resample, HALF_WIDTH } from './mutable-resampler.mjs';
import { exp10, sin, cos } from './deterministic-math.mjs';
import { SOUND_LEGACY } from './sound-words.mjs';

export { loadNodeSamples, setSamples } from './modal-exciter.mjs';
export const MODULE_RATE = SAMPLE_RATE;
export const MODELS = ['modal', 'string', 'strings', 'ominous'];
const MAX_VOICES = 8;
/** ModalRenderer.SleepBlocks: blocks of quiet after the gate before a voice stops being computed. */
export const SLEEP_BLOCKS = 2000;

// double.TryParse with NumberStyles.Float and the invariant culture, after a unit is cut (ModalRenderer.Number)
function number(text, fallback) {
  let t = String(text ?? '').trim();
  for (const unit of ['dB', '%', 'Hz']) {
    if (t.endsWith(unit)) { t = t.slice(0, -unit.length).trim(); break; }
  }
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(t)) return fallback;
  const value = Number(t);
  return Number.isFinite(value) ? value : fallback;
}
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/** The knobs with nothing written (Knobs.Default): the patch the module starts with. */
export const DEFAULT_KNOBS = Object.freeze({
  model: MODAL, voices: 1, legato: false, velocity: 1, contour: 1, bow: 0, bowTimbre: 0.5, blow: 0, flow: 0.5, blowTimbre: 0.5, strike: f(0.8),
  mallet: 0.5, strikeTimbre: 0.5, geometry: f(0.2), brightness: 0.5, damping: 0.25, position: f(0.3), space: 0.5, fm: 0, serial: 0, bowSpeak: 0,
  lowCut: 0, steadyBow: true,
});

/** Knobs.Of: the knobs of a block from `text(name)` (the written value or the template default), clamped as the module clamps its knobs. */
export function knobsOf(text) {
  const p = (name, fallback, max) => f(clamp(number(text(name), f(fallback) * 100.0) / 100.0, 0.0, f(max)));
  const model = MODELS.indexOf(text('model'));
  return {
    model: model >= 0 ? model : MODAL,
    voices: Math.trunc(clamp(number(text('voices'), 1), 1, MAX_VOICES)),
    legato: text('legato') === 'on',
    velocity: p('velocity', 1, 1), contour: p('contour', 1, 1),
    bow: p('bow', 0, 1), bowTimbre: p('bow-timbre', 0.5, 0.9995),
    blow: p('blow', 0, 1), flow: p('flow', 0.5, 0.9995), blowTimbre: p('blow-timbre', 0.5, 0.9995),
    strike: p('strike', 0.8, 1), mallet: p('mallet', 0.5, 0.9995), strikeTimbre: p('strike-timbre', 0.5, 0.995),
    geometry: p('geometry', 0.2, 0.9995), brightness: p('brightness', 0.5, 0.9995), damping: p('damping', 0.25, 0.9995),
    position: p('position', 0.3, 0.9995), space: p('space', 0.5, 2.0),
    fm: f(clamp(number(text('fm'), 0) / 100.0, -1.0, 1.0)),
    bowSpeak: p('bow-speak', 0, 1),
    steadyBow: text('bow-loop') !== SOUND_LEGACY,
    lowCut: clamp(number(text('low-cut'), 0), 0, 200),
    serial: clamp(Math.floor(number(text('serial'), 0)), 0, 4294967295),
  };
}

/** The strength (0..1) of a velocity: 0.5 (the accent's unity gain) moved toward velocity / 127 by the velocity knob. */
export const strengthOf = (velocity, amount) => f(0.5 + f(amount * f(f(clamp(velocity, 1, 127) / 127) - 0.5)));

/** The number of 32 kHz samples to render for a take of `length` samples (with the resampler's look-ahead). */
export const moduleLength = (length, rate) => Math.floor((length * 32000) / rate) + HALF_WIDTH + 2 + BLOCK_SIZE;

/** An input (mono floats at `rate`) taken to the module's 32 kHz, `length` samples long (ModalRenderer.ToModuleRate). */
export function toModuleRate(mono, rate, length) {
  const module = new Float32Array(length);
  resample(mono, rate, module, SAMPLE_RATE);
  return module;
}

/** An input of the block as the build reads it: { left, right?, rate } of 16-bit samples, mono (stereo: the mean), / 32768, at 32 kHz. */
export function inputOf(audio, length) {
  if (!audio) return null;
  const { left, right = null, rate } = audio;
  const mono = new Float32Array(left.length);
  for (let i = 0; i < mono.length; i++) mono[i] = f((right ? f((left[i] + right[i]) * 0.5) : left[i]) / 32768);
  return toModuleRate(mono, rate, length);
}

// the noise gate of the module's audio inputs: a level follower (fast up, slow down); below -80 dB the gain falls with the level
const GATE_THRESHOLD = f(0.0001), GATE_SCALE = f(1 / GATE_THRESHOLD);
function gate(input, start, block, state) {
  if (!input) return;
  let level = state.level;
  for (let i = 0; i < block.length; i++) {
    const sample = start + i < input.length ? input[start + i] : 0;
    const error = f(f(sample * sample) - level);
    level = f(level + f(error * (error > 0 ? f(0.1) : f(0.0001))));
    const gain = level <= GATE_THRESHOLD ? f(GATE_SCALE * level) : 1;
    block[i] = f(gain * sample);
  }
  state.level = level;
}

/**
 * The module as a stepper (ModalModule.cs): one block of 16 samples at 32 kHz per step(), the note events on the block grid, the voice cycling, the
 * gates of the audio inputs and the sleep of quiet voices. renderModule runs it from the first block to the last, the live twin (modal-stream.mjs) a
 * block at a time; knobs of the same shape can be turned between blocks (retune) and live notes join at the next block.
 */
export class ModalModule {
  constructor(k, notes, rate, seed, length, inputs = null) {
    this.k = k;
    this.notes = notes;
    this.length = length;
    this.blow = inputs?.blow ?? null;
    this.strike = inputs?.strike ?? null;
    this.fm = inputs?.fm ?? null;
    const random = new StmRandom();
    const s = BigInt.asUintN(64, BigInt(seed));
    random.seed(s === 0n ? 0x21 : Number(BigInt.asUintN(32, s ^ (s >> 32n))));
    this.part = new Part(k.voices, random, k.steadyBow);
    this.part.init(k.model);
    if (k.serial !== 0) this.part.seed([k.serial >>> 0]);
    this.setPatch();
    const block = BLOCK_SIZE, events = [];
    notes.forEach((note, n) => {
      const at = Math.max(0, note.start);
      const start = Math.floor(Math.floor((at * 32000) / rate) / block);
      const end = Math.max(start + 1, Math.floor(Math.floor(((at + Math.max(1, note.held)) * 32000) / rate) / block));
      if (start * block >= length) return;
      events.push({ block: start, on: true, id: n }, { block: end, on: false, id: n });
    });
    events.sort((a, b) => (a.block !== b.block ? a.block - b.block : a.on !== b.on ? (a.on ? 1 : -1) : a.id - b.id));
    this.events = events;
    const voices = k.voices;
    this.voices = voices;
    this.gates = new Array(voices).fill(false);
    this.retriggers = new Array(voices).fill(false);
    this.asleep = new Array(voices).fill(false);
    this.pitches = new Float32Array(voices).fill(69);
    this.strengths = new Float32Array(voices);
    this.playing = new Int32Array(voices).fill(-1);
    this.quiet = new Int32Array(voices);
    this.active = 0;
    this.e = 0;
    this.position = 0;
    this.live = [];
    this.main = new Float32Array(block);
    this.aux = new Float32Array(block);
    this.blowIn = new Float32Array(block);
    this.strikeIn = new Float32Array(block);
    this.modulation = 0;
    this.blowGate = { level: 0 };
    this.strikeGate = { level: 0 };
  }

  get done() { return this.position >= this.length; }

  /** Whether knobs `o` keep the module (the model, the voices, legato and the serial are the same). */
  sameShape(o) { const k = this.k; return o.model === k.model && o.voices === k.voices && o.legato === k.legato && o.serial === k.serial; }

  /** New knobs of the same shape from the next block on: the sounding voices hear them at once, as the module does. */
  retune(k) {
    if (!this.sameShape(k)) throw new Error('another model, voice count, legato or serial needs a new module');
    this.k = k;
    this.setPatch();
  }

  /** A module that has not run starts at the block of 32 kHz sample `start`; notes that began before it are not struck (a live start only). */
  startAt(start) {
    const block = Math.floor(Math.min(Math.max(0, start), this.length) / BLOCK_SIZE);
    while (this.e < this.events.length && this.events[this.e].block < block) this.e++;
    this.position = block * BLOCK_SIZE;
  }

  /** A live note (velocity 0 lets go of the pitch), struck at the next block. */
  liveNote(pitch, velocity) { this.live.push([pitch, velocity]); }

  setPatch() {
    const k = this.k;
    Object.assign(this.part.patch, {
      exciterEnvelopeShape: k.contour, exciterBowLevel: k.bow, exciterBowTimbre: k.bowTimbre, exciterBlowLevel: k.blow, exciterBlowMeta: k.flow,
      exciterBlowTimbre: k.blowTimbre, exciterStrikeLevel: k.strike, exciterStrikeMeta: k.mallet, exciterStrikeTimbre: k.strikeTimbre,
      resonatorGeometry: k.geometry, resonatorBrightness: k.brightness, resonatorDamping: k.damping, resonatorPosition: k.position, space: k.space,
      bowSpeak: k.bowSpeak,
    });
    this.fmAmount = f(f(f(f(f(f(k.fm * k.fm) * k.fm) * k.fm) * f(3.3)) * (k.fm < 0 ? -1 : 1)) * f(49.5));
  }

  release(id) {
    const v = this.playing.indexOf(id);
    if (v < 0) return;
    this.playing[v] = -1;
    this.gates[v] = false;
    if (this.k.model === OMINOUS) this.strengths[v] = 0.5;
  }

  strikeVoice(id, pitch, velocity) {
    this.active = (this.active + 1) % this.voices;
    const a = this.active;
    this.retriggers[a] = !this.k.legato || !this.gates[a];
    this.playing[a] = id;
    this.gates[a] = true;
    this.asleep[a] = false;
    this.quiet[a] = 0;
    this.pitches[a] = pitch;
    this.strengths[a] = strengthOf(velocity, this.k.velocity);
  }

  /** The next block into `left` and `right` (at least 16 samples each); returns how many samples of it belong to the render. */
  step(left, right) {
    const start = this.position, b = start / BLOCK_SIZE, events = this.events;
    this.retriggers.fill(false);
    while (this.e < events.length && events[this.e].block === b) {
      const { on, id } = events[this.e++];
      if (!on) this.release(id);
      else this.strikeVoice(id, this.notes[id].pitch, this.notes[id].velocity);
    }
    for (const [pitch, velocity] of this.live) {
      if (velocity === 0) this.release(-2 - pitch);
      else this.strikeVoice(-2 - pitch, pitch, velocity);
    }
    this.live.length = 0;
    gate(this.blow, start, this.blowIn, this.blowGate);
    gate(this.strike, start, this.strikeIn, this.strikeGate);
    const fm = this.fm;
    if (fm) this.modulation = f(this.modulation + f(0.5 * f(f(this.fmAmount * (start < fm.length ? fm[start] : 0)) - this.modulation)));
    const { part, main, aux } = this;
    part.modulation = clamp(this.modulation, -60, 60);
    part.run(this.gates, this.pitches, this.strengths, this.retriggers, this.asleep, this.active, this.blowIn, this.strikeIn, main, aux);
    for (let v = 0; v < this.voices; v++) {
      if (this.gates[v] || this.asleep[v]) continue;
      this.quiet[v] = part.isQuiet(v) ? this.quiet[v] + 1 : 0;
      if (this.quiet[v] >= SLEEP_BLOCKS) this.asleep[v] = true;
    }
    const count = Math.min(BLOCK_SIZE, this.length - start);
    softLimitHalf(aux, left, count); softLimitHalf(main, right, count);   // softLimit(f(x * 0.5)) over the block (#2744)
    this.position = start + BLOCK_SIZE;
    return count;
  }
}

/** RenderModule: the module at 32 kHz, `length` samples; left is its left output (aux), right its right output (main), after SoftLimit(x / 2). */
export function renderModule(k, notes, rate, seed, length, inputs = null) {
  const module = new ModalModule(k, notes, rate, seed, length, inputs);
  const left = new Float32Array(length), right = new Float32Array(length);
  const l = new Float32Array(BLOCK_SIZE), r = new Float32Array(BLOCK_SIZE);
  while (!module.done) {
    const start = module.position, count = module.step(l, r);
    left.set(l.subarray(0, count), start);
    right.set(r.subarray(0, count), start);
  }
  return { left, right };
}

/** The coefficients of one stage of the low cut [b0, b1, a1, a2] (b2 is b0), shared with the live twin. */
export function lowCutStage(hz, q, rate) {
  const w = (2 * Math.PI * Math.min(hz, rate * 0.45)) / rate, c = cos(w), alpha = sin(w) / (2 * q);
  const a0 = 1 + alpha;
  return [(1 + c) / 2 / a0, -(1 + c) / a0, (-2 * c) / a0, (1 - alpha) / a0];
}
/** The quality factors of the two stages of the low cut: a 4-pole Butterworth, 24 dB per octave. */
export const LOW_CUT_Q = [0.5411961, 1.3065630];

// one stage of the low cut (AMPLE addition): a 2-pole high-pass (RBJ cookbook), in double, coefficients from the deterministic sine and cosine
function highPass(x, hz, q, rate) {
  const [b0, b1, a1, a2] = lowCutStage(hz, q, rate);
  let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  for (let i = 0; i < x.length; i++) {
    const y = b0 * x[i] + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x[i]; y2 = y1; y1 = y;
    x[i] = y;
  }
}

/** Render: the notes as two float channels of `outLength` samples at `rate` (the module, the resampler, then the low cut). */
export function renderModal(k, notes, rate, seed, outLength, inputs = null) {
  const { left: l32, right: r32 } = renderModule(k, notes, rate, seed, moduleLength(outLength, rate), inputs);
  const left = new Float32Array(outLength), right = new Float32Array(outLength);
  resample(l32, SAMPLE_RATE, left, rate);
  resample(r32, SAMPLE_RATE, right, rate);
  if (k.lowCut > 0) {
    for (const q of LOW_CUT_Q) {   // two biquads: a 4-pole Butterworth, 24 dB per octave
      highPass(left, k.lowCut, q, rate);
      highPass(right, k.lowCut, q, rate);
    }
  }
  return { left, right };
}

/** The gain of the block as a factor on -1..1 to 16 bit: exp10(gain / 20) x 32768, gain clamped to -36..24 dB. */
export const gainFactor = (gainText) => exp10(clamp(number(gainText, 0), -36, 24) / 20) * 32768;

// Math.Round(x, MidpointRounding.AwayFromZero), then FixedAudio.Clip
export function roundClip16(x) {
  let r = Math.trunc(x);
  if (Math.abs(x - r) >= 0.5) r += Math.sign(x);
  return Math.max(-32768, Math.min(32767, r));
}
/** The 16-bit samples of the take: each float times the gain, rounded half away from zero, clipped. */
export function toInt16(channel, gain) {
  const out = new Int16Array(channel.length);
  for (let i = 0; i < channel.length; i++) out[i] = roundClip16(channel[i] * gain);
  return out;
}

export { MODAL, STRING, STRINGS, OMINOUS, toInt };
