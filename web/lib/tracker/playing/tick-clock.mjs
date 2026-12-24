// The twin of src/Ample.Tracker/Playing/TickClock.cs: the same names, the same order of work, the same bits.
import { TempoMode } from '../model/profile.mjs';
import { bitsHigh, bitsJoin, bitsLow } from './bits.mjs';
import { K } from './layout.g.mjs';
import { TrackerTicks } from './options.mjs';
import { Wide, wideAdd, wideBit, wideCompare, wideCopy, wideDouble, wideMultiply, wideSet, wideSubtract } from './wide.mjs';

// Gives the frames of each tick without ever losing a part of one: a tick is a fraction, and what is left over goes to the next. Or as OpenMPT does it
// (TrackerTicks.OpenMpt), to the frame: GetTickDuration, Sndfile.cpp 1875-1926.
export class TickClock {
  // The numbers of the clock, by the names of K.
  state = new Int32Array(K.Size);
  work = new Int32Array(K.Size);
  sum = new Int32Array(Wide.Size);
  times = new Int32Array(Wide.Size);
  rate = 0;
  mode = 0;
  up = 0;
  down = 0;
  cuts = false;

  // A clock at a rate; factor above 1 plays faster.
  constructor(rate, mode, factor, ticks = TrackerTicks.Exact) {
    this.rate = rate;
    this.mode = mode;
    this.up = factor.numerator;
    this.down = factor.denominator;
    this.cuts = ticks === TrackerTicks.OpenMpt;
  }

  // Forgets everything.
  reset() { this.state.fill(0); }

  // Whether what is saved up in a state that was read is a part of a frame.
  get isPossible() { return this.loose >= 0 && this.loose < 1; }

  get loose() { return bitsJoin(this.state[K.Loose] >>> 0, this.state[K.Loose + 1] >>> 0); }

  // The frames of the next tick, at least 1.
  next(tempo, speed, rows, weight) {
    let high = Math.trunc(weight / 65536), low = (weight % 65536);
    let modern = this.mode === TempoMode.Modern;
    if (this.cuts && modern) return this.saved(tempo, speed, rows, weight);
    if (this.state[K.Tempo] !== tempo || (modern && (this.state[K.Speed] !== speed
      || this.state[K.Rows] !== rows || this.state[K.Weight] !== high || this.state[K.Weight + 1] !== low))) {
      this.change(tempo, speed, rows, weight);
      this.state[K.Weight] = high;
      this.state[K.Weight + 1] = low;
    }

    let frames = this.state[K.Step];
    if (!this.cuts) {
      wideAdd(this.state, K.Rem, this.state, K.Part);
      if (wideCompare(this.state, K.Rem, this.state, K.D) >= 0) {
        wideSubtract(this.state, K.Rem, this.state, K.D);
        frames++;
      }
    }

    return Math.max(1, frames);
  }

  // the modern tempo of OpenMPT: the same sums in the same doubles, so that a frame falls in the same tick
  saved(tempo, speed, rows, weight) {
    let exact = this.rate * (60.0 / (tempo / 10000.0 * (speed * rows)));
    exact = exact * weight / 16777216.0;
    if (this.up !== this.down) exact = exact * this.down / this.up;
    let frames = Math.trunc(Math.min(exact, 1073741824.0));
    let saved = this.loose + (exact - frames);
    if (saved >= 1) {
      frames++;
      saved--;
    }

    // past the longest tick there is nothing to save
    if (!(saved >= 0 && saved < 1)) saved = 0;
    this.state[K.Loose] = bitsHigh(saved) | 0;
    this.state[K.Loose + 1] = bitsLow(saved) | 0;
    return Math.max(1, frames);
  }

  change(tempo, speed, rows, weight) {
    let w = this.work;
    wideSet(w, K.N, this.rate);
    wideMultiply(w, K.N, this.mode === TempoMode.Classic ? 25000 : this.mode === TempoMode.Alternative ? 10000 : 600000);
    wideMultiply(w, K.N, this.down);
    wideSet(w, K.D, tempo);
    wideMultiply(w, K.D, this.up);
    if (this.mode === TempoMode.Modern) {
      wideMultiply(w, K.N, weight);
      wideMultiply(w, K.D, 1 * 2 ** 24);
      wideMultiply(w, K.D, speed);
      wideMultiply(w, K.D, rows);
    }

    // whole frames and what is left: long division, one bit at a time
    let step = 0;
    wideSet(w, K.Part, 0);
    for (let bit = 127; bit >= 0; bit--) {
      wideDouble(w, K.Part, wideBit(w, K.N, bit));
      step = Math.min(step * 2, 1 * 2 ** 40);
      if (wideCompare(w, K.Part, w, K.D) < 0) continue;
      wideSubtract(w, K.Part, w, K.D);
      step++;
    }

    // what was saved up keeps its size: rem' = floor(rem x D' / D)
    wideSet(w, K.Rem, 0);
    if (this.state[K.Tempo] !== 0) {
      wideSet(this.sum, 0, 0);
      wideCopy(this.state, K.Rem, this.times, 0);
      for (let bit = 127; bit >= 0; bit--) {
        wideDouble(w, K.Rem, 0);
        wideDouble(this.sum, 0, 0);
        if (wideBit(w, K.D, bit) !== 0) wideAdd(this.sum, 0, this.times, 0);
        for (let again = 0; again < 2 && wideCompare(this.sum, 0, this.state, K.D) >= 0; again++) {
          wideSubtract(this.sum, 0, this.state, K.D);
          TickClock.increase(w, K.Rem);
        }
      }
    }

    w[K.Step] = Math.min(step, 1 * 2 ** 30);
    w[K.Tempo] = tempo;
    w[K.Speed] = speed;
    w[K.Rows] = rows;
    w[K.Loose] = this.state[K.Loose];
    w[K.Loose + 1] = this.state[K.Loose + 1];
    for (let i = 0; i < K.Size; i++) this.state[i] = w[i];
  }

  static increase(a, at) {
    for (let i = 0; i < Wide.Size; i++) {
      a[at + i]++;
      if (a[at + i] < 65536) return;
      a[at + i] = 0;
    }
  }
}
