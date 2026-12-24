// The twin of src/Ample.Tracker/Formats/SampleCoding.cs: the same names, the same order of work, the same bits.
import { SampleStorage, trackerLoop } from '../model/sample.mjs';

// What became of the bytes of a sample.
export class DecodedSample {
  // The values, the channels next to each other.
  data = null;
  // The number of frames.
  frames = 0;
  // The bytes of the file that it took.
  used = 0;
  // Whether the file ended before the sample did.
  cut = false;

  // Makes it.
  constructor(data, frames, used, cut) {
    this.data = data;
    this.frames = frames;
    this.used = used;
    this.cut = cut;
  }
}

// Raw, delta and 4 bit samples, both ways. The left channel stands before the right one in every format.

// The bytes that raw or delta data of this size takes.
export function sampleCodingSizeOf(frames, channels, wide) { return frames * channels * (wide ? 2 : 1); }

// Raw or delta data. The frames are cut to what the file holds. Halves: 16 bit samples of which every byte is a step from the byte before
// it, as Poly Tracker stores them.
export function sampleCodingRead(b, at, frames, channels, wide, source, halves = false) {
  let width = wide ? 2 : 1;
  let there = b.left(at, frames * channels * width);
  let whole = Math.min(frames, channels === 1 ? Math.trunc(there / width) : there <= frames * width ? Math.trunc(there / width) : frames);
  let cut = there < frames * channels * width;
  if (cut) b.short = true;
  let data = new Int16Array(whole * channels);
  let delta = source.storage === SampleStorage.Delta;
  for (let c = 0; c < channels; c++) {
    let from = at + c * frames * width;
    let last = 0;
    for (let i = 0; i < whole; i++) {
      let p = from + i * width;
      if (p - at >= there) break;
      let v = !wide ? b.u8(p) : source.bigEndian ? b.u16Be(p) : b.u16(p);
      if (halves) {
        let low = (last + b.u8(p)) & 255;
        last = (low + b.u8(p + 1)) & 255;
        v = low | (last << 8);
      } else if (delta) {
        last += v;
        v = last;
      }

      if (source.unsigned) v ^= wide ? 0x8000 : 0x80;
      data[i * channels + c] = wide ? (v << 16 >> 16) : (v << 24 >> 24);
    }
  }

  return new DecodedSample(data, whole, there, cut);
}

// ModPlug's 4 bit samples: a table of 16 steps, then two steps a byte, the low half first. Always 8 bit.
export function sampleCodingReadAdpcm(b, at, frames, channels) {
  let there = Math.max(0, b.left(at + 16, Math.trunc((frames * channels + 1) / 2)));
  let most = Math.min(frames, Math.trunc(there * 2 / channels));
  let whole = most;
  let data = new Int16Array(whole * channels);
  for (let c = 0; c < channels; c++) {
    let last = 0;
    for (let i = 0; i < whole; i++) {
      let n = c * whole + i;
      let pair = b.u8(at + 16 + Math.trunc(n / 2));
      last += b.s8(at + ((n % 2) === 0 ? pair & 15 : pair >> 4));
      data[i * channels + c] = (last << 24 >> 24);
    }
  }

  return new DecodedSample(data, whole, 16 + there, whole < frames);
}

// The bytes of a sample as a format holds them.
export function sampleCodingWrite(data, frames, channels, wide, source) {
  let width = wide ? 2 : 1;
  let bytes = new Uint8Array(frames * channels * width);
  let delta = source.storage === SampleStorage.Delta;
  let at = 0;
  for (let c = 0; c < channels; c++) {
    let last = 0;
    for (let i = 0; i < frames; i++) {
      let v = data[i * channels + c];
      if (source.unsigned) v ^= wide ? 0x8000 : 0x80;
      if (delta) {
        let now = v;
        v -= last;
        last = now;
      }

      if (!wide) {
        bytes[at] = (v & 255);
      } else if (source.bigEndian) {
        bytes[at] = ((v >> 8) & 255);
        bytes[at + 1] = (v & 255);
      } else {
        bytes[at] = (v & 255);
        bytes[at + 1] = ((v >> 8) & 255);
      }

      at += width;
    }
  }

  return bytes;
}

// The loop when it lies in the sample, cut to it when it only ends too late; null when nothing is left of it.
export function sampleCodingFit(start, end, frames, kind) {
  let to = Math.min(end, frames);
  if (start < 0 || start >= to) return null;
  return trackerLoop(start, to, kind);
}
