// The float take of ample 2 (twin of FloatTake.cs and FloatMaster.cs): samples kept between blocks as 32-bit floats (1.0 is full scale),
// read by a 16-bit block as the nearest step, and rounded once by the master with TPDF dither keyed by the frame of the song.
import { gainFromCentiDb } from './fixed-math.mjs';
import { truePeaksOfFrames } from './true-peak.mjs';

const FLOAT_FORMAT = 3;

/** Whether WAV bytes (Uint8Array) hold 32-bit float samples (FloatTake.Is). */
export function isFloatTake(bytes) {
  if (bytes.length < 44 || String.fromCharCode(bytes[0], bytes[1], bytes[2], bytes[3]) !== 'RIFF') return false;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  return view.getInt16(20, true) === FLOAT_FORMAT && view.getInt16(34, true) === 32;
}

/** Encodes one or two Float32Array channels as a float WAV with the canonical 44-byte header (FloatTake.Encode). */
export function encodeFloatTake(left, right, sampleRate) {
  const channels = right ? 2 : 1, dataBytes = left.length * channels * 4, bytes = new Uint8Array(44 + dataBytes), view = new DataView(bytes.buffer);
  const ascii = (at, text) => { for (let i = 0; i < text.length; i++) bytes[at + i] = text.charCodeAt(i); };
  ascii(0, 'RIFF'); view.setInt32(4, 36 + dataBytes, true); ascii(8, 'WAVEfmt '); view.setInt32(16, 16, true);
  view.setInt16(20, FLOAT_FORMAT, true); view.setInt16(22, channels, true); view.setInt32(24, sampleRate, true);
  view.setInt32(28, sampleRate * channels * 4, true); view.setInt16(32, channels * 4, true); view.setInt16(34, 32, true);
  ascii(36, 'data'); view.setInt32(40, dataBytes, true);
  for (let i = 0; i < left.length; i++) {
    view.setFloat32(44 + i * channels * 4, left[i], true);
    if (right) view.setFloat32(48 + i * 8, right[i], true);
  }
  return bytes;
}

/** Reads a float take: { left, right, stereo, sampleRate } (a mono take gives the same array twice). */
export function decodeFloatTake(bytes) {
  if (!isFloatTake(bytes)) throw new Error('Not a float take.');
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  const stereo = view.getInt16(22, true) === 2, channels = stereo ? 2 : 1, sampleRate = view.getInt32(24, true);
  let start = 44, length = view.getInt32(40, true);
  for (let pos = 12; pos + 8 <= bytes.length;) {
    const size = view.getInt32(pos + 4, true);
    if (String.fromCharCode(bytes[pos], bytes[pos + 1], bytes[pos + 2], bytes[pos + 3]) === 'data') { start = pos + 8; length = Math.min(size < 0 ? 2 ** 31 - 1 : size, bytes.length - start); break; }
    const next = pos + 8 + size + (size & 1);
    if (size < 0 || next > bytes.length) break;
    pos = next;
  }
  const frames = Math.floor(Math.max(0, Math.min(length, bytes.length - start)) / (4 * channels));
  const left = new Float32Array(frames), right = stereo ? new Float32Array(frames) : left;
  for (let i = 0; i < frames; i++) {
    left[i] = view.getFloat32(start + i * channels * 4, true);
    if (stereo) right[i] = view.getFloat32(start + i * 8 + 4, true);
  }
  return { left, right, stereo, sampleRate };
}

const clamp16 = (v) => (v >= 32767 ? 32767 : v <= -32768 ? -32768 : v);

/** The 16-bit step a 16-bit reader gets from a float sample: nearest, halves away from zero (FloatTake.Round). */
export function roundSample(x) {
  const v = x * 32768;
  return clamp16(Math.sign(v) * Math.floor(Math.abs(v) + 0.5));
}

/** lowbias32, the integer hash of the dither (FloatTake.Hash). */
export function hash32(x) {
  x = (x ^ (x >>> 16)) >>> 0;
  x = Math.imul(x, 0x7feb352d) >>> 0;
  x = (x ^ (x >>> 15)) >>> 0;
  x = Math.imul(x, 0x846ca68b) >>> 0;
  return (x ^ (x >>> 16)) >>> 0;
}

/** Rounds a float channel to 16 bits with TPDF dither (FloatTake.Dither); seed is a BigInt or a number below 2^53, firstFrame the frame of the song where it starts. */
export function ditherChannel(samples, seed, channel, firstFrame) {
  const s = BigInt(seed), key = hash32(Number((s ^ (s >> 32n)) & 0xffffffffn));
  const out = new Int16Array(samples.length);
  for (let i = 0; i < samples.length; i++) {
    const x = samples[i];
    if (x === 0) continue;
    const at = (Number(BigInt.asUintN(32, BigInt(firstFrame + i) * 4n)) + channel * 2) >>> 0;
    const d = (hash32((key + at) >>> 0) + hash32((key + at + 1) >>> 0)) / 4294967296 - 1;
    out[i] = clamp16(Math.floor(x * 32768 + d + 0.5));
  }
  return out;
}

/** The float look-ahead limiter of the master (FloatMaster.Limit): 5 ms look-ahead, 100 ms release. truePeak: the ceiling holds the peaks between the samples too. */
export function floatMasterLimit(ceilingCentiDb, rate, channels, truePeak = false) {
  const ceiling = Math.floor(gainFromCentiDb(Math.max(-2400, Math.min(0, ceilingCentiDb))) * 32767 / 32768) / 32768;
  const look = Math.max(1, Math.trunc(500 * rate / 100000)), release = Math.max(1, Math.trunc(10000 * rate / 100000));
  const length = channels[0].length, total = length + look;
  const need = new Float64Array(total), floor = new Float64Array(total), prefix = new Float64Array(total + 1), queue = new Int32Array(total);
  const peaks = truePeak ? truePeaksOfFrames(channels, look) : null;
  let previous = 1;
  for (let i = 0; i < total; i++) {
    let level = peaks ? peaks[i] : 0;
    if (!peaks && i < length) for (const channel of channels) level = Math.max(level, Math.abs(channel[i]));
    const wanted = level > ceiling ? ceiling / level : 1;
    previous = wanted < previous ? wanted : Math.min(wanted, previous + (1 - previous) / release);
    need[i] = previous;
  }
  let head = 0, tail = 0;
  for (let i = 0; i < total; i++) {
    while (tail > head && need[queue[tail - 1]] >= need[i]) tail--;
    queue[tail++] = i;
    while (queue[head] < i - look) head++;
    floor[i] = need[queue[head]];
  }
  for (let i = 0; i < total; i++) prefix[i + 1] = prefix[i] + floor[i];
  return channels.map((channel) => {
    const y = new Float32Array(length);
    for (let k = 0; k < length; k++) y[k] = channel[k] * ((prefix[k + look + 1] - prefix[k + 1]) / look);
    return y;
  });
}

/** The master of a float mix in ample 3 (FloatMaster.RenderFloat): the float limiter, the result stays float (no dither, no rounding). */
export const floatMasterRender = (channels, ceilingCentiDb, rate, truePeak = false) => floatMasterLimit(ceilingCentiDb, rate, channels, truePeak);

/** The master of a float mix (FloatMaster.Render): limit, then one dithered rounding per channel; gives Int16Array channels. */
export function floatMaster(channels, ceilingCentiDb, rate, seed, firstFrame, truePeak = false) {
  // a frame whose two sides are equal gets the noise of the left side on both (FloatTake.DitherPair): a centred sound stays the same on both sides
  const limited = floatMasterLimit(ceilingCentiDb, rate, channels, truePeak), out = limited.map((channel, c) => ditherChannel(channel, seed, c, firstFrame));
  if (out.length === 2) for (let i = 0; i < out[0].length; i++) if (limited[1][i] === limited[0][i]) out[1][i] = out[0][i];
  return out;
}
