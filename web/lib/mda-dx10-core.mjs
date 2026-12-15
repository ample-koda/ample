// Twin of src/Ample.Audio/Engine/MdaDX10.cs: the mda DX10 of Paul Kellett (mda-vst2, MIT), a two-operator FM synthesizer, as the build plays it.
// Every float step is rounded to float32 as the C# code (and the original's processReplacing) does it; exp, sin and cos are the correctly rounded
// ones of deterministic-math.mjs, so the same bits as the build's take. The engine keeps its state between calls, so the same object plays a whole
// take, a range from bar 1, or live notes in an AudioWorklet (mda-dx10-worklet.mjs). No browser objects in here. @ample:mda-dx10
import { exp, exp10, sin, cos } from './deterministic-math.mjs';
import { number } from './mda-epiano-core.mjs';

const f = Math.fround;
export const TYPE = 'mda-dx10';
const VOICES = 8;
const SILENCE = f(0.0003);
const BLOCK = 64;   // the host block: finished voices are freed at its end, and a block with no voice and no note is silent
const VOLUME = f(0.0035);

/** The 32 programs of the original (MdaDX10Renderer.Programs): the block's name and the sixteen knobs 0..1 in its order. */
export const PRESETS = Object.freeze(Object.fromEntries([
  ['bright-e-piano', [0.000, 0.650, 0.441, 0.842, 0.329, 0.230, 0.800, 0.050, 0.800, 0.900, 0.000, 0.500, 0.500, 0.447, 0.000, 0.414]],
  ['jazz-e-piano', [0.000, 0.500, 0.100, 0.671, 0.000, 0.441, 0.336, 0.243, 0.800, 0.500, 0.000, 0.500, 0.500, 0.178, 0.000, 0.500]],
  ['e-piano-pad', [0.000, 0.700, 0.400, 0.230, 0.184, 0.270, 0.474, 0.224, 0.800, 0.974, 0.250, 0.500, 0.500, 0.428, 0.836, 0.500]],
  ['fuzzy-e-piano', [0.000, 0.700, 0.400, 0.320, 0.217, 0.599, 0.670, 0.309, 0.800, 0.500, 0.263, 0.507, 0.500, 0.276, 0.638, 0.526]],
  ['soft-chimes', [0.400, 0.600, 0.650, 0.760, 0.000, 0.390, 0.250, 0.160, 0.900, 0.500, 0.362, 0.500, 0.500, 0.401, 0.296, 0.493]],
  ['harpsichord', [0.000, 0.342, 0.000, 0.280, 0.000, 0.880, 0.100, 0.408, 0.740, 0.000, 0.000, 0.600, 0.500, 0.842, 0.651, 0.500]],
  ['funk-clav', [0.000, 0.400, 0.100, 0.360, 0.000, 0.875, 0.160, 0.592, 0.800, 0.500, 0.000, 0.500, 0.500, 0.303, 0.868, 0.500]],
  ['sitar', [0.000, 0.500, 0.704, 0.230, 0.000, 0.151, 0.750, 0.493, 0.770, 0.500, 0.000, 0.400, 0.500, 0.421, 0.632, 0.500]],
  ['chiff-organ', [0.600, 0.990, 0.400, 0.320, 0.283, 0.570, 0.300, 0.050, 0.240, 0.500, 0.138, 0.500, 0.500, 0.283, 0.822, 0.500]],
  ['tinkle', [0.000, 0.500, 0.650, 0.368, 0.651, 0.395, 0.550, 0.257, 0.900, 0.500, 0.300, 0.800, 0.500, 0.000, 0.414, 0.500]],
  ['space-pad', [0.000, 0.700, 0.520, 0.230, 0.197, 0.520, 0.720, 0.280, 0.730, 0.500, 0.250, 0.500, 0.500, 0.336, 0.428, 0.500]],
  ['koto', [0.000, 0.240, 0.000, 0.390, 0.000, 0.880, 0.100, 0.600, 0.740, 0.500, 0.000, 0.500, 0.500, 0.526, 0.480, 0.500]],
  ['harp', [0.000, 0.500, 0.700, 0.160, 0.000, 0.158, 0.349, 0.000, 0.280, 0.900, 0.000, 0.618, 0.500, 0.401, 0.000, 0.500]],
  ['jazz-guitar', [0.000, 0.500, 0.100, 0.390, 0.000, 0.490, 0.250, 0.250, 0.800, 0.500, 0.000, 0.500, 0.500, 0.263, 0.145, 0.500]],
  ['steel-drum', [0.000, 0.300, 0.507, 0.480, 0.730, 0.000, 0.100, 0.303, 0.730, 1.000, 0.000, 0.600, 0.500, 0.579, 0.000, 0.500]],
  ['log-drum', [0.000, 0.300, 0.500, 0.320, 0.000, 0.467, 0.079, 0.158, 0.500, 0.500, 0.000, 0.400, 0.500, 0.151, 0.020, 0.500]],
  ['trumpet', [0.000, 0.990, 0.100, 0.230, 0.000, 0.000, 0.200, 0.450, 0.800, 0.000, 0.112, 0.600, 0.500, 0.711, 0.000, 0.401]],
  ['horn', [0.280, 0.990, 0.280, 0.230, 0.000, 0.180, 0.400, 0.300, 0.800, 0.500, 0.000, 0.400, 0.500, 0.217, 0.480, 0.500]],
  ['reed-1', [0.220, 0.990, 0.250, 0.170, 0.000, 0.240, 0.310, 0.257, 0.900, 0.757, 0.000, 0.500, 0.500, 0.697, 0.803, 0.500]],
  ['reed-2', [0.220, 0.990, 0.250, 0.450, 0.070, 0.240, 0.310, 0.360, 0.900, 0.500, 0.211, 0.500, 0.500, 0.184, 0.000, 0.414]],
  ['violin', [0.697, 0.990, 0.421, 0.230, 0.138, 0.750, 0.390, 0.513, 0.800, 0.316, 0.467, 0.678, 0.500, 0.743, 0.757, 0.487]],
  ['chunky-bass', [0.000, 0.400, 0.000, 0.280, 0.125, 0.474, 0.250, 0.100, 0.500, 0.500, 0.000, 0.400, 0.500, 0.579, 0.592, 0.500]],
  ['e-bass', [0.230, 0.500, 0.100, 0.395, 0.000, 0.388, 0.092, 0.250, 0.150, 0.500, 0.200, 0.200, 0.500, 0.178, 0.822, 0.500]],
  ['clunk-bass', [0.000, 0.600, 0.400, 0.230, 0.000, 0.450, 0.320, 0.050, 0.900, 0.500, 0.000, 0.200, 0.500, 0.520, 0.105, 0.500]],
  ['thick-bass', [0.000, 0.600, 0.400, 0.170, 0.145, 0.290, 0.350, 0.100, 0.900, 0.500, 0.000, 0.400, 0.500, 0.441, 0.309, 0.500]],
  ['sine-bass', [0.000, 0.600, 0.490, 0.170, 0.151, 0.099, 0.400, 0.000, 0.900, 0.500, 0.000, 0.400, 0.500, 0.118, 0.013, 0.500]],
  ['square-bass', [0.000, 0.600, 0.100, 0.320, 0.000, 0.350, 0.670, 0.100, 0.150, 0.500, 0.000, 0.200, 0.500, 0.303, 0.730, 0.500]],
  ['upright-bass-1', [0.300, 0.500, 0.400, 0.280, 0.000, 0.180, 0.540, 0.000, 0.700, 0.500, 0.000, 0.400, 0.500, 0.296, 0.033, 0.500]],
  ['upright-bass-2', [0.300, 0.500, 0.400, 0.360, 0.000, 0.461, 0.070, 0.070, 0.700, 0.500, 0.000, 0.400, 0.500, 0.546, 0.467, 0.500]],
  ['harmonics', [0.000, 0.500, 0.500, 0.280, 0.000, 0.330, 0.200, 0.000, 0.700, 0.500, 0.000, 0.500, 0.500, 0.151, 0.079, 0.500]],
  ['scratch', [0.000, 0.500, 0.000, 0.000, 0.240, 0.580, 0.630, 0.000, 0.000, 0.500, 0.000, 0.600, 0.500, 0.816, 0.243, 0.500]],
  ['syn-tom', [0.000, 0.355, 0.350, 0.000, 0.105, 0.000, 0.000, 0.200, 0.500, 0.500, 0.000, 0.645, 0.500, 1.000, 0.296, 0.500]],
].map(([name, knobs]) => [name, Object.freeze(knobs.map(f))])));
export const KNOB_NAMES = [
  'attack', 'decay', 'release', 'coarse', 'fine', 'mod-init', 'mod-decay', 'mod-sustain', 'mod-release', 'mod-velocity', 'vibrato', 'octave', 'tune',
  'waveform', 'mod-thru', 'lfo-rate',
];
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
// Math.Round with MidpointRounding.ToEven
const roundEven = (x) => {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
};

/** The sixteen knobs 0..1 (MdaDX10Renderer.KnobsOf): a knob the block writes (percent; octave in octaves, tune in cents) wins over the preset. */
export function knobsOf(preset, written) {
  const p = [...(PRESETS[preset] ?? PRESETS['bright-e-piano'])];
  KNOB_NAMES.forEach((name, i) => {
    const text = written(name);
    if (text === null || text === undefined || text === '') return;
    if (i === 11) p[i] = f((clamp(roundEven(number(text, 0)), -3, 3) + 3.5) / 6.9);
    else if (i === 12) p[i] = f(0.5 + (clamp(number(text, 0), -100, 100) / 200));
    else p[i] = f(clamp(number(text, p[i] * 100.0) / 100, 0, 1));
  });
  return p;
}

/** The factor from float to the take's integers: 10^(gain/20) x 32768, the gain clamped to -36..24 dB. */
export const gainFactor = (gainText) => exp10(clamp(number(gainText, 0), -36, 24) / 20) * 32768;

/** The DX10 as a running machine (MdaDX10Renderer.Engine): notes { start, held, pitch, velocity } in frames; render() goes on where it stood. */
export class DX10Engine {
  constructor(param, notes, rate, length = Infinity) {
    this.ifs = f(1 / rate);
    this.update(param);
    const events = [];
    for (const n of notes ?? []) {
      if (n.start >= length) continue;
      const start = Math.max(0, n.start);
      events.push({ at: start, note: n.pitch, velocity: clamp(n.velocity, 1, 127) });
      events.push({ at: start + Math.max(1, n.held), note: n.pitch, velocity: 0 });
    }
    events.sort((a, b) => (a.at - b.at) || ((a.velocity > 0) - (b.velocity > 0)));
    this.events = events;
    this.live = [];
    this.voice = Array.from({ length: VOICES }, () => ({}));
    this.seek(0);
  }

  /** The original's update(): every value the samples read, from the sixteen knobs. Called again while notes sound, it turns the knobs live. */
  update(param) {
    this.param = param;
    const ifs = this.ifs;
    this.tune = f(8.175798915644 * ifs * (2 ** (Math.floor(param[11] * 6.9) - 2)));   // sample-math-ok: a whole power of two is exact
    const rati = f(Math.floor(f(f(f(40.1) * param[3]) * param[3])));
    let ratf;
    if (param[4] < 0.5) ratf = f(f(f(0.2) * param[4]) * param[4]);
    else {
      const step = Math.trunc(f(f(8.9) * param[4]));
      ratf = f(step === 4 ? 0.25 : step === 5 ? 0.33333333 : step === 6 ? 0.5 : step === 7 ? 0.66666667 : 0.75);
    }
    this.ratio = f(f(1.570796326795) * f(rati + ratf));
    this.depth = f(f(f(0.0002) * param[5]) * param[5]);
    this.dept2 = f(f(f(0.0002) * param[7]) * param[7]);
    this.velsens = param[9];
    this.vibrato = f(f(f(0.001) * param[10]) * param[10]);
    this.catt = f(1 - f(exp(-ifs * exp(8.0 - (8.0 * param[0])))));
    this.cdec = param[1] > f(0.98) ? 1 : f(exp(-ifs * exp(5.0 - (8.0 * param[1]))));
    this.crel = f(exp(-ifs * exp(5.0 - (5.0 * param[2]))));
    this.mdec = f(1 - f(exp(-ifs * exp(6.0 - (7.0 * param[6])))));
    this.mrel = f(1 - f(exp(-ifs * exp(5.0 - (8.0 * param[8])))));
    this.rich = f(f(0.5) - f(f(3 * param[13]) * param[13]));
    this.modmix = f(f(f(0.25) * param[14]) * param[14]);
    this.dlfo = f(f(f(f(f(628.3) * ifs) * 25) * param[15]) * param[15]);
  }

  /** Every voice silent at `frame` (the state of frame 0: exact only at 0). */
  seek(frame) {
    for (const v of this.voice) {
      Object.assign(v, { env: 0, dmod: 0, mod0: 0, mod1: 0, menv: 0, mlev: 0, mdec: 0, car: 0, dcar: 0, cenv: 0, catt: 0, cdec: f(0.99), note: 0 });
    }
    this.lfo0 = 0; this.lfo1 = 1; this.mw = 0; this.k = 0;
    this.active = 0;
    this.e = 0;
    while (this.e < this.events.length && this.events[this.e].at < frame) this.e++;
    this.position = frame;
    this.quiet = false;
  }

  noteOn(note, velocity) { this.live.push({ note, velocity: clamp(Math.round(velocity), 1, 127) }); }
  noteOff(note) { this.live.push({ note, velocity: 0 }); }
  allOff() { for (const v of this.voice) if (v.env > 0) this.live.push({ note: v.note, velocity: 0 }); }

  /** Renders the next `n` frames into out (Float32Array; mono), from offset `at`. */
  render(out, n = out.length, at = 0) {
    const { voice, events } = this;
    for (let i = 0; i < n; i++) {
      const t = this.position;
      if (t % BLOCK === 0) {
        // a block with no voice and no note is silent and stands still (the original's "completely empty block")
        const next = this.e < events.length ? events[this.e].at : Infinity;
        this.quiet = this.active === 0 && next >= t + BLOCK && this.live.length === 0;
      }
      if (this.quiet && this.live.length) this.quiet = false;
      if (this.quiet) {
        out[at + i] = 0;
        this.position = t + 1;
        continue;
      }
      while (this.e < events.length && events[this.e].at === t) {
        this.event(events[this.e].note, events[this.e].velocity);
        this.e++;
      }
      if (this.live.length) { for (const x of this.live) this.event(x.note, x.velocity); this.live.length = 0; }
      const w = this.rich, m = this.modmix;
      let o = 0;
      if (--this.k < 0) {
        this.lfo0 = f(this.lfo0 + f(this.dlfo * this.lfo1));   // sine LFO
        this.lfo1 = f(this.lfo1 - f(this.dlfo * this.lfo0));
        this.mw = f(this.lfo1 * this.vibrato);
        this.k = 100;
      }
      const mw = this.mw;
      for (let v = 0; v < VOICES; v++) {
        const V = voice[v];
        const e = V.env;
        if (e > SILENCE) {
          V.env = f(e * V.cdec);   // decay & release
          V.cenv = f(V.cenv + f(V.catt * f(e - V.cenv)));   // attack
          let x = f(f(V.dmod * V.mod0) - V.mod1);
          V.mod1 = V.mod0;
          V.mod0 = x;
          V.menv = f(V.menv + f(V.mdec * f(V.mlev - V.menv)));
          x = f(f(f(V.car + V.dcar) + f(x * V.menv)) + mw);   // carrier phase
          while (x > 1) x = f(x - 2);   // wrap phase
          while (x < -1) x = f(x + 2);
          V.car = x;
          const x3 = f(f(x * x) * x);
          const shape = f(f(f(f(w * x) * x) - 1) - w);
          o = f(o + f(V.cenv * f(f(m * V.mod1) + f(x + f(x3 * shape)))));   // mod thru-mix, 5th-order sine approximation
        }
      }
      out[at + i] = o;
      this.position = t + 1;
      if (this.position % BLOCK === 0) this.endOfBlock();
    }
  }

  endOfBlock() {
    this.active = VOICES;
    for (const V of this.voice) {
      if (V.env < SILENCE) { V.env = 0; V.cenv = 0; this.active--; }   // choke voices that have finished
      if (V.menv < SILENCE) { V.menv = 0; V.mlev = 0; }
    }
  }

  event(note, velocity) {
    const { voice, param } = this;
    if (velocity > 0) {
      let l = f(1), vl = 0;
      for (let v = 0; v < VOICES; v++) if (voice[v].env < l) { l = voice[v].env; vl = v; }   // find quietest voice
      l = f(exp(f(f(0.05776226505) * f(f(f(note + param[12]) + param[12]) - 1))));
      const V = voice[vl];
      V.note = note;
      V.car = 0;
      V.dcar = f(this.tune * l);   // the original's pitch bend is 1 here
      if (l > 50) l = f(50);   // key tracking
      l = f(l * f(64 + f(this.velsens * (velocity - 64))));   // vel sens
      V.menv = f(this.depth * l);
      V.mlev = f(this.dept2 * l);
      V.mdec = this.mdec;
      V.dmod = f(this.ratio * V.dcar);   // sine oscillator
      V.mod0 = 0;
      V.mod1 = f(sin(V.dmod));
      V.dmod = f(2 * f(cos(V.dmod)));
      V.env = f(f(f(f(1.5) - param[13]) * VOLUME) * (velocity + 10));   // scale volume with richness
      V.catt = this.catt;
      V.cenv = 0;
      V.cdec = this.cdec;
    } else {
      for (const V of voice) {
        if (V.note !== note) continue;
        V.cdec = this.crel;   // release phase
        V.env = V.cenv;
        V.catt = 1;
        V.mlev = 0;
        V.mdec = this.mrel;
      }
    }
  }
}

/** Renders notes into one float channel of `length` frames (MdaDX10Renderer.Render). */
export function renderDX10(param, notes, rate, length) {
  const out = new Float32Array(length);
  new DX10Engine(param, notes, rate, length).render(out, length);
  return out;
}

/** The knobs of a block from its option text, as MdaDX10Renderer.Setup reads them: text(name) is the written value or the template default. */
export const knobsOfText = (text, written) => knobsOf(text('preset'), written);

// Math.Round(x, MidpointRounding.AwayFromZero), then FixedAudio.Clip
const roundAway = (x) => (x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5));
/** One float sample as the take's 16-bit integer. */
export const toSample = (x, gain) => clamp(roundAway(x * gain), -32768, 32767);
/** Float channel to Int16Array as the take writes it. */
export const toInt16 = (channel, gain) => Int16Array.from(channel, (x) => toSample(x, gain));
