// The real export of a float master (twin of FloatExport.cs): the float mix before the 16-bit step, limited or not, as 16 bit, 24 bit or 32-bit float.
// Channels are Float32Array; the result is a WAV file as Uint8Array.
import { encodeFloatTake, floatMasterLimit, hash32, roundSample, ditherChannel } from './float-take.mjs';

function riffHeader(channels, rate, bits, format, dataBytes) {
  const bytes = new Uint8Array(44 + dataBytes), view = new DataView(bytes.buffer);
  const ascii = (at, text) => { for (let i = 0; i < text.length; i++) bytes[at + i] = text.charCodeAt(i); };
  ascii(0, 'RIFF'); view.setInt32(4, 36 + dataBytes, true); ascii(8, 'WAVEfmt '); view.setInt32(16, 16, true);
  view.setInt16(20, format, true); view.setInt16(22, channels, true); view.setInt32(24, rate, true);
  view.setInt32(28, rate * channels * bits / 8, true); view.setInt16(32, channels * bits / 8, true); view.setInt16(34, bits, true);
  ascii(36, 'data'); view.setInt32(40, dataBytes, true);
  return { bytes, view };
}

/** One 24-bit sample (FloatExport.Sample24): the nearest step, or with dither the TPDF noise at the 24-bit step; 0 stays 0. */
export function sample24(x, key, channel, frame, dither) {
  if (x === 0) return 0;
  let d = 0.5;
  if (dither) {
    const at = (Number(BigInt.asUintN(32, BigInt(frame) * 4n)) + channel * 2) >>> 0;
    d = (hash32((key + at) >>> 0) + hash32((key + at + 1) >>> 0)) / 4294967296 - 1 + 0.5;
  }
  const v = Math.floor(x * 8388608 + d);
  return v >= 8388607 ? 8388607 : v <= -8388608 ? -8388608 : v;
}

/** Renders a float mix: channels [left] or [left, right]; depth 16, 24 or 32 (float); see FloatExport.Render. */
export function floatExport(channels, rate, { ceilingCentiDb = -100, limiter = true, depth = 24, dither = true, seed = 0n, firstFrame = 0, truePeak = false } = {}) {
  let sides = channels;
  if (limiter || depth !== 32) sides = floatMasterLimit(limiter ? ceilingCentiDb : 0, rate, channels, limiter && truePeak);
  const stereo = sides.length === 2, count = sides[0].length, n = stereo ? 2 : 1;
  if (depth === 32) return encodeFloatTake(sides[0], stereo ? sides[1] : null, rate);
  if (depth === 16) {
    const out = sides.map((side, c) => (dither ? ditherChannel(side, seed, c, firstFrame) : Int16Array.from(side, roundSample)));
    if (dither && stereo) for (let i = 0; i < count; i++) if (sides[1][i] === sides[0][i]) out[1][i] = out[0][i];
    const { bytes, view } = riffHeader(n, rate, 16, 1, count * n * 2);
    for (let i = 0; i < count; i++) for (let c = 0; c < n; c++) view.setInt16(44 + (i * n + c) * 2, out[c][i], true);
    return bytes;
  }
  const s = BigInt(seed), key = hash32(Number((s ^ (s >> 32n)) & 0xffffffffn));
  const { bytes } = riffHeader(n, rate, 24, 1, count * n * 3);
  for (let i = 0; i < count; i++) {
    for (let c = 0; c < n; c++) {
      const v = sample24(sides[c][i], key, c, firstFrame + i, dither), at = 44 + (i * n + c) * 3;
      bytes[at] = v & 255; bytes[at + 1] = (v >> 8) & 255; bytes[at + 2] = (v >> 16) & 255;
    }
  }
  return bytes;
}
