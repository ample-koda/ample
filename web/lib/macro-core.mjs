// Twin of src/Ample.Audio/Engine/MacroRenderer.cs and MacroUserData.cs: the macro block (Plaits by Emilie Gillet, MIT) played by notes. Each
// voice is a whole Plaits voice at 48 kHz in blocks of 12 samples; the windowed-sinc resampler takes the mix to the take's rate. Float32 steps
// as the C# code, so the same bits.
import { f, StmRandom, viewsOf } from './macro-stmlib.mjs';
import { Voice, makePatch, makeModulations, HEARD_TRIGGER_DELAY } from './macro-voice.mjs';
import { BLOCK_SIZE } from './macro-oscillators.mjs';
import { createEngine } from './macro-engines.mjs';
import { resample, sourceLength, resampleTable, HALF_WIDTH, PHASES } from './mutable-resampler.mjs';
import { exp10 } from './deterministic-math.mjs';

export const MODULE_RATE = 48000;
const MAX_VOICES = 8;

export const ENGINE_NAMES = [
  'analog-filter', 'phase-distortion', 'six-op-1', 'six-op-2', 'six-op-3', 'wave-terrain', 'string-machine', 'chiptune',
  'analog', 'waveshaping', 'fm', 'grain', 'additive', 'wavetable', 'chords', 'speech',
  'swarm', 'noise', 'particles', 'string', 'modal', 'bass-drum', 'snare', 'hi-hat',
];
export const MODES = ['ping', 'gate', 'drone', 'free'];
export const OUTPUTS = ['main', 'aux', 'mix', 'stereo'];
const isPorted = (index) => index >= 0 && index < ENGINE_NAMES.length && createEngine(index === 3 || index === 4 ? 2 : index) != null;

// double.TryParse with NumberStyles.Float and the invariant culture, after a unit is cut (MacroRenderer.Number)
function number(text, fallback) {
  let t = String(text ?? '').trim();
  for (const unit of ['dB', '%', 'cents', 'ct']) {
    if (t.endsWith(unit)) { t = t.slice(0, -unit.length).trim(); break; }
  }
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(t)) return fallback;
  const value = Number(t);
  return Number.isFinite(value) ? value : fallback;
}
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/** The knobs with nothing written (Knobs.Default). */
export const DEFAULT_KNOBS = Object.freeze({
  engine: 8, harmonics: 0.5, timbre: 0.5, morph: 0.5, decay: 0.5, colour: 0.5, pitchEnv: 0, timbreEnv: 0, morphEnv: 0, mode: 'ping', output: 'main',
  voices: 1, velocity: 1, tune: 0, octave: 0, extendedChords: false, harmonicsCurve: null, timbreCurve: null, morphCurve: null,
});

/** Knobs.Of: the knobs of a block from `text(name)` (the written value or the template default), clamped as the module clamps its knobs. */
export function knobsOf(text) {
  const p = (name, fallback) => f(clamp(number(text(name), fallback * 100.0) / 100.0, 0.0, 1.0));
  const a = (name) => f(clamp(number(text(name), 0) / 100.0, -1.0, 1.0));
  const engine = ENGINE_NAMES.indexOf(text('engine'));
  const mode = text('mode'), output = text('output');
  return {
    ...DEFAULT_KNOBS,
    engine: engine >= 0 && isPorted(engine) ? engine : 8,
    harmonics: p('harmonics', 0.5), timbre: p('timbre', 0.5), morph: p('morph', 0.5), decay: p('decay', 0.5), colour: p('colour', 0.5),
    pitchEnv: a('pitch-env'), timbreEnv: a('timbre-env'), morphEnv: a('morph-env'),
    mode: ['gate', 'drone', 'free'].includes(mode) ? mode : 'ping',
    output: ['aux', 'mix', 'stereo'].includes(output) ? output : 'main',
    voices: Math.trunc(clamp(number(text('voices'), 1), 1, MAX_VOICES)),
    velocity: p('velocity', 1.0),
    tune: f(clamp(number(text('tune'), 0), -100, 100)),
    octave: Math.trunc(clamp(number(text('octave'), 0), -9, 4)),
    extendedChords: text('chord-set') === 'extended',
  };
}

/** MacroRenderer.Loudness: 1 moved toward velocity / 127 by the velocity knob. */
export const loudness = (velocity, amount) => f(f(1 - amount) + f(amount * f(clamp(velocity, 1, 127) / 127)));

/** CvInputs.At: the scaled mean of an input over the samples of a block, 0 outside the input. */
export function cvAt(input, start, count, scale) {
  if (!input || count <= 0) return 0;
  const from = Math.max(0, start), to = Math.min(input.length, start + count);
  if (to <= from) return 0;
  let sum = 0;
  for (let i = from; i < to; i++) sum = f(sum + input[i]);
  return f(f(sum / (to - from)) * scale);
}

// ---- user data (MacroUserData) ----
export const PAGE_SIZE = 4096;
export const SYX_SIZE = PAGE_SIZE + 8;
export const USER_DATA_KINDS = { 'wavetable-bank': 'wavetable-bank', terrain: 'terrain', 'six-op-bank': 'six-op-bank' };
const expected = (kind) => (kind === 'wavetable-bank' ? 'a wavetable bank is 4096 bytes' : kind === 'terrain' ? 'a terrain is 4096 bytes (64 x 64)'
  : 'a six-op bank is 4096 bytes (32 packed patches) or a 4104-byte 32-voice .syx');
const userDataError = (message) => Object.assign(new Error(message), { code: 'AMP5351' });

/** MacroUserData.Check: the bytes of a file as the page the module keeps (a six-op .syx becomes its 4096-byte page); throws AMP5351. */
export function checkUserData(blockName, option, value, kind, data) {
  if (kind === 'six-op-bank' && data.length === SYX_SIZE) {
    const header = data[0] === 0xF0 && data[1] === 0x43 && (data[2] & 0xF0) === 0x00 && data[3] === 0x09 && data[4] === 0x20 && data[5] === 0x00;
    if (!header || data[SYX_SIZE - 1] !== 0xF7) throw userDataError(`${blockName}: ${option} ${value} is not a 32-voice bank (.syx header).`);
    let sum = 0;
    for (let i = 6; i < 6 + PAGE_SIZE; i++) sum += data[i];
    if (((-sum) & 0x7F) !== data[6 + PAGE_SIZE]) throw userDataError(`${blockName}: ${option} ${value}: the checksum of the bank does not match.`);
    data = data.slice(6, 6 + PAGE_SIZE);
  }
  if (data.length !== PAGE_SIZE) throw userDataError(`${blockName}: ${option} ${value} is ${data.length} bytes; ${expected(kind)}.`);
  if (kind === 'wavetable-bank') {
    for (let i = 0; i < 64; i++) {
      if (data[i] > 206) throw userDataError(`${blockName}: ${option} ${value}: wave number ${data[i]} at byte ${i} is above 206.`);
    }
  }
  return data;
}

/** MacroUserData.AsStored: the page with the mark 'U' and the slot (space + engine number) in its last two bytes. */
export function asStored(data, slot) {
  const page = Uint8Array.from(data);
  page[PAGE_SIZE - 2] = 0x55;
  page[PAGE_SIZE - 1] = 0x20 + slot;
  return page;
}

/** MacroRenderer.UserData: the user data of each engine slot (the six-op bank goes to the six-op engine chosen by `engine`). */
export function userDataSlots(k, wavetableBank, terrain, sixOpBank) {
  const slots = new Array(ENGINE_NAMES.length).fill(null);
  if (wavetableBank) slots[13] = asStored(wavetableBank, 13);
  if (terrain) slots[5] = asStored(terrain, 5);
  if (sixOpBank && k.engine >= 2 && k.engine <= 4) slots[k.engine] = asStored(sixOpBank, k.engine);
  return (slot) => (slot >= 0 && slot < slots.length ? slots[slot] : null);
}

/** A CV input as the module reads it: 16-bit audio { left, right?, rate } to mono -1..1 at 48 kHz, `moduleLength` samples. */
export function cvInputOf(audio, moduleLength) {
  if (!audio) return null;
  const { left, right = null, rate } = audio;
  const mono = new Float32Array(left.length);
  for (let i = 0; i < mono.length; i++) mono[i] = f((right ? f((left[i] + right[i]) * 0.5) : left[i]) / 32768);
  const module = new Float32Array(moduleLength);
  resample(mono, rate, module, MODULE_RATE);
  return module;
}

const NO_CV = Object.freeze({ engine: null, fm: null, harmonics: null, timbre: null, morph: null, trigger: null, level: null });
// a sample of the take as a sample of the module, rounded up: a note never sounds before its own sample
const moduleSample = (sample, rate) => Math.floor((sample * MODULE_RATE + rate - 1) / rate);
const follow = (curve, pos, rate, value) => (!curve || curve.length === 0 ? value
  : curve[clamp(Math.floor((Math.max(0, pos) * rate) / MODULE_RATE), 0, curve.length - 1)]);

/** C# ulong seed of a voice: seed ^ ((v + 1) * 0x9E3779B97F4A7C15), folded to 32 bits. `seed` is a BigInt. */
function voiceSeed(seed, v) {
  if (seed === 0n && v === 0) return 0x21;
  const s = BigInt.asUintN(64, seed ^ BigInt.asUintN(64, BigInt(v + 1) * 0x9E3779B97F4A7C15n));
  return Number(BigInt.asUintN(32, s ^ (s >> 32n)));
}

/**
 * MacroRenderer.RenderModule: the module at 48 kHz, `length` samples, left and right as chosen by the output setting (-1..1).
 * notes: [{ start, held, pitch, velocity }] in samples of the take (pitch with cents); seed: BigInt; cv: { engine, fm, ... } at 48 kHz or null;
 * userData: (engineIndex) => Uint8Array | null.
 */
export function renderModule(k, notes, rate, seed, length, cv = null, userData = null) {
  cv = { ...NO_CV, ...(cv ?? {}) };
  const plan = planVoices(k, notes, rate, length, cv);
  const left = new Float32Array(length), right = new Float32Array(length);
  for (let v = 0; v < plan.length; v++) {
    if (!voicePlays(k, cv, plan[v], v)) continue;
    const run = new VoiceRun(k, cv, plan[v], v, rate, seed, userData);
    while (run.pos < length) {
      run.step(length);
      for (let i = 0; i < run.count; i++) {
        const at = run.start + i;
        if (at < 0 || at >= length) continue;
        left[at] += run.left[i];
        right[at] += run.right[i];
      }
    }
  }
  return { left, right };
}

/** The notes of a take on the voices of the block, as MacroRenderer.Plan: one list of { on, off, pitch, loudness } per voice (module samples). */
export function planVoices(k, notes, rate, length, cv = NO_CV) {
  const block = BLOCK_SIZE;
  const voices = cv.trigger != null ? 1 : k.voices;
  const sorted = notes.filter((n) => n.start >= 0 || n.start + n.held > 0)
    .map((n, i) => ({ ...n, i })).sort((a, b) => (a.start !== b.start ? a.start - b.start : a.pitch !== b.pitch ? a.pitch - b.pitch : a.i - b.i));
  const plan = Array.from({ length: voices }, () => []);
  let next = 0;
  for (const n of sorted) {
    const start = Math.max(0, n.start);
    const on = moduleSample(start, rate), off = Math.max(on + block, moduleSample(start + Math.max(1, n.held), rate));
    if (on >= length) continue;
    const v = next;
    next = (next + 1) % voices;
    const slots = plan[v];
    if (slots.length > 0) {
      const last = slots[slots.length - 1];
      if (last.on > on - block) slots.pop();
      else if (last.off > on - block) slots[slots.length - 1] = { ...last, off: on - block };
    }
    slots.push({ on, off, pitch: n.pitch, loudness: loudness(n.velocity, k.velocity) });
  }
  return plan;
}

/** Whether voice v of the plan makes sound at all (a voice without notes only runs free). */
export function voicePlays(k, cv, slots, v) {
  const freeRunning = k.mode === 'free' || cv.trigger != null || cv.level != null;
  return !(slots.length === 0 && (!freeRunning || v > 0));
}

/**
 * One voice of the plan, run block by block as the build runs it (MacroRenderer.VoiceRun): step(length) plays the next block of up to 12 samples,
 * at `start` (module sample, may be before 0), `count` samples in left/right (-1..1 before the sum), and moves `pos` on.
 */
export class VoiceRun {
  constructor(k, cv, slots, v, rate, seed, userData) {
    this.k = k; this.cv = cv; this.slots = slots; this.rate = rate;
    this.ahead = HEARD_TRIGGER_DELAY * BLOCK_SIZE;
    this.externalTrigger = cv.trigger != null;
    this.voice = new Voice(new StmRandom(voiceSeed(seed, v)));
    this.voice.extendedChords = k.extendedChords;
    this.voice.userData = userData;
    this.firstPitch = slots.length > 0 ? slots[0].pitch : 60;
    this.patch = makePatch({
      engine: k.engine, note: this.firstPitch, harmonics: k.harmonics, timbre: k.timbre, morph: k.morph, decay: k.decay, lpgColour: k.colour,
      frequencyModulationAmount: k.pitchEnv, timbreModulationAmount: k.timbreEnv, morphModulationAmount: k.morphEnv,
    });
    this.m = makeModulations({
      triggerPatched: this.externalTrigger || k.mode === 'ping' || k.mode === 'gate',
      levelPatched: cv.level != null || k.mode === 'gate' || k.mode === 'drone',
      frequencyPatched: cv.fm != null, timbrePatched: cv.timbre != null, morphPatched: cv.morph != null,
    });
    this.edges = [...new Set(slots.flatMap((x) => [x.on - this.ahead, x.off - this.ahead, x.on, x.off]))].sort((a, b) => a - b);
    this.edge = 0; this.slot = 0; this.count = 0; this.start = 0;
    this.loud = slots.length > 0 ? slots[0].loudness : 1;
    this.pos = -this.ahead;
    this.tuneShift = f(k.tune / 100); this.octaveShift = f(12 * k.octave);
    this.outBlock = new Int16Array(BLOCK_SIZE); this.auxBlock = new Int16Array(BLOCK_SIZE);
    this.outViews = viewsOf(this.outBlock); this.auxViews = viewsOf(this.auxBlock);
    this.left = new Float32Array(BLOCK_SIZE); this.right = new Float32Array(BLOCK_SIZE);
  }

  step() {
    const { k, cv, slots, rate, ahead, patch, m, edges } = this;
    const pos = this.pos;
    while (this.edge < edges.length && edges[this.edge] <= pos) this.edge++;
    const count = Math.min(BLOCK_SIZE, this.edge < edges.length ? edges[this.edge] - pos : BLOCK_SIZE);
    while (this.slot + 1 < slots.length && slots[this.slot + 1].on - ahead <= pos) this.slot++;
    const slot = this.slot;
    const current = slots.length > 0 && slots[slot].on - ahead <= pos ? slots[slot] : null;
    if (current) {
      patch.note = f(f(current.pitch + this.tuneShift) + this.octaveShift);
      if (k.mode !== 'ping' || pos === current.on - ahead) this.loud = current.loudness;
    } else patch.note = f(f(this.firstPitch + this.tuneShift) + this.octaveShift);
    const triggerHigh = current !== null && pos < current.off - ahead;
    m.trigger = this.externalTrigger ? cvAt(cv.trigger, pos + ahead, count, f(0.6)) : triggerHigh ? 1 : 0;
    m.engine = cvAt(cv.engine, pos, count, f(1.03));
    m.frequency = cvAt(cv.fm, pos, count, 60);
    m.harmonics = cvAt(cv.harmonics, pos, count, 1);
    m.timbre = cvAt(cv.timbre, pos, count, f(1.6));
    m.morph = cvAt(cv.morph, pos, count, f(1.6));
    let heard = null;
    for (let i = slot; i >= 0 && i >= slot - 1 && slots.length > 0; i--) {
      if (slots[i].on <= pos && pos < slots[i].off) { heard = slots[i]; break; }
    }
    m.level = cv.level != null ? cvAt(cv.level, pos, count, f(0.6)) : heard ? heard.loudness : 0;
    // follow() written out (a number given back from a call that is not inlined is a box, #2744)
    const at = clamp(Math.floor((Math.max(0, pos) * rate) / MODULE_RATE), 0, 2147483647);
    const hc = k.harmonicsCurve, tc = k.timbreCurve, mc = k.morphCurve;
    patch.harmonics = !hc || hc.length === 0 ? k.harmonics : hc[Math.min(at, hc.length - 1)];
    patch.timbre = !tc || tc.length === 0 ? k.timbre : tc[Math.min(at, tc.length - 1)];
    patch.morph = !mc || mc.length === 0 ? k.morph : mc[Math.min(at, mc.length - 1)];
    const o16 = this.outViews[count], a16 = this.auxViews[count];
    this.voice.render(patch, m, o16, a16);
    const scale = (k.mode === 'ping' || k.mode === 'free') && cv.level == null ? f(this.loud / 32768) : f(1 / 32768);
    for (let i = 0; i < count; i++) {
      // the module's output stage inverts (the samples are written with a gain of -32767)
      const o = f(-o16[i] * scale), a = f(-a16[i] * scale);
      let lo = o, ro = o;
      if (k.output === 'aux') { lo = a; ro = a; } else if (k.output === 'mix') { lo = f(f(o + a) * 0.5); ro = lo; } else if (k.output === 'stereo') ro = a;
      this.left[i] = lo;
      this.right[i] = ro;
    }
    this.start = pos; this.count = count; this.pos = pos + count;
  }
}

/** MacroRenderer.Render: notes into two float channels of `outLength` samples at `rate` (the module at 48 kHz, then the resampler). */
export function renderMacro(k, notes, rate, seed, outLength, cv = null, userData = null) {
  const moduleLength = sourceLength(outLength, MODULE_RATE, rate);
  const { left: l48, right: r48 } = renderModule(k, notes, rate, seed, moduleLength, cv, userData);
  const left = new Float32Array(outLength), right = new Float32Array(outLength);
  resample(l48, MODULE_RATE, left, rate);
  resample(r48, MODULE_RATE, right, rate);
  return { left, right, moduleLength };
}

// Math.Round(x, MidpointRounding.AwayFromZero) then FixedAudio.Clip
function roundClip16(x) {
  let r = Math.trunc(x);
  if (Math.abs(x - r) >= 0.5) r += Math.sign(x);
  return Math.max(-32768, Math.min(32767, r));
}

/** The gain of the block as the build applies it: 10^(dB/20) x 32768, dB clamped to -36..24. */
export const gainFactor = (gainText) => exp10(clamp(number(gainText, 0), -36, 24) / 20) * 32768;

/** The 16-bit samples of the block (MacroRenderer.RenderAsync after the render): the float channels times the gain, rounded half away from zero. */
export function toInt16(channel, gain) {
  const out = new Int16Array(channel.length);
  for (let i = 0; i < channel.length; i++) out[i] = roundClip16(channel[i] * gain);
  return out;
}


const RING = 16384, MASK = RING - 1, CHUNK = 256, FILL = 2048;

/** The 16-bit step a reader of 16-bit takes gets from a float sample: the nearest, halves away from zero, within the range (FloatTake.Round). */
function nearestStep(x) {
  const v = x * 32768;
  let t = Math.trunc(v);
  if (Math.abs(v - t) >= 0.5) t += Math.sign(v);
  return Math.max(-32768, Math.min(32767, t));
}

/**
 * The block as a stream (the twin of StreamingMacro.cs): the voices of renderModule played as far as the output needs, summed in the build's order (voice 0 first),
 * taken to the take's rate by the build's resampler, then the gain and the 16-bit rounding. render(frames) returns the next frames of the take as 16-bit grid
 * values, bit for bit what toInt16(renderMacro(...)) holds. A start in the middle (skipTo) plays the voices from their start up to it. Allocation free while it plays
 * (the outputs are reused).
 */
export class MacroStage {
  constructor(k, notes, rate, seed, length, gain, userData = null) {
    this.k = k; this.rate = rate; this.length = length; this.gain = gain; this.seed = seed; this.userData = userData;
    this.cv = { ...NO_CV };
    this.moduleLength = sourceLength(length, MODULE_RATE, rate);
    this.plan = planVoices(k, notes, rate, this.moduleLength, this.cv);
    this.table = rate === MODULE_RATE ? null : resampleTable(MODULE_RATE, rate);
    this.runs = new Array(this.plan.length).fill(null);
    this.voiceLeft = this.plan.map(() => new Float32Array(RING));
    this.voiceRight = this.plan.map(() => new Float32Array(RING));
    this.sumLeft = new Float32Array(RING); this.sumRight = new Float32Array(RING);
    this.outLeft = new Int16Array(CHUNK); this.outRight = new Int16Array(CHUNK);
    this.float = false;   // ample 3: floatLeft and floatRight hold the take's floats, outLeft and outRight their nearest 16-bit steps
    this.floatLeft = new Float32Array(CHUNK); this.floatRight = new Float32Array(CHUNK);
    this.reset();
  }

  reset() {
    this.summed = 0; this.position = 0;
    this.sumLeft.fill(0); this.sumRight.fill(0);
    for (let v = 0; v < this.runs.length; v++) {
      this.voiceLeft[v].fill(0); this.voiceRight[v].fill(0);
      this.runs[v] = voicePlays(this.k, this.cv, this.plan[v], v) ? new VoiceRun(this.k, this.cv, this.plan[v], v, this.rate, this.seed, this.userData) : null;
    }
  }

  skipTo(frame) {
    this.reset();
    const to = Math.min(frame, this.length);
    if (to > 0) this.fill(Math.min(this.moduleLength, Math.floor((to * MODULE_RATE) / this.rate) + HALF_WIDTH + 1));
    this.position = frame;
  }

  fill(target) {
    target = Math.min(target, this.moduleLength);
    while (this.summed < target) {
      const step = Math.min(this.summed + FILL, target);
      for (let v = 0; v < this.runs.length; v++) {
        const run = this.runs[v];
        if (!run) continue;
        while (run.pos < step && run.pos < this.moduleLength) {
          run.step();
          for (let i = 0; i < run.count; i++) {
            const at = run.start + i;
            if (at < 0 || at >= this.moduleLength) continue;
            this.voiceLeft[v][at & MASK] = run.left[i];
            this.voiceRight[v][at & MASK] = run.right[i];
          }
        }
      }
      for (let at = this.summed; at < step; at++) {
        let l = 0, r = 0;
        for (let v = 0; v < this.runs.length; v++) {
          if (!this.runs[v]) continue;
          l = Math.fround(l + this.voiceLeft[v][at & MASK]);
          r = Math.fround(r + this.voiceRight[v][at & MASK]);
        }
        this.sumLeft[at & MASK] = l; this.sumRight[at & MASK] = r;
      }
      this.summed = step;
    }
  }

  /** The next `frames` (at most 256) frames into outLeft and outRight (16-bit grid values); returns frames. */
  render(frames) {
    const n = Math.min(CHUNK, frames);
    if (this.position < this.length) {
      const last = Math.min(this.position + n, this.length) - 1;
      this.fill(Math.floor((last * MODULE_RATE) / this.rate) + HALF_WIDTH + 1);
    }
    // resampleOne of mutable-resampler.mjs and roundClip16 written out for both channels, the same taps and sums in the same order (#2744: a number given
    // back from a call that is not inlined is a box)
    const t = this.table, rate = this.rate, length = this.moduleLength, sl = this.sumLeft, sr = this.sumRight, gain = this.gain, taps = 2 * HALF_WIDTH;
    for (let f = 0; f < n; f++, this.position++) {
      let l = 0, r = 0;
      this.floatLeft[f] = 0; this.floatRight[f] = 0;
      if (this.position < this.length) {
        const p = this.position;
        let lf = 0, rf = 0;
        if (!t) { lf = sl[p & MASK]; rf = sr[p & MASK]; } else {
          const position = p * MODULE_RATE, index = Math.floor(position / rate);
          const fraction = ((position % rate) / rate) * PHASES;
          const phase = Math.trunc(fraction), between = fraction - phase;
          const a = phase * taps, b = Math.min(phase + 1, PHASES) * taps;
          for (let i = 0; i < taps; i++) {
            const at = index - HALF_WIDTH + 1 + i;
            if (at < 0 || at >= length) continue;
            const w = t[a + i] + ((t[b + i] - t[a + i]) * between);
            lf += sl[at & MASK] * w;
            rf += sr[at & MASK] * w;
          }
          lf = Math.fround(lf); rf = Math.fround(rf);
        }
        const xl = lf * gain, xr = rf * gain;
        if (this.float) {
          const fl = Math.fround(xl / 32768), fr = Math.fround(xr / 32768);   // MacroRenderer.FloatSample: no clip, no rounding
          this.floatLeft[f] = fl; this.floatRight[f] = fr;
          this.outLeft[f] = nearestStep(fl); this.outRight[f] = nearestStep(fr);
          continue;
        }
        l = Math.trunc(xl); r = Math.trunc(xr);
        if (Math.abs(xl - l) >= 0.5) l += Math.sign(xl);
        if (Math.abs(xr - r) >= 0.5) r += Math.sign(xr);
        l = Math.max(-32768, Math.min(32767, l)); r = Math.max(-32768, Math.min(32767, r));
      }
      this.outLeft[f] = l; this.outRight[f] = r;
    }
    return n;
  }
}
