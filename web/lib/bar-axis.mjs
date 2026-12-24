// The bars of a song on a screen. A bar is as wide as it is long in quarter notes: bars of one meter are all of one width, a bar of 7/8 in a song in 4/4 is an
// eighth narrower. Tempos do not change a width: the axis is musical time, and seconds are asked of the places of the song. Every ruler, clip, cursor and drag
// of the arrangement, the playlist and the sequencer uses one of these, so a line lies where the bar starts (T-24). Pure.
import { SongPlaces } from './song-places.mjs';

export class BarAxis {
  /** @param {SongPlaces} places of the song (or of a clip) @param {number} barWidth the width of a bar in the meter the song starts with */
  constructor(places, barWidth) {
    this.places = places ?? new SongPlaces(null);
    this.barWidth = barWidth;
    /** Whether every bar has the same width. */
    this.even = !this.places.changes || this.places.bars.even;
  }

  /** Where a bar starts; 2.5 is halfway bar 2. Bar 1 is at 0. */
  x(bar) { return this.even ? (bar - 1) * this.barWidth : (this.places.quartersAt(bar) / this.places.beatsPerBar) * this.barWidth; }

  /** The width of a number of bars from a bar on. */
  width(bar, bars) { return this.even ? bars * this.barWidth : this.x(bar + bars) - this.x(bar); }

  /** The place under an x, as a bar with a fraction; 1 is the start. */
  barAt(x) { return this.even ? 1 + x / this.barWidth : this.places.barsOfQuarters((x / this.barWidth) * this.places.beatsPerBar); }

  /** The bar an x lies in, from 1. */
  barIn(x) { return Math.max(1, Math.floor(this.barAt(Math.max(0, x)) + 1e-9)); }

  /** How many whole bars something that starts at `bar` moves when it is dragged `dx` pixels. */
  moved(bar, dx) { return this.even ? Math.round(dx / this.barWidth) : Math.round(this.barAt(this.x(bar) + dx)) - bar; }

  /** The seconds from the start of the song at an x, and the x at such a time. */
  secondsAtX(x) { return this.places.secondsAt(this.barAt(x)); }

  xAtSeconds(seconds) { return this.x(this.places.barsAt(seconds)); }

  /** Whether a take is a straight stretch on this axis: a waveform then needs no other sampling. */
  get straight() { return !this.places.changes; }

  /** The bar lines as a background: { image, size }; image is '' when the style sheet's own line can repeat. */
  lines(bars) {
    if (this.even) return { image: '', size: `${this.barWidth}px 100%` };
    const stops = [];
    for (let bar = 1; bar <= bars; bar++) {
      const from = this.x(bar), to = this.x(bar + 1);
      stops.push(`var(--line) ${round(from)}px ${round(from + 1)}px`, `transparent ${round(from + 1)}px ${round(to)}px`);
    }
    return { image: `linear-gradient(to right,${stops.join(',')})`, size: '100% 100%' };
  }
}

const round = (value) => Math.round(value * 100) / 100;

/** Puts the bar lines of an axis on an element whose style sheet draws one line per repeat of its background. */
export function drawBarLines(element, axis, bars) {
  const { image, size } = axis.lines(bars);
  element.style.backgroundSize = size;
  if (image) element.style.backgroundImage = image;
}

/** The first bars that get a text on a ruler: every `step` bars, and every bar where the meter changes. */
export function labelledBars(axis, bars, step) {
  const found = [];
  let meter = axis.places.meterAt(1).join('/');
  for (let bar = 1; bar <= bars; bar++) {
    const here = axis.even ? meter : axis.places.meterAt(bar).join('/');
    if ((bar - 1) % step === 0 || here !== meter) found.push(bar);
    meter = here;
  }
  return found;
}

/** The peaks of a take ([low, high] pairs over `seconds`) drawn on an axis whose bars are not of one length in time: the same pairs, one per pixel of x..x + width. */
export function peaksOnAxis(pairs, seconds, axis, x, width, startSeconds) {
  const count = pairs.length / 2, columns = Math.max(1, Math.round(width)), out = new Array(columns * 2).fill(0);
  const at = (px) => ((axis.secondsAtX(x + px) - startSeconds) / seconds) * count;
  let from = at(0);
  for (let c = 0; c < columns; c++) {
    const to = at(c + 1);
    let low = 0, high = 0;
    for (let i = Math.max(0, Math.floor(from)); i < Math.min(count, Math.max(Math.floor(from) + 1, Math.ceil(to))); i++) {
      low = Math.min(low, pairs[i * 2]);
      high = Math.max(high, pairs[i * 2 + 1]);
    }
    out[c * 2] = low;
    out[c * 2 + 1] = high;
    from = to;
  }
  return out;
}
