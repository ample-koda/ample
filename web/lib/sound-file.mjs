// A WAV file at the rate of a song, as import-audio reads it from ample 4 on: the twin of src/Ample.Audio/Engine/SoundFileReader.cs, the same operations in the same order, so the same bits.
// One or two channels, each by itself; 8, 16, 24 or 32 bits or floats, also with an extensible header. Another rate goes through sinc-taps.mjs. No DOM. @ample:file-read
import { roundSample } from './float-take.mjs';
import { headOf, sampleAt } from './float-wav.mjs';
import { sincTaps } from './sinc-taps.mjs';
import { AmpleError } from './voice-synth-patch.mjs';

const CROSSINGS = 48, PASSBAND = 0.95, MOST_TAPS = 2 ** 23, MAX_FRAMES = 2 ** 26, BLOCK = 4096;

/**
 * Opens a WAV at the rate of a song: { length, channels, bits, atRate, floats(channel, start, end, loop), rounded(channel, start, end, loop), margin }. Throws an AmpleError that says why
 * it cannot be played. `loop`: { from, to, fade } in frames of the song, the part that repeats: the filter then hears, beyond an end of it, what is played there. Without a crossfade that is
 * the other end of the loop; with one it is the file itself, and beyond the end of the file the next pass. `margin`: how far from an end that is heard, in frames of the song.
 */
export function openSoundFile(wav, rate) {
  const head = headOf(wav);
  if (!head) throw new AmpleError('not a WAV file');
  if (head.channels > 2) throw new AmpleError(`it has ${head.channels} channels, and only a file with one or two channels can be played; mix it to stereo first`);
  if (head.channels < 1 || head.rate < 1000 || head.rate > 768000 || !(head.isFloat || (head.format === 1 && [8, 16, 24, 32].includes(head.bits)))) {
    throw new AmpleError('only PCM (8, 16, 24, 32 bit) or 32-bit float WAV with one or two channels can be played');
  }
  const width = head.bits / 8, frames = Math.floor(head.dataLength / (width * head.channels)), atRate = head.rate === rate;
  const at = (channel, frame) => sampleAt(head, head.dataAt + (frame * head.channels + channel) * width);
  const moved = atRate ? frames : Math.floor(frames * rate / head.rate);
  if (!atRate && moved > MAX_FRAMES) throw new AmpleError(`the sample would be longer than ${MAX_FRAMES} frames after the change of its rate`);
  const length = atRate ? frames : Math.max(Math.min(1, frames), moved);
  const taps = atRate ? null : sincTaps(head.rate, rate, CROSSINGS, PASSBAND), rows = taps && taps.up * (2 * taps.reach) <= MOST_TAPS ? new Array(taps.up) : null;

  // the taps of a phase: their sum is 1, so a steady level stays what it is at every phase, and their number is a multiple of four
  const rowOf = (phase) => {
    if (rows?.[phase]) return rows[phase];
    const { first, taps: raw } = taps.phase(phase);
    let sum = 0;
    for (const tap of raw) sum += tap;
    const whole = new Float64Array(Math.ceil(raw.length / 4) * 4);
    for (let i = 0; i < raw.length; i++) whole[i] = raw[i] / sum;
    const row = { first, taps: whole };
    if (rows) rows[phase] = row;
    return row;
  };

  // a loop in frames of the file: a whole file keeps its last frame, also where the song has no whole frame for it; the frame that is heard beyond the end of a pass
  const joinOf = (loop) => {
    const inFile = (frame) => Math.floor((2 * frame * taps.down + taps.up) / (2 * taps.up));
    const from = Math.min(inFile(loop.from), frames - 1), to = loop.to >= length ? frames : Math.min(frames, Math.max(from + 1, inFile(loop.to)));
    const period = loop.fade > 0 ? Math.max(1, to - from - inFile(loop.fade)) : to - from, low = loop.fade > 0 ? 0 : from, high = loop.fade > 0 ? frames : to;
    return (frame) => {
      if (frame < low) return frame + Math.ceil((low - frame) / period) * period;
      return frame >= high ? frame - (Math.floor((frame - high) / period) + 1) * period : frame;
    };
  };

  const fill = (channel, start, end, put, loop) => {
    const count = end - start;
    if (atRate) {
      for (let i = 0; i < count; i++) put(i, at(channel, start + i));
      return;
    }
    // what lies before and after the part that repeats is played once: there the filter hears the file
    const within = (frame, least) => Math.min(count, Math.max(least, frame - start)), begin = loop ? within(loop.from, 0) : count, done = loop ? within(loop.to, begin) : count;
    resample(channel, start, 0, begin, put, null);
    resample(channel, start, begin, done, put, loop ? joinOf(loop) : null);
    resample(channel, start, done, count, put, null);
  };
  const resample = (channel, start, begin, count, put, heard) => {
    const reach = Math.ceil(taps.reach) + 1;
    let near = new Float64Array(0);
    for (let from = begin; from < count; from += BLOCK) {
      const to = Math.min(count, from + BLOCK), first = Math.floor((start + from) * taps.down / taps.up) - reach, last = Math.floor((start + to - 1) * taps.down / taps.up) + reach + 4;
      const wanted = last - first + 1;
      if (near.length < wanted) near = new Float64Array(wanted);
      for (let k = 0; k < wanted; k++) {
        const frame = heard ? heard(first + k) : first + k, v = frame >= 0 && frame < frames ? at(channel, frame) : 0;
        near[k] = Number.isFinite(v) ? v : 0;   // one broken sample would silence everything within the reach
      }
      for (let i = from; i < to; i++) {
        const place = (start + i) * taps.down, phase = place % taps.up, row = rowOf(phase), b = row.taps, x = (place - phase) / taps.up + row.first - first;
        // four sums side by side, as the build adds them
        let s0 = 0, s1 = 0, s2 = 0, s3 = 0;
        for (let k = 0; k < b.length; k += 4) {
          s0 += near[x + k] * b[k]; s1 += near[x + k + 1] * b[k + 1]; s2 += near[x + k + 2] * b[k + 2]; s3 += near[x + k + 3] * b[k + 3];
        }
        put(i, Math.fround(s0 + s1 + (s2 + s3)));
      }
    }
  };
  const read = (turn) => (channel, start = 0, end = length, loop = null) => {
    const out = new Float32Array(end - start);
    fill(channel, start, end, (i, v) => { out[i] = turn(v); }, loop);
    return out;
  };
  const margin = atRate ? 0 : Math.ceil((Math.ceil(taps.reach) + 5) * taps.up / taps.down) + 1;
  return { length, margin, channels: head.channels, bits: head.bits, atRate, floats: read((v) => v), rounded: read((v) => roundSample(v) / 32768) };
}

/** Every channel of a WAV at the rate of a song; `floats`: at full depth, else in 16 bits, as the build does for a loop and for `takes 16`. */
export function soundFileChannels(wav, rate, floats, file = openSoundFile(wav, rate)) {
  return Array.from({ length: file.channels }, (_, c) => (floats ? file.floats(c) : file.rounded(c)));
}

/**
 * The channels of a file with the ends of the loop as they are heard (`joinOf` above). `channels` were read without a loop, in 16 bits as a loop is; only the frames near an end change. The loop is
 * known where the file is placed, so the reader goes along with the channels (`audio.file`). At the rate of the song nothing changes.
 */
export function withLoopEnds(file, channels, loop) {
  if (!file || file.atRate || loop.to <= loop.from) return channels;
  const near = Math.min(loop.to, loop.from + file.margin), far = Math.max(near, loop.to - file.margin);
  return channels.map((channel, c) => {
    const out = channel.slice();
    out.set(file.rounded(c, loop.from, near, loop), loop.from);
    out.set(file.rounded(c, far, loop.to, loop), far);
    return out;
  });
}
