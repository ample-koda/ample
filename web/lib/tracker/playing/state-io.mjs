// The twin of src/Ample.Tracker/Playing/StateWriter.cs: the same names, the same order of work, the same bits.
import { bitsHigh, bitsJoin, bitsLow, bitsOfFloat, bitsToFloat } from './bits.mjs';

// Writes the words of a state, or only counts them.
export class StateWriter {
  // The words; an empty list only counts.
  words = null;
  // How many were written.
  count = 0;

  constructor(size) {
    this.words = new Array(size).fill(null);
  }

  put(word) {
    if (this.count < this.words.length) this.words[this.count] = word;
    this.count++;
  }

  putDouble(value) {
    this.put(bitsHigh(value));
    this.put(bitsLow(value));
  }

  putInts(values) {
    for (let i = 0; i < values.length; i++) this.put(values[i]);
  }

  putDoubles(values) {
    for (let i = 0; i < values.length; i++) this.putDouble(values[i]);
  }

  // Numbers of 32 bits, one in a word.
  putFloats(values) {
    for (let i = 0; i < values.length; i++) this.put(bitsOfFloat(values[i]));
  }

  // Bytes: how many, then six in a word.
  putBytes(bytes) {
    this.put(bytes.length);
    for (let i = 0; i < bytes.length; i += 6) {
      let word = 0, weight = 1;
      for (let b = 0; b < 6; b++) {
        word += (i + b < bytes.length ? bytes[i + b] : 0) * weight;
        weight *= 256;
      }

      this.put(word);
    }
  }

  // Leaves room for a part that writes itself.
  room(size) {
    let at = this.count;
    this.count += size;
    return at;
  }
}

// Reads the words of a state. A word that cannot be there makes the whole reading bad; what was read then does not matter.
export class StateReader {
  // False after the first word that is wrong.
  good = true;
  // The place of the next word.
  at = 0;
  words = null;
  end = 0;

  constructor(words, from, end) {
    this.words = words;
    this.at = from;
    this.end = end;
  }

  // The next word, which lies between two numbers.
  take(low, high) {
    if (this.at >= this.end || this.words[this.at] < low || this.words[this.at] > high) {
      this.good = false;
      this.at++;
      return low;
    }

    return this.words[this.at++];
  }

  takeInt(low, high) { return this.take(low, high); }

  takeDouble() {
    let high = this.take(0, 4294967295), low = this.take(0, 4294967295);
    let value = bitsJoin(high, low);
    if (Number.isFinite(value)) return value;
    this.good = false;
    return 0;
  }

  takeInts(values) {
    for (let i = 0; i < values.length; i++) values[i] = this.takeInt(-2147483648, 2147483647);
  }

  takeDoubles(values) {
    for (let i = 0; i < values.length; i++) values[i] = this.takeDouble();
  }

  takeFloats(values) {
    for (let i = 0; i < values.length; i++) values[i] = bitsToFloat(this.take(0, 4294967295));
  }

  takeBytes() {
    let count = this.takeInt(0, 2147483647);
    if (!this.fits(Math.trunc((count + 5) / 6))) return Uint8Array.of();
    let bytes = new Uint8Array(count);
    for (let i = 0; i < count; i += 6) {
      let word = this.take(0, 281474976710655);
      for (let b = 0; b < 6 && i + b < count; b++) {
        bytes[i + b] = ((word % 256) & 255);
        word = Math.trunc(word / 256);
      }
    }

    return bytes;
  }

  // Whether so many words are left; without them the reading is bad.
  fits(size) {
    if (this.good && this.at + size <= this.end) return true;
    this.good = false;
    return false;
  }

  // True when everything was good and nothing is left.
  get isWhole() { return this.good && this.at === this.end; }
}
