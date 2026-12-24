// The twin of src/Ample.Tracker/Formats/ByteWriter.cs: the same names, the same order of work, the same bits.
import { singleToInt32Bits } from '../base.mjs';
import { textCodecEncode } from './text-codec.mjs';

// A file that is being written, numbers with the low byte first unless the name says otherwise.
export class ByteWriter {
  data = new Uint8Array(4096);
  // How many bytes there are, which is where the next one goes.
  length = 0;

  need(more) {
    if (this.length + more <= this.data.length) return;
    let wider = new Uint8Array(Math.min(2147483647 - 64, Math.max(this.data.length * 2, this.length + more)));
    wider.set(this.data.subarray(0, this.length), 0);
    this.data = wider;
  }

  u8(v) {
    this.need(1);
    this.data[this.length] = (v & 255);
    this.length++;
  }

  u16(v) {
    this.u8(v & 255);
    this.u8((v >> 8) & 255);
  }

  u16Be(v) {
    this.u8((v >> 8) & 255);
    this.u8(v & 255);
  }

  // A number of 0 to 4,294,967,295.
  u32(v) {
    this.u16((v % 65536));
    this.u16(Math.trunc(v / 65536));
  }

  // A number that may be below zero.
  s32(v) {
    this.u16(v & 0xFFFF);
    this.u16((v >> 16) & 0xFFFF);
  }

  f32(v) { this.s32(singleToInt32Bits(Math.fround(v))); }

  put(bytes) {
    this.need(bytes.length);
    this.data.set(bytes.subarray(0, bytes.length), this.length);
    this.length += bytes.length;
  }

  // A mark of plain letters.
  ascii(text) {
    for (let i = 0; i < text.length; i++) this.u8(text[i].charCodeAt(0));
  }

  // A text in a field of a fixed length.
  field(text, page, length) { this.put(textCodecEncode(text, page, length).data); }

  // The same with spaces behind it, as FastTracker 2 writes a name. Gives the length of the name.
  spaced(text, page, length) {
    let data = textCodecEncode(text, page, length).data;
    let used = length;
    while (used > 0 && data[used - 1] === 0) data[--used] = 32;
    this.put(data);
    return used;
  }

  // The same byte a number of times.
  fill(count, value) {
    for (let i = 0; i < count; i++) this.u8(value);
  }

  // Zeros up to a multiple of a number.
  align(unit) {
    while (this.length % unit !== 0) this.u8(0);
  }

  // Changes a byte that was written before.
  u8At(at, v) { this.data[at] = (v & 255); }

  // Changes 2 bytes that were written before.
  u16At(at, v) {
    this.data[at] = ((v & 255) & 255);
    this.data[at + 1] = (((v >> 8) & 255) & 255);
  }

  // Changes 4 bytes that were written before.
  u32At(at, v) {
    this.u16At(at, (v % 65536));
    this.u16At(at + 2, Math.trunc(v / 65536));
  }

  // All of it.
  toArray() {
    let whole = new Uint8Array(this.length);
    whole.set(this.data.subarray(0, this.length), 0);
    return whole;
  }
}
