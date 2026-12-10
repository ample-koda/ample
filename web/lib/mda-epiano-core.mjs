// Twin of src/Ample.Audio/Engine/MdaEPiano.cs: the mda ePiano of Paul Kellett (mda-vst2, MIT) as the build plays it. Every float step is rounded to
// float32 as the C# code (and the original's processReplacing) does it, exp and log are the correctly rounded ones of deterministic-math.mjs, so the
// same bits as the build's take. The engine keeps its state between calls (the build's Engine class), so the same object plays a whole take, a
// range from bar 1, or live notes in an AudioWorklet (mda-epiano-worklet.mjs). No browser objects in here. @ample:mda-epiano
import { exp, exp10 } from './deterministic-math.mjs';

const f = Math.fround;
export const TYPE = 'mda-epiano';
const VOICES = 32;
const SILENCE = f(0.0001);
const BLOCK = 64;   // the host block of the original: silent voices are dropped at its end, counted from frame 0 of the take
const VOLUME = f(0.2);

// root and highest note of every third key group; pos, end, loop of the 33 key groups (28 and 31 are ghosts of 27 and 30)
const ROOT = [36, 43, 48, 55, 60, 67, 72, 79, 84, 91, 96];
const HIGH = [39, 45, 51, 57, 63, 69, 75, 81, 87, 93, 999];
const GROUPS = [
  [0, 8476, 4400], [8477, 16248, 4903], [16249, 34565, 6398], [34566, 41384, 3938], [41385, 45760, 1633], [45761, 65211, 5245],
  [65212, 72897, 2937], [72898, 78626, 2203], [78627, 100387, 6368], [100388, 116297, 10452], [116298, 127661, 5217],
  [127662, 144113, 3099], [144114, 152863, 4284], [152864, 173107, 3916], [173108, 192734, 2937], [192735, 204598, 4732],
  [204599, 218995, 4733], [218996, 233801, 2285], [233802, 248011, 4098], [248012, 265287, 4099], [265288, 282255, 3609],
  [282256, 293776, 2446], [293777, 312566, 6278], [312567, 330200, 2283], [330201, 348889, 2689], [348890, 365675, 4370],
  [365676, 383661, 5225], [383662, 393372, 2811], [383662, 393372, 2811], [393373, 406045, 4522], [406046, 414486, 2306],
  [406046, 414486, 2306], [414487, 422408, 2169],
];

/** The programs of the original that are not copies of "Default" (MdaEPianoRenderer.Presets): the twelve knobs 0..1 in its order. */
export const PRESETS = Object.freeze({
  classic: [0.500, 0.500, 0.500, 0.500, 0.500, 0.650, 0.250, 0.500, 0.50, 0.500, 0.146, 0.000].map(f),
  bright: [0.500, 0.500, 1.000, 0.800, 0.500, 0.650, 0.250, 0.500, 0.50, 0.500, 0.146, 0.500].map(f),
  mellow: [0.500, 0.500, 0.000, 0.000, 0.500, 0.650, 0.250, 0.500, 0.50, 0.500, 0.246, 0.000].map(f),
  autopan: [0.500, 0.500, 0.500, 0.500, 0.250, 0.650, 0.250, 0.500, 0.50, 0.500, 0.246, 0.000].map(f),
  tremolo: [0.500, 0.500, 0.500, 0.500, 0.750, 0.650, 0.250, 0.500, 0.50, 0.500, 0.246, 0.000].map(f),
});
export const KNOB_NAMES = ['decay', 'release', 'hardness', 'treble', 'modulation', 'lfo-rate', 'sensitivity', 'width', 'polyphony', 'tune', 'detune', 'overdrive'];
const FIELDS = ['decay', 'release', 'hardness', 'treble', 'modulation', 'lfoRate', 'sensitivity', 'width', 'polyphony', 'tune', 'detune', 'overdrive'];

/** double.TryParse with NumberStyles.Float after a unit is cut (MdaPianoRenderer.Number). */
export function number(text, fallback) {
  let t = String(text ?? '').trim();
  for (const unit of ['cents', 'cent', 'dB', '%']) {
    if (t.endsWith(unit)) { t = t.slice(0, -unit.length).trim(); break; }
  }
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(t)) return fallback;
  const value = Number(t);
  return Number.isFinite(value) ? value : fallback;
}
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/**
 * The knobs of a block (Knobs.Of): `written(name)` gives what the block writes (trimmed, quotes cut) or null. A written knob wins over the preset's value;
 * tune is in cents (-50..50), the others in percent.
 */
export function knobsOf(preset, written, nearest = false) {
  const p = PRESETS[preset] ?? PRESETS.classic;
  const k = { nearest };
  FIELDS.forEach((field, i) => {
    const text = written(KNOB_NAMES[i]);
    if (text === null || text === undefined || text === '') k[field] = p[i];
    else k[field] = i === 9 ? f(0.5 + (clamp(number(text, 0), -50, 50) / 100)) : f(clamp(number(text, p[i] * 100.0) / 100, 0, 1));
  });
  return k;
}

/** The knobs of a block from its option text, as MdaEPianoRenderer.Setup reads them: text(name) is the written value or the template default. */
export function knobsOfText(text, written) {
  return knobsOf(text('preset'), written, text('rounding') === 'nearest');
}

/** The factor from float to the take's integers: 10^(gain/20) x 32768, the gain clamped to -36..24 dB. */
export const gainFactor = (gainText) => exp10(clamp(number(gainText, 0), -36, 24) / 20) * 32768;

// Math.Round(x, MidpointRounding.AwayFromZero), then FixedAudio.Clip
const roundAway = (x) => (x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5));
/** One float sample as the take's 16-bit integer. */
export const toSample = (x, gain) => clamp(roundAway(x * gain), -32768, 32767);
/** Float channel to Int16Array as the take writes it. */
export const toInt16 = (channel, gain) => Int16Array.from(channel, (x) => toSample(x, gain));

/** The natural logarithm as MdaPianoRenderer.Ln: Newton's method on the correctly rounded exp, so the same bits everywhere. */
export function ln(x) {
  const view = new DataView(new ArrayBuffer(8));
  view.setFloat64(0, x);
  const hi = view.getUint32(0);
  const exponent = ((hi >>> 20) & 0x7ff) - 1023;
  view.setUint32(0, (hi & 0x000fffff) | 0x3ff00000);
  const mantissa = view.getFloat64(0);
  let y = (exponent * 0.6931471805599453) + (mantissa - 1);
  for (let i = 0; i < 8; i++) y += (x * exp(-y)) - 1;
  return y;
}

let table = null;
/** The wave table as the original plays it: the raw int16 file (MdaEPianoWaves.bin) with the cross-fades its constructor writes into the loops. */
export function setWaves(bytes) {
  const raw = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
  const waves = new Int16Array(raw.byteLength >> 1);
  for (let i = 0; i < waves.length; i++) waves[i] = raw[2 * i] | (raw[(2 * i) + 1] << 8);
  for (let k = 0; k < 28; k++) {
    let p0 = GROUPS[k][1], p1 = GROUPS[k][1] - GROUPS[k][2], xf = f(1);
    const dxf = f(-0.02);
    while (xf > 0) {
      waves[p0] = Math.trunc(f(f(f(1 - xf) * waves[p0]) + f(xf * waves[p1])));
      p0--; p1--;
      xf = f(xf + dxf);
    }
  }
  table = waves;
  return waves;
}
export const wavesLoaded = () => table !== null;

/** Node only: reads the wave table from the repository. */
export async function loadNodeWaves() {
  if (table) return table;
  const { readFile } = await import('node:fs/promises');
  return setWaves(await readFile(new URL('../../src/Ample.Audio/Instruments/MdaEPianoWaves.bin', import.meta.url)));
}

/** The ePiano as a running machine (MdaEPianoRenderer.Engine): notes { start, held, pitch, velocity } in frames of the take; render() goes on where it stood. */
export class EPianoEngine {
  constructor(k, notes, rate, length = Infinity, waves = table) {
    if (!waves) throw new Error('the ePiano wave table is not loaded');
    this.waves = waves;
    this.iFs = f(1 / rate);
    this.update(k);
    // the note-offs of a frame first, then its note-ons in the order of the notes (a stable sort)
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
    this.voice = Array.from({ length: VOICES }, () => ({ delta: 0, frac: 0, pos: 0, end: 0, loop: 0, note: 0, env: 0, dec: f(0.99), outL: 0, outR: 0 }));
    this.seek(0);
  }

  /** The original's update(): the values every sample reads, from the knobs. Called again while notes sound, it turns the knobs as the plugin's own would. */
  update(k) {
    this.k = k;
    const toInt = (x) => (k.nearest ? roundHalfEven(x) : Math.trunc(x));
    this.toInt = toInt;
    const iFs = this.iFs;
    this.size = toInt(f(f(12 * k.hardness) - 6));
    this.treb = f(f(f(4 * k.treble) * k.treble) - 1);
    const tfrq = k.treble > 0.5 ? 14000 : 5000;
    this.tfrq = f(1 - f(exp(f(-iFs * tfrq))));
    this.lmod = f(f(k.modulation + k.modulation) - 1);
    this.rmod = k.modulation < 0.5 ? -this.lmod : this.lmod;
    this.dlfo = f(f(f(6.283) * iFs) * f(exp(f(f(f(6.22) * k.lfoRate) - f(2.61)))));
    let velsens = f(f(1 + k.sensitivity) + k.sensitivity);
    if (k.sensitivity < 0.25) velsens = f(velsens - f(0.75 - f(3 * k.sensitivity)));
    this.velsens = velsens;
    this.width = f(f(0.03) * k.width);
    this.poly = 1 + toInt(f(f(31.9) * k.polyphony));
    this.fine = f(k.tune - 0.5);
    this.random = f(f(f(0.077) * k.detune) * k.detune);
    this.od = f(f(1.8) * k.overdrive);
  }

  /** Every voice silent, at `frame` (the state of frame 0: exact only at 0). */
  seek(frame) {
    for (const v of this.voice) Object.assign(v, { delta: 0, frac: 0, pos: 0, end: 0, loop: 0, note: 0, env: 0, dec: f(0.99), outL: 0, outR: 0 });
    this.tl = 0; this.tr = 0; this.lfo0 = 0; this.lfo1 = 1;
    this.active = 0;
    this.e = 0;
    while (this.e < this.events.length && this.events[this.e].at < frame) this.e++;
    this.position = frame;
  }

  /** A live note (an AudioWorklet): it starts or ends at the next frame rendered, after the notes of the take at that frame. */
  noteOn(note, velocity) { this.live.push({ note, velocity: clamp(Math.round(velocity), 1, 127) }); }
  noteOff(note) { this.live.push({ note, velocity: 0 }); }
  allOff() { for (const v of this.voice) if (v.env > 0) this.live.push({ note: v.note, velocity: 0 }); }

  /** Renders the next `n` frames into outL and outR (Float32Array), from offset `at`. */
  render(outL, outR, n = outL.length, at = 0) {
    const { waves, voice, events } = this;
    const od = this.od, tfrq = this.tfrq, treb = this.treb, dlfo = this.dlfo, lmod = this.lmod, rmod = this.rmod;
    for (let i = 0; i < n; i++) {
      const t = this.position;
      while (this.e < events.length && events[this.e].at === t) {
        this.event(events[this.e].note, events[this.e].velocity);
        this.e++;
      }
      if (this.live.length) { for (const x of this.live) this.event(x.note, x.velocity); this.live.length = 0; }
      let l = 0, r = 0;
      for (let v = 0; v < this.active; v++) {
        const V = voice[v];
        V.frac = (V.frac + V.delta) | 0;   // integer-based linear interpolation
        V.pos = (V.pos + (V.frac >> 16)) | 0;
        V.frac &= 0xffff;
        if (V.pos > V.end) V.pos = (V.pos - V.loop) | 0;
        const w = waves[V.pos];
        const s = (w + (Math.imul(V.frac, waves[V.pos + 1] - w) >> 16)) | 0;
        let x = f(f(V.env * s) / 32768);
        V.env = f(V.env * V.dec);   // envelope
        if (x > 0) {
          x = f(x - f(f(od * x) * x));   // overdrive
          if (x < -V.env) x = -V.env;
        }
        l = f(l + f(V.outL * x));
        r = f(r + f(V.outR * x));
      }
      this.tl = f(this.tl + f(tfrq * f(l - this.tl)));   // treble boost
      this.tr = f(this.tr + f(tfrq * f(r - this.tr)));
      r = f(r + f(treb * f(r - this.tr)));
      l = f(l + f(treb * f(l - this.tl)));
      this.lfo0 = f(this.lfo0 + f(dlfo * this.lfo1));   // LFO for tremolo and autopan
      this.lfo1 = f(this.lfo1 - f(dlfo * this.lfo0));
      l = f(l + f(f(l * lmod) * this.lfo1));
      r = f(r + f(f(r * rmod) * this.lfo1));
      outL[at + i] = l;
      outR[at + i] = r;
      this.position = t + 1;
      if (this.position % BLOCK === 0) this.endOfBlock();
    }
  }

  endOfBlock() {
    if (Math.abs(this.tl) < f(1e-10)) this.tl = 0;   // anti-denormal
    if (Math.abs(this.tr) < f(1e-10)) this.tr = 0;
    for (let v = 0; v < this.active; v++) {
      if (this.voice[v].env < SILENCE) { this.active--; Object.assign(this.voice[v], this.voice[this.active]); }
    }
  }

  event(note, velocity) {
    if (this.active === 0 && this.k.modulation > 0.5) { this.lfo0 = f(-0.7071); this.lfo1 = f(0.7071); }   // reset LFO phase
    const { voice, iFs, toInt } = this;
    if (velocity > 0) {
      let vl = 0;
      if (this.active < this.poly) vl = this.active++;
      else {
        let quietest = 99;
        for (let v = 0; v < this.poly; v++) if (voice[v].env < quietest) { quietest = voice[v].env; vl = v; }
      }
      const kk = (note - 60) * (note - 60);
      let l = f(this.fine + f(this.random * f((kk % 13) - 6.5)));   // random & fine tune
      let g = 0;
      while (note > HIGH[g / 3] + this.size) g += 3;   // find keygroup
      l = f(l + (note - ROOT[g / 3]));   // pitch
      l = f(f(32000 * iFs) * f(exp(0.05776226505 * l)));
      const V = voice[vl];
      V.delta = toInt(f(65536 * l));
      V.frac = 0;
      if (velocity > 48) g++;   // mid velocity sample
      if (velocity > 80) g++;   // high velocity sample
      V.pos = GROUPS[g][0];
      V.end = GROUPS[g][1] - 1;
      V.loop = GROUPS[g][2];
      V.env = f(f(3 + f(2 * this.velsens)) * f(exp(this.velsens * ln(f(f(0.0078) * velocity)))));   // velocity: pow(x, velsens)
      if (note > 60) V.env = f(V.env * f(exp(f(f(0.01) * (60 - note)))));   // high notes quieter
      V.note = note;
      let n = clamp(note, 12, 108);
      V.outR = f(VOLUME + f(f(VOLUME * this.width) * (n - 60)));
      V.outL = f(f(VOLUME + VOLUME) - V.outR);
      n = Math.max(n, 44);   // limit max decay length
      V.dec = f(exp(-iFs * exp(-1.0 + (0.03 * n) - f(2 * this.k.decay))));
    } else {
      for (const V of voice) if (V.note === note) V.dec = f(exp(-iFs * exp(6.0 + (0.01 * note) - (5.0 * this.k.release))));
    }
  }
}

const roundHalfEven = (x) => {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r;
};

/** Renders notes into two float channels of `length` frames (MdaEPianoRenderer.Render). */
export function renderEPiano(k, notes, rate, length) {
  const left = new Float32Array(length), right = new Float32Array(length);
  new EPianoEngine(k, notes, rate, length).render(left, right, length);
  return { left, right };
}
