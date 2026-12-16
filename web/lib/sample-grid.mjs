// The 16-bit grid of the build for whole blocks of the live worklets: each function reads one array and writes another over [start, end), so no
// number is passed to or returned from a call per sample (#2744: such a number is a box when V8 does not inline the call, and which calls it
// inlines depends on its budget and on the order it compiles them in; per-sample helpers like grid16(x) and to16(x) went red that way).
// The steps are those of the scalar helpers of each block (orbitkick-core, nectar-stage, tape-core, mda-*-core), bit for bit.

import { floatAll } from './float-all.mjs';

/** dst[i] = Math.round(src[i] * 32768) / 32768: a sample on the grid of the build's input (FixedAudio: short / 32768). */
export function gridRound(src, dst, start, end) {
  if (floatAll()) { for (let i = start; i < end; i++) dst[i] = src[i]; return; }   // float mode (ample 3): the input is not on the 16-bit grid
  for (let i = start; i < end; i++) dst[i] = Math.round(src[i] * 32768) / 32768;
}

/** gridRound clipped to the 16-bit range first. */
export function gridClipped(src, dst, start, end) {
  if (floatAll()) { for (let i = start; i < end; i++) dst[i] = src[i]; return; }
  for (let i = start; i < end; i++) dst[i] = Math.max(-32768, Math.min(32767, Math.round(src[i] * 32768))) / 32768;
}

/** gridClipped as a float (the mda blocks); a missing channel (null) is silence. */
export function gridClippedFloat(src, dst, start, end) {
  if (!src) { dst.fill(0, start, end); return; }
  if (floatAll()) { for (let i = start; i < end; i++) dst[i] = Math.fround(src[i]); return; }
  for (let i = start; i < end; i++) dst[i] = Math.fround(Math.max(-32768, Math.min(32767, Math.round(src[i] * 32768))) / 32768);
}

/** Math.Round of .NET (half to even) on the 16-bit grid, clipped as FixedAudio.Clip: what the build writes for an output sample. */
export function to16Block(src, dst, start, end) {
  if (floatAll()) { for (let i = start; i < end; i++) dst[i] = src[i]; return; }   // float mode: the output is not rounded or clipped
  for (let i = start; i < end; i++) {
    const scaled = src[i] * 32768, floor = Math.floor(scaled), diff = scaled - floor;
    const rounded = diff < 0.5 ? floor : diff > 0.5 ? floor + 1 : (floor % 2 === 0 ? floor : floor + 1);
    dst[i] = Math.max(-32768, Math.min(32767, rounded)) / 32768;
  }
}

/** The mda blocks' toSample (round half away from zero, clipped) in place, back on the -1..1 scale: data[i] = toSample(data[i]) / 32768. */
export function toSampleBlock(data, start, end) {
  if (floatAll()) return;   // float mode: the output is not rounded or clipped
  for (let i = start; i < end; i++) {
    const x = data[i] * 32768, rounded = x < 0 ? -Math.floor(-x + 0.5) : Math.floor(x + 0.5);
    data[i] = Math.min(32767, Math.max(-32768, rounded)) / 32768;
  }
}

/** Four arrays of doubles for a stage's block: the frame in (inL, inR) and out (outL, outR) before the grid; grown, never shrunk, on a longer block. */
export class GridScratch {
  constructor() { this.inL = new Float64Array(128); this.inR = new Float64Array(128); this.outL = new Float64Array(128); this.outR = new Float64Array(128); }
  of(end) {
    if (end > this.inL.length) {
      this.inL = new Float64Array(end); this.inR = new Float64Array(end); this.outL = new Float64Array(end); this.outR = new Float64Array(end);
    }
    return this;
  }
}
