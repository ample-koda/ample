// The values of a tracker block and its channel sections for the core while it plays: the twin of src/Ample.Audio/Tracker/TrackerControls.cs.
import { exp10 } from '../deterministic-math.mjs';
import { panPoints } from '../live-pan-auto.mjs';
import { curveOnSong } from './song-time.mjs';

/** The controls, with the numbers of the C# enum TrackerControl. */
export const CONTROL = Object.freeze({ Gain: 0, Pan: 1, Pitch: 2, Cutoff: 3 });
const KINDS = 4;

/** Whether a text is a curve. */
export const isCurve = (text) => /^\s*(auto|lfo|env)\(/.test(text);
const bad = (text) => new Error(`The automation '${text}' cannot be read (AMP5371).`);

/** One value in hundredths: a number, or a curve over the block's own time. It belongs to one player: it remembers where it was read last. */
export class TrackerCurve {
  constructor(constant, samples = null, values = null) {
    this.constant = constant; this.samples = samples; this.values = values; this.segment = 0;
  }

  static of(text, clock, min, max) {
    const points = panPoints(curveOnSong(text, clock.song), clock.samplesPerBar, clock.rate, true);
    if (!points) throw bad(text);
    const values = points.map((p) => Math.max(min, Math.min(max, Math.round(p.value * 100))));
    const raw = points.map((p) => Math.round(p.value * 100));
    return raw.every((v) => v === raw[0]) ? new TrackerCurve(values[0]) : new TrackerCurve(0, Float64Array.from(points, (p) => p.sample), Int32Array.from(values));
  }

  get moves() { return this.samples !== null; }

  /** The value at a frame of the block's own time, counted from its bar 1. */
  at(sample) {
    const s = this.samples, v = this.values;
    if (s === null) return this.constant;
    let n = this.segment;
    if (n > 0 && sample < s[n]) n = 0;
    while (n + 1 < s.length && sample >= s[n + 1]) n++;
    this.segment = n;
    if (sample < s[0]) return v[0];
    if (n + 1 >= s.length) return v[v.length - 1];
    return v[n] + Math.trunc((v[n + 1] - v[n]) * (sample - s[n]) / Math.max(1, s[n + 1] - s[n]));
  }
}

/** A gain in hundredths of a decibel as a factor; 0 dB is exactly 1. */
export const gainFactor = (hundredths) => (hundredths === 0 ? 1 : exp10(hundredths / 100 / 20));

/** What the core asks while it plays (ITrackerControls). values: [{ channel, what, text, value, min, max }] of readTrackerSettings. */
export class TrackerControls {
  constructor(values, channels, clock) {
    this.channels = channels; this.clock = clock;
    this.offset = 0;   // the frame of the block's own time that is frame 0 of the player
    this.lastDb = NaN; this.lastFactor = 1;
    this.curves = this.#read(values);
    // values that came while it plays: from the first frame that is asked after them the old value glides to the new one
    this.before = null; this.glideAt = -1;
  }

  #read(values) {
    const curves = new Array((this.channels + 1) * KINDS).fill(null);
    for (const v of values) {
      if (v.channel <= this.channels) curves[v.channel * KINDS + v.what] = v.text === null ? new TrackerCurve(v.value) : TrackerCurve.of(v.text, this.clock, v.min, v.max);
    }
    return curves;
  }

  /** Takes other values while it plays, when the core was told about the same channels and controls at the start. */
  tryReplace(values) {
    const next = this.#read(values);
    if (next.some((c, i) => (c === null) !== (this.curves[i] === null))) return false;
    this.before = this.curves;
    this.glideAt = -1;
    this.curves = next;
    return true;
  }

  has(channel, what) { return (this.curves[channel * KINDS + what] ?? null) !== null; }

  fill(channel, what, frame, values) {
    const at = channel * KINDS + what, curve = this.curves[at] ?? null;
    if (curve === null) { values.fill(what === CONTROL.Gain ? 1 : 0); return; }
    const from = this.offset + frame;
    if (this.before !== null && !this.#glides(from)) this.before = null;
    if (!curve.moves) values.fill(this.#value(channel, what, curve.at(0)));
    else for (let i = 0; i < values.length; i++) values[i] = this.#value(channel, what, curve.at(from + i));
    const old = this.before === null ? null : this.before[at] ?? null;
    if (old === null) return;
    const glide = Math.trunc(this.clock.rate / 100);
    for (let i = 0; i < values.length && from + i - this.glideAt < glide; i++) {
      const was = this.#value(channel, what, old.at(from + i));
      values[i] = was + Math.fround(Math.fround(Math.fround(values[i] - was) * (from + i - this.glideAt)) / glide);
    }
  }

  // whether a frame is in the glide; the first frame that is asked begins it, and a jump back ends it
  #glides(frame) {
    if (this.glideAt < 0) this.glideAt = frame;
    return frame >= this.glideAt && frame - this.glideAt < Math.trunc(this.clock.rate / 100);
  }

  #value(channel, what, hundredths) {
    if (what === CONTROL.Gain) {
      if (hundredths !== this.lastDb) { this.lastDb = hundredths; this.lastFactor = gainFactor(hundredths); }
      return Math.fround(this.lastFactor);
    }
    if (what === CONTROL.Pan) return Math.fround(hundredths / 10_000);
    return what === CONTROL.Pitch && channel === 0 ? hundredths : Math.fround(hundredths / 100);
  }
}
