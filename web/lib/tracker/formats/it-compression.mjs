// The twin of src/Ample.Tracker/Formats/ItCompression.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/ITCompression.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken } from '../base.mjs';
import { DecodedSample } from './sample-coding.mjs';

// The packed samples of Impulse Tracker 2.14 and 2.15: differences (of differences) in numbers of a width that changes as it goes.

// Unpacks a sample. A block that breaks off is followed by the next one, an empty one ends the channel, and what is missing at the end is
// silent. Every block costs its bytes, whatever it gives: all samples of a file together may read ReadContext.packedLimit.
export function itCompressionUnpack(r, at, frames, channels, wide, twice) {
  let b = r.file;
  let block = wide ? 0x4000 : 0x8000;
  let whole = Math.min(frames, b.left(at, Number.MAX_SAFE_INTEGER) * 8);
  let data = new Int16Array(whole * channels);
  let p = at;
  let cut = whole < frames;
  for (let c = 0; c < channels; c++) {
    let done = 0;
    while (done < whole) {
      let size = b.u16(p), count = Math.min(block, whole - done);
      checkToken(r.token);
      r.packedBytes += 2 + size;
      if (b.left(p, 2) < 2 || size === 0 || r.packedBytes > r.packedLimit) {
        cut = true;
        break;
      }

      let made = itCompressionBlock(b, p + 2, size, data, done * channels + c, channels, count, wide, twice);
      if (made < count) cut = true;
      done += made;
      p += 2 + size;
    }
  }

  return new DecodedSample(data, whole, p - at, cut);
}

// Gives how many frames the block really has.
export function itCompressionBlock(b, at, size, data, to, step, count, wide, twice) {
  let bits = wide ? 16 : 8, top = bits + 1, half = wide ? 8 : 4, fetch = wide ? 4 : 3, width = top;
  let there = b.left(at, size), next = 0, buffer = 0, held = 0, first = 0, second = 0, made = 0;
  while (made < count) {
    if (width < 1 || width > top) return made;
    while (held < width) {
      if (next >= there) return made;
      buffer |= b.u8(at + next++) << held;
      held += 8;
    }

    let v = buffer & ((1 << width) - 1);
    buffer >>= width;
    held -= width;
    if (width < 7) {
      if (v === 1 << (width - 1)) {
        while (held < fetch) {
          if (next >= there) return made;
          buffer |= b.u8(at + next++) << held;
          held += 8;
        }

        let n = (buffer & ((1 << fetch) - 1)) + 1;
        buffer >>= fetch;
        held -= fetch;
        width = n < width ? n : n + 1;
        continue;
      }
    } else if (width < top) {
      let border = (((1 << bits) - 1) >> (top - width)) - half;
      if (v > border && v <= border + 2 * half) {
        let n = v - border;
        width = n < width ? n : n + 1;
        continue;
      }
    } else if ((v & (1 << (top - 1))) !== 0) {
      width = (v & ((1 << (top - 1)) - 1)) + 1;
      continue;
    }

    let shift = 32 - Math.min(width, bits);
    first += (v << shift) >> shift;
    second += first;
    let value = twice ? second : first;
    data[to] = wide ? (value << 16 >> 16) : (value << 24 >> 24);
    to += step;
    made++;
  }

  return made;
}

// Packs one channel of a sample, every block as small as it can be.
export function itCompressionPack(data, channel, channels, frames, wide, twice, token) {
  let block = wide ? 0x4000 : 0x8000;
  let bytes = [];
  for (let from = 0; from < frames; from += block) {
    checkToken(token);
    let count = Math.min(block, frames - from);
    let steps = itCompressionSteps(data, from, channel, channels, count, wide, twice);
    let packed = itCompressionSqueeze(steps, wide);
    bytes.push((packed.length & 255));
    bytes.push(((packed.length >> 8) & 255));
    for (let i = 0; i < packed.length; i++) bytes.push(packed[i]);
  }

  return Uint8Array.from(bytes);
}

export function itCompressionSteps(data, from, channel, channels, count, wide, twice) {
  let steps = new Int32Array(count);
  for (let round = 0; round < (twice ? 2 : 1); round++) {
    let last = 0;
    for (let i = 0; i < count; i++) {
      let v = round === 0 ? data[(from + i) * channels + channel] : steps[i], d = v - last;
      last = v;
      steps[i] = wide ? (d << 16 >> 16) : (d << 24 >> 24);
    }
  }

  return steps;
}

// The smallest width that can hold a step.
export function itCompressionNeed(step, top, half) {
  for (let w = 1; w < top; w++) {
    let edge = 1 << (w - 1), spare = w < 7 ? 0 : half, low = w < 7 ? 1 - edge : half - edge;
    if (step >= low && step <= edge - 1 - spare) return w;
  }

  return top;
}

// A change costs what the width before it takes, whatever it changes to: so the best way to reach every width is known at each step.
export function itCompressionSqueeze(steps, wide) {
  let top = wide ? 17 : 9, half = wide ? 8 : 4, fetch = wide ? 4 : 3, count = steps.length;
  let cost = new Float64Array(top + 1);
  let cameFrom = new Uint8Array(count * (top + 1));
  for (let w = 1; w < top; w++) cost[w] = 1e12;
  for (let i = 0; i < count; i++) {
    let cheapest = top;
    let change = 1e12;
    for (let w = 1; w <= top; w++) {
      let c = cost[w] + w + (w < 7 ? fetch : 0);
      if (c >= change) continue;
      change = c;
      cheapest = w;
    }

    let need = itCompressionNeed(steps[i], top, half);
    for (let w = 1; w <= top; w++) {
      let stay = cost[w] <= change;
      cameFrom[i * (top + 1) + w] = ((stay ? w : cheapest) & 255);
      cost[w] = w < need ? 1e12 : (stay ? cost[w] : change) + w;
    }
  }

  let best = top;
  for (let w = 1; w <= top; w++) {
    if (cost[w] < cost[best]) best = w;
  }

  let widths = new Uint8Array(count);
  for (let i = count - 1; i >= 0; i--) {
    widths[i] = (best & 255);
    best = cameFrom[i * (top + 1) + best];
  }

  return itCompressionBits(steps, widths, top, half, fetch);
}

export function itCompressionBits(steps, widths, top, half, fetch) {
  let bytes = [];
  let buffer = 0, held = 0, width = top;
  for (let i = 0; i < steps.length; i++) {
    let want = widths[i];
    if (want !== width) {
      let n = want < width ? want : want - 1;
      if (width < 7) {
        buffer |= (1 << (width - 1)) << held;
        held += width;
        buffer |= (n - 1) << held;
        held += fetch;
      } else {
        let border = (((1 << (top - 1)) - 1) >> (top - width)) - half;
        buffer |= (width < top ? border + n : (1 << (top - 1)) | (want - 1)) << held;
        held += width;
      }

      while (held >= 8) {
        bytes.push((buffer & 255));
        buffer >>= 8;
        held -= 8;
      }

      width = want;
    }

    buffer |= (steps[i] & ((1 << Math.min(width, top - 1)) - 1)) << held;
    held += width;
    while (held >= 8) {
      bytes.push((buffer & 255));
      buffer >>= 8;
      held -= 8;
    }
  }

  if (held > 0) bytes.push((buffer & 255));
  return Uint8Array.from(bytes);
}
