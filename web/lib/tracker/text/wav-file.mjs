// The twin of src/Ample.Tracker/Text/WavFile.cs: the same names, the same order of work, the same bits.
import { Bytes } from '../formats/bytes.mjs';
import { sampleCodingFit } from '../formats/sample-coding.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { LoopKind, SampleEncoding } from '../model/sample.mjs';

// What a WAV file holds.
export class WavSound {
  // Why it cannot be read; empty when it can.
  error = null;
  // One or two.
  channels = 1;
  // Frames per second.
  rate = 0;
  // Whether the file has more than 8 bits.
  wide = false;
  // Whether it had more than 16 bits, which were rounded.
  rounded = false;
  // The values; those of a file of 8 bits are -128 to 127.
  data = Int16Array.of();
  // The loop.
  loop = null;
  // The loop while the key is held.
  sustain = null;

  // Makes it.
  constructor(error) {
    this.error = error;
  }
}

// Reads and writes WAV files.

// Reads a file: 8, 16, 24 or 32 bits, whole or with a point, one or two channels.
export function wavFileRead(file) {
  let b = new Bytes(file, file.length);
  if (!b.is(0, 'RIFF') || !b.is(8, 'WAVE')) return new WavSound('it does not start as a WAV file does');
  let at = 12, sound = -1, size = 0, loops = -1;
  let tag = 0, channels = 0, rate = 0, bits = 0;
  while (b.left(at, 8) === 8) {
    let length = b.u32(at + 4);
    if (b.is(at, 'fmt ')) {
      tag = b.u16(at + 8);
      channels = b.u16(at + 10);
      rate = Math.min(b.u32(at + 12), ModelLimits.Rate);
      bits = b.u16(at + 22);
      if (tag === 0xFFFE && length >= 40) tag = b.u16(at + 32);
    } else if (b.is(at, 'data') && sound < 0) {
      sound = at + 8;
      size = Math.min(length, b.length - sound);
    } else if (b.is(at, 'smpl') && length >= 36) {
      loops = at + 8;
    }

    at += 8 + length + length % 2;
  }

  let whole = tag === 1 && (bits === 8 || bits === 16 || bits === 24 || bits === 32), point = tag === 3 && (bits === 32 || bits === 64);
  if (channels === 0) return new WavSound('it has no fmt part');
  if (sound < 0) return new WavSound('it has no data part');
  if (!whole && !point) {
    return new WavSound(`it is packed in a way that is not read (kind ${tag}, ${bits} bits); PCM of 8 to 32 bits and 32-bit float are read`);
  }
  if (channels > 2) return new WavSound(`it has ${channels} channels; a tracker sample has one or two`);
  let unit = Math.trunc(bits / 8), count = Math.trunc(Math.trunc(size / unit) / channels) * channels;
  let data = new Int16Array(count);
  for (let i = 0; i < count; i++) {
    let p = sound + i * unit;
    data[i] = bits === 8 ? ((b.u8(p) - 128) << 16 >> 16) : bits === 16 ? (b.s16(p) << 16 >> 16) : wavFileNear(point ? wavFilePoint(b, p,
      bits) : bits === 24 ? (b.s16(p + 1) * 256.0 + b.u8(p)) / 256 : b.s32(p) / 65536.0);
  }

  let frames = Math.trunc(count / channels), many = loops < 0 ? 0 : Math.min(b.u32(loops + 28), 2);
  let one = many > 0 ? wavFileLoop(b, loops + 36, frames) : null, two = many > 1 ? wavFileLoop(b, loops + 60, frames) : null;
  return Object.assign(new WavSound(''), { channels, rate, wide: bits > 8, rounded: bits > 16, data, loop: many > 1 ? two : one,
    sustain: many > 1 ? one : null });
}

export function wavFilePoint(b, at, bits) {
  if (bits === 32) return b.f32(at) * 32768;
  let high = b.u32(at + 4), low = b.u32(at);
  let power = (Math.trunc(high / 1048576) % 2048);
  if (power === 0 || power === 2047) return 0;
  let v = (high % 1048576 * 4294967296.0 + low) / 4503599627370496.0 + 1;
  for (let i = power; i < 1023 && v > 0; i++) v /= 2;
  for (let i = 1023; i < power && v < 100000; i++) v *= 2;
  return (high >= 2147483648 ? -v : v) * 32768;
}

// The nearest whole value of 16 bits, the even one of two that are as near.
export function wavFileNear(v) {
  if (!(v > -32768)) return v <= -32768 ? (-32768 << 16 >> 16) : (0 << 16 >> 16);
  if (v >= 32767) return 32767;
  let low = Math.floor(v), rest = v - low;
  let n = (low | 0);
  return ((rest > 0.5 || (rest === 0.5 && (n & 1) !== 0) ? n + 1 : n) << 16 >> 16);
}

export function wavFileLoop(b, at, frames) { return sampleCodingFit(b.u32(at + 8), b.u32(at + 12) + 1, frames,
  b.u32(at + 4) === 1 ? LoopKind.PingPong : LoopKind.Forward); }

// Writes a sample: the same bytes on every machine.
export function wavFileWrite(s) {
  let wide = s.encoding === SampleEncoding.Pcm16;
  let unit = wide ? 2 : 1, loops = (s.loop === null ? 0 : 1) + (s.sustain === null ? 0 : 1);
  let data = s.data;
  let size = data.length * unit, extra = loops > 0 ? 44 + loops * 24 : 0, rate = Math.max(1, s.c5Rate);
  let file = new Uint8Array(44 + extra + size + size % 2);
  wavFileLetters(file, 0, 'RIFF');
  wavFileNumber(file, 4, file.length - 8);
  wavFileLetters(file, 8, 'WAVEfmt ');
  wavFileNumber(file, 16, 16);
  file[20] = 1;
  file[22] = (s.channels & 255);
  wavFileNumber(file, 24, rate);
  wavFileNumber(file, 28, rate * s.channels * unit);
  file[32] = ((s.channels * unit) & 255);
  file[34] = ((unit * 8) & 255);
  let at = 36;
  if (loops > 0) {
    wavFileLetters(file, at, 'smpl');
    wavFileNumber(file, at + 4, 36 + loops * 24);
    wavFileNumber(file, at + 16, (Math.trunc(Math.floor(1e9 / rate)) + 0));
    wavFileNumber(file, at + 20, 60);
    wavFileNumber(file, at + 36, loops);
    let p = at + 44, n = 0;
    if (s.sustain !== null && s.loop !== null) wavFileWriteLoop(file, p + 24 * n++, n, s.sustain);
    wavFileWriteLoop(file, p + 24 * n, n + 1, s.loop !== null ? s.loop : s.sustain);
    at += extra;
  }

  wavFileLetters(file, at, 'data');
  wavFileNumber(file, at + 4, size);
  at += 8;
  for (let i = 0; i < data.length; i++) {
    let v = data[i];
    if (!wide) {
      file[at + i] = ((v + 128) & 255);
      continue;
    }

    file[at + i * 2] = (v & 255);
    file[at + i * 2 + 1] = ((v >> 8) & 255);
  }

  return file;
}

export function wavFileWriteLoop(file, at, number, loop) {
  wavFileNumber(file, at, number);
  wavFileNumber(file, at + 4, loop.kind === LoopKind.PingPong ? 1 : 0);
  wavFileNumber(file, at + 8, loop.start);
  wavFileNumber(file, at + 12, loop.end - 1);
}

export function wavFileLetters(file, at, text) {
  for (let i = 0; i < text.length; i++) file[at + i] = text[i].charCodeAt(0);
}

export function wavFileNumber(file, at, v) {
  for (let i = 0; i < 4; i++) {
    file[at + i] = ((v % 256) & 255);
    v = Math.trunc(v / 256);
  }
}
