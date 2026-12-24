// The twin of src/Ample.Tracker/Playing/PaulaBank.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Paula.cpp and Resampler.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { PaulaTables } from './paula-tables.g.mjs';

// The sound chip of the Amiga. It holds the last value it was given; each change starts a step without anything above the hearing range,
// and the output is the value minus what its last steps still lack.
export class PaulaBank {
  // Clocks of the chip per second, a PAL Amiga.
  static clock = 3546895;
  // The steps of one voice at once.
  static steps = 128;
  // Clocks between two looks at the sample.
  static apart = 4;
  static one = 4294967296.0;
  // What a voice is in a state: its value, its steps, the first of them, the clocks it still owes, then size and age of each.
  static words = 5 + PaulaBank.steps * 2;
  values = null;
  counts = null;
  firsts = null;
  owed = null;
  // clocks below one, out of the rate
  sizes = null;
  ages = null;
  rate = 0;
  whole = 0;
  // looks per frame
  rest = 0;
  // clocks per frame that are left, times the rate
  plain = null;
  light = null;

  constructor(score) {
    let voices = score.voices;
    this.rate = score.rate;
    this.values = new Int32Array(voices);
    this.counts = new Int32Array(voices);
    this.firsts = new Int32Array(voices);
    this.owed = new Int32Array(voices);
    this.sizes = new Int32Array(voices * PaulaBank.steps);
    this.ages = new Int32Array(voices * PaulaBank.steps);
    this.whole = Math.trunc(Math.trunc(PaulaBank.clock / this.rate) / PaulaBank.apart);
    this.rest = PaulaBank.clock - this.whole * PaulaBank.apart * this.rate;
    this.plain = score.amiga === 1 ? PaulaTables.A500 : score.amiga === 2 ? PaulaTables.A1200 : PaulaTables.Plain;
    this.light = score.amiga === 1 ? PaulaTables.A500Light : score.amiga === 2 ? PaulaTables.A1200Light : PaulaTables.Plain;
  }

  // All voices as at the start.
  reset() {
    this.values.fill(0);
    this.counts.fill(0);
    this.firsts.fill(0);
    this.owed.fill(0);
  }

  // A voice as at the start: a new note.
  clear(voice) {
    this.values[voice] = 0;
    this.counts[voice] = 0;
    this.firsts[voice] = 0;
    this.owed[voice] = 0;
  }

  // Gives the sound of a voice to another one.
  move(from, to) {
    this.values[to] = this.values[from];
    this.counts[to] = this.counts[from];
    this.firsts[to] = this.firsts[from];
    this.owed[to] = this.owed[from];
    for (let i = 0; i < PaulaBank.steps; i++) {
      this.sizes[to * PaulaBank.steps + i] = this.sizes[from * PaulaBank.steps + i];
      this.ages[to * PaulaBank.steps + i] = this.ages[from * PaulaBank.steps + i];
    }
  }

  // A value comes to the output of the chip.
  put(voice, value) {
    let change = value - this.values[voice];
    if (change === 0) return;
    let first = (this.firsts[voice] + PaulaBank.steps - 1) % PaulaBank.steps;
    this.firsts[voice] = first;
    if (this.counts[voice] < PaulaBank.steps) this.counts[voice]++;
    this.sizes[voice * PaulaBank.steps + first] = change;
    this.ages[voice * PaulaBank.steps + first] = 0;
    this.values[voice] = value;
  }

  // Time goes on by some clocks; the steps that have settled are forgotten.
  pass(voice, clocks) {
    let count = this.counts[voice], first = this.firsts[voice], at = voice * PaulaBank.steps;
    for (let i = 0; i < count; i++) {
      let place = at + (first + i) % PaulaBank.steps;
      this.ages[place] += clocks;
      if (this.ages[place] < PaulaTables.Length) continue;
      this.counts[voice] = i;
      return;
    }
  }

  output(voice, table) {
    let sum = this.values[voice] * 131072.0;
    let count = this.counts[voice], first = this.firsts[voice], at = voice * PaulaBank.steps;
    for (let i = 0; i < count; i++) {
      let place = at + (first + i) % PaulaBank.steps;
      sum -= table[this.ages[place]] * this.sizes[place];
    }

    return sum / 131072;
  }

  // Reads frames of a voice through the chip. The values that the chip looks at come from the reader.
  read(reader, voice, first, run, lit, scale) {
    let table = lit ? this.light : this.plain;
    for (let i = first; i < first + run; i++) {
      // most looks find the value that is there already: the clocks of those are counted and passed at once
      let waited = 0;
      for (let look = 0; look < this.whole; look++) {
        let value = reader.look(look, this.whole);
        if (value !== this.values[voice]) {
          if (waited > 0) this.pass(voice, waited);
          waited = 0;
          this.put(voice, value);
        }

        waited += PaulaBank.apart;
      }

      if (waited > 0) this.pass(voice, waited);

      this.owed[voice] += this.rest;
      let clocks = Math.trunc(this.owed[voice] / this.rate);
      if (clocks > 0) {
        this.put(voice, reader.look(this.whole, this.whole));
        this.pass(voice, clocks);
        this.owed[voice] -= clocks * this.rate;
      }

      reader.left[i] = this.output(voice, table) * scale;
      reader.stepOn();
    }
  }

  // Whether a voice has anything to keep.
  isUsed(voice) { return this.values[voice] !== 0 || this.counts[voice] !== 0 || this.owed[voice] !== 0; }

  // Writes a voice.
  save(voice, words, from) {
    words[from] = this.values[voice];
    words[from + 1] = this.counts[voice];
    words[from + 2] = this.firsts[voice];
    words[from + 3] = this.owed[voice];
    words[from + 4] = 0;
    for (let i = 0; i < PaulaBank.steps; i++) {
      let place = voice * PaulaBank.steps + (this.firsts[voice] + i) % PaulaBank.steps;
      words[from + 5 + i * 2] = i < this.counts[voice] ? this.sizes[place] : 0;
      words[from + 6 + i * 2] = i < this.counts[voice] ? this.ages[place] : 0;
    }
  }

  // Reads a voice; false when the words are none.
  load(voice, words, from) {
    let good = words[from] >= -32768 && words[from] <= 32767
      && words[from + 1] >= 0 && words[from + 1] <= PaulaBank.steps
      && words[from + 2] >= 0 && words[from + 2] < PaulaBank.steps && words[from + 3] >= 0 && words[from + 3] < this.rate;
    for (let i = 0; i < PaulaBank.steps; i++) {
      let size = words[from + 5 + i * 2], age = words[from + 6 + i * 2];
      good = good && size >= -65535 && size <= 65535 && age >= 0 && age < PaulaTables.Length;
    }

    if (!good) return false;
    this.values[voice] = words[from];
    this.counts[voice] = words[from + 1];
    this.firsts[voice] = words[from + 2];
    this.owed[voice] = words[from + 3];
    for (let i = 0; i < PaulaBank.steps; i++) {
      let place = voice * PaulaBank.steps + (this.firsts[voice] + i) % PaulaBank.steps;
      this.sizes[place] = words[from + 5 + i * 2];
      this.ages[place] = words[from + 6 + i * 2];
    }

    return true;
  }
}
