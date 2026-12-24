// The bars of a clip in the ticks of its notes text (ppq ticks in a quarter note). A clip counts its bars from the bar it is placed at, and in a song with later
// meters (meter 7/8 at 9) they are not all of one length; everything that turns a tick into a bar, or a bar into a tick, asks this. Pure, no DOM.
// Tested in web/lib/test/bar-ticks.test.mjs.
import { ClipBars } from './clip-bars.mjs';
import { barBeats } from './meter.mjs';

const MICRO = 1e6;

export class BarTicks {
  /** bars: ClipBars (clip-bars.mjs); ppq: the ticks of a quarter note. */
  constructor(bars, ppq) {
    this.ppq = ppq;
    this.stretches = bars.stretches.map((s) => ({ bar: s.bar, start: (s.start * ppq) / MICRO, length: (s.length * ppq) / MICRO }));
  }

  /** Bars that all have one length, in quarter-note beats. */
  static ofBeats(beatsPerBar, ppq) { return new BarTicks(ClipBars.ofBeats(beatsPerBar), ppq); }

  /** Whether all bars have one length. */
  get even() { return this.stretches.length === 1; }

  #ofBar(bar) {
    let found = this.stretches[0];
    for (const s of this.stretches) if (s.bar <= bar) found = s;
    return found;
  }

  /** The ticks in a bar (from 1). */
  length(bar) { return this.#ofBar(bar).length; }

  /** The tick where a bar starts. */
  start(bar) { const s = this.#ofBar(bar); return s.start + (bar - s.bar) * s.length; }

  /** The tick of a place in bars (2.5: half way through bar 2). */
  tickAt(bars) { const bar = Math.floor(bars); return this.start(bar) + (bars - bar) * this.length(bar); }

  /** The place of a tick in bars. */
  barsAt(tick) { const at = this.place(tick); return at.bar + at.start / this.length(at.bar); }

  /** The bar of a tick and the place in it. */
  place(tick) {
    let found = this.stretches[0];
    for (const s of this.stretches) if (s.start <= tick) found = s;
    const bars = Math.floor((tick - found.start) / found.length);
    return { bar: found.bar + bars, start: tick - found.start - bars * found.length };
  }

  /** The bar that holds a tick. */
  bar(tick) { return this.place(tick).bar; }

  /** How many bars a stretch from the start of the clip needs (0 for nothing). */
  count(tick) { const at = this.place(tick); return at.start > 0 ? at.bar : at.bar - 1; }

  /**
   * The nearest line of a grid in whole ticks (the grid keeps its fraction, a triplet is not a whole number of ticks): counted from the start of the clip,
   * or in a song with later meters from the start of the bar.
   */
  snap(tick, grid) {
    if (this.even) return Math.round(Math.round(tick / grid) * grid);
    const at = this.place(tick), start = tick - at.start;
    return Math.min(start + Math.round(Math.round(at.start / grid) * grid), this.start(at.bar + 1));
  }

  /** A stretch cut at the bar lines: [{ at, bar, start, length }]. */
  pieces(at, length) {
    const out = [];
    for (let tick = at; tick < at + length;) {
      const { bar, start } = this.place(tick), part = Math.min(at + length - tick, this.length(bar) - start);
      out.push({ at: tick, bar, start, length: part });
      tick += part;
    }
    return out;
  }

  /** The first beat (a whole quarter note from the start of its bar) at or after a tick: { at, first } (first: the first beat of a bar). */
  beatFrom(tick) {
    const { bar, start } = this.place(tick), beats = Math.ceil(start / this.ppq), at = tick - start + beats * this.ppq;
    if (at < this.start(bar + 1)) return { at, first: beats === 0 };
    return { at: this.start(bar + 1), first: true };
  }
}

/** The bars of a notes model: its own (`time`, given to parse) or the bars of the open song, all of one length. */
export const ticksOf = (model) => model.time ?? BarTicks.ofBeats(barBeats(), model.ppq);
