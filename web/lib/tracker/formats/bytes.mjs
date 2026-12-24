// The twin of src/Ample.Tracker/Formats/Bytes.cs: the same names, the same order of work, the same bits.
import { int32BitsToSingle } from '../base.mjs';

// A file as a reader sees it: the only way to touch its bytes. A read past the end gives zeros and sets Short; it never throws.
export class Bytes {
  data = null;
  // The length of the file, which can be more than the bytes that are here (Sniff only looks at its head).
  length = 0;
  // Whether something was read that is not there.
  short = false;

  // Over the bytes of a file.
  constructor(data, size) {
    this.data = data;
    this.length = size;
  }

  // One byte.
  u8(at) {
    if (at >= 0 && at < this.data.length) return this.data[at];
    this.short = true;
    return 0;
  }

  // One signed byte.
  s8(at) { return (this.u8(at) << 24 >> 24); }

  // Two bytes, the low one first.
  u16(at) { return this.u8(at) | (this.u8(at + 1) << 8); }

  // Two bytes, the high one first.
  u16Be(at) { return (this.u8(at) << 8) | this.u8(at + 1); }

  // Two signed bytes, the low one first.
  s16(at) { return (this.u16(at) << 16 >> 16); }

  // Four bytes, the low one first.
  u32(at) { return this.u16(at) + this.u16(at + 2) * 65536; }

  // Four signed bytes, the low one first.
  s32(at) { return this.u16(at) | (this.u16(at + 2) << 16); }

  // Four bytes, the high one first.
  u32Be(at) { return this.u16Be(at) * 65536 + this.u16Be(at + 2); }

  // A number of 32 bits with a point, the low byte first.
  f32(at) { return int32BitsToSingle(this.s32(at)); }

  // How many bytes there are from a place on, at most what is asked.
  left(at, length) {
    if (at < 0 || at >= this.data.length || length <= 0) return 0;
    return Math.min(length, this.data.length - at);
  }

  // A copy of a piece; shorter when the file ends in it.
  take(at, length) {
    let n = this.left(at, length);
    if (n < length) this.short = true;
    let piece = new Uint8Array(n);
    if (n > 0) piece.set(this.data.subarray(at, at + n), 0);
    return piece;
  }

  // Whether these letters stand at a place.
  is(at, text) {
    if (at < 0 || at + text.length > this.data.length) return false;
    for (let i = 0; i < text.length; i++) {
      if (this.data[at + i] !== text[i].charCodeAt(0)) return false;
    }

    return true;
  }

  // Letters as they are, one byte each.
  ascii(at, length) {
    let text = '';
    for (let i = 0; i < length; i++) text += String.fromCharCode(this.u8(at + i));
    return text;
  }

  // Whether every byte of a piece has this value.
  all(at, length, value) {
    for (let i = 0; i < length; i++) {
      if (this.u8(at + i) !== value) return false;
    }

    return true;
  }
}
