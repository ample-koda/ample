// The twin of src/Ample.Tracker/Editing/SoundEdits.cs: the same names, the same order of work, the same bits.
import { sin } from '../../deterministic-math.mjs';
import { EditRandom } from './block-edits.mjs';
import { sampleEditsSound } from './sample-edits.mjs';
import { logsLog2 } from '../foundations/logs.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { LoopKind, SampleEncoding } from '../model/sample.mjs';
import { kernelBessel } from '../playing/kernel.mjs';

// Changes the sound of a sample. The result is a new file; the old one stays as it is.
export const SoundEdits = {
  Taps: 48,
  // At most this many points of the resampling are kept.
  MostPoints: 1 << 22,
};

// The least and the greatest value of a frame.
export function soundEditsLow(s) { return s.encoding === SampleEncoding.Pcm8 ? -128 : -32768; }

export function soundEditsFit(s, v) {
  // The nearest whole value; a half goes away from zero, so a sound turned around stays the same sound.
  let n = v < 0 ? -Math.floor(0.5 - v) : Math.floor(v + 0.5);
  let low = soundEditsLow(s);
  return (Math.min(-low - 1, Math.max(low, n)) << 16 >> 16);
}

export function soundEditsCopy(s) {
  let data = new Int16Array(s.data.length);
  let old = s.data;
  for (let i = 0; i < data.length; i++) data[i] = old[i];
  return data;
}

export function soundEditsKeep(state, sample, s, data) {
  let made = ({ ...s, data, frames: Math.trunc(data.length / s.channels) });
  state.setSample(sample, state.write(made, s.textPath));
}

// The frames of a range, both ends checked: from and up to; null and refused when it is none.
export function soundEditsRange(state, s, from, to) {
  let end = to === -1 ? s.frames : to;
  if (!state.within('The first frame', from, 0, s.frames - 1) || !state.within('The end of the range', end, from + 1,
    s.frames)) return null;
  return Int32Array.of(from, end);
}

// A loop after frames went out from one frame up to another.
export function soundEditsWithout(loop, from, to) {
  if (loop === null) return null;
  let start = soundEditsPulled(loop.start, from, to), end = soundEditsPulled(loop.end, from, to);
  return end - start < 1 ? null : ({ ...loop, start, end });
}

export function soundEditsPulled(frame, from, to) { return frame <= from ? frame : frame < to ? from : frame - (to - from); }

export function soundEditsCuesWithout(s, from, to) {
  let cues = [];
  for (const cue of s.cues) cues.push(soundEditsPulled(cue, from, to));
  return Int32Array.from([...cues]);
}

// A loop after frames came in at a frame. A loop that has the frame inside it gets longer.
export function soundEditsWith(loop, at, count) {
  if (loop === null) return null;
  let l = loop;
  return ({ ...l, start: l.start >= at ? l.start + count : l.start, end: l.end > at ? l.end + count : l.end });
}

export function soundEditsCuesWith(s, at, count) {
  let cues = [];
  for (const cue of s.cues) cues.push(cue >= at ? cue + count : cue);
  return Int32Array.from([...cues]);
}

// Keeps the frames of a range.
export function soundEditsCrop(state, sample, from, to) {
  let s = sampleEditsSound(state, sample);
  let r = s === null ? null : soundEditsRange(state, s, from, to);
  if (s === null || r === null) return;
  let behind = soundEditsOut(s, r[1], s.frames);
  soundEditsKeep(state, sample, soundEditsOut(behind, 0, r[0]), soundEditsPart(s, r[0], r[1]));
}

export function soundEditsPart(s, from, to) {
  let data = new Int16Array((to - from) * s.channels);
  let old = s.data;
  for (let i = 0; i < data.length; i++) data[i] = old[from * s.channels + i];
  return data;
}

// The settings of a sample after a range went out; the sound itself is not touched.
export function soundEditsOut(s, from, to) { return from === to ? s : ({ ...s, loop: soundEditsWithout(s.loop, from, to),
  sustain: soundEditsWithout(s.sustain, from, to), cues: [...soundEditsCuesWithout(s, from, to)] }); }

// Takes a range out.
export function soundEditsCut(state, sample, from, to) {
  let s = sampleEditsSound(state, sample);
  let r = s === null ? null : soundEditsRange(state, s, from, to);
  if (s === null || r === null) return;
  let count = r[1] - r[0];
  if (count === s.frames) {
    state.bad('That is the whole sample: delete it instead.');
    return;
  }

  let data = new Int16Array((s.frames - count) * s.channels);
  let old = s.data;
  for (let i = 0; i < data.length; i++) data[i] = old[i < r[0] * s.channels ? i : i + count * s.channels];
  soundEditsKeep(state, sample, soundEditsOut(s, r[0], r[1]), data);
}

// Scales a range from one percentage to another; the last frame has the second.
export function soundEditsScale(state, sample, from, to, start, end) {
  let s = sampleEditsSound(state, sample);
  let r = s === null ? null : soundEditsRange(state, s, from, to);
  if (s === null || r === null || !state.within('The percentage', start, -10000, 10000) || !state.within('The percentage', end, -10000,
    10000)) return;
  let data = soundEditsCopy(s);
  let steps = Math.max(1, r[1] - r[0] - 1);
  for (let f = r[0]; f < r[1]; f++) {
    let percent = start === end ? start : start + (end - start) * (f - r[0]) / steps;
    for (let c = 0; c < s.channels; c++) data[f * s.channels + c] = soundEditsFit(s, data[f * s.channels + c] * percent / 100);
  }

  soundEditsKeep(state, sample, s, data);
}

// Makes the loudest value of a range full scale.
export function soundEditsNormalize(state, sample, from, to) {
  let s = sampleEditsSound(state, sample);
  let r = s === null ? null : soundEditsRange(state, s, from, to);
  if (s === null || r === null) return;
  let data = soundEditsCopy(s);
  let loudest = 0, full = -soundEditsLow(s) - 1;
  for (let i = r[0] * s.channels; i < r[1] * s.channels; i++) loudest = Math.max(loudest, Math.abs(data[i]));
  if (loudest === 0) {
    state.bad('This range is silent: nothing can be made louder.');
    return;
  }

  for (let i = r[0] * s.channels; i < r[1] * s.channels; i++) data[i] = soundEditsFit(s, data[i] * full / loudest);
  soundEditsKeep(state, sample, s, data);
}

// Turns a range around in time.
export function soundEditsReverse(state, sample, from, to) {
  let s = sampleEditsSound(state, sample);
  let r = s === null ? null : soundEditsRange(state, s, from, to);
  if (s === null || r === null) return;
  let data = soundEditsCopy(s);
  let old = s.data;
  for (let f = r[0]; f < r[1]; f++) {
    for (let c = 0; c < s.channels; c++) data[f * s.channels + c] = old[(r[0] + r[1] - 1 - f) * s.channels + c];
  }

  // The loops and cue points of a whole sample turn around with it.
  let whole = r[1] - r[0] === s.frames;
  soundEditsKeep(state, sample, whole ? ({ ...s, loop: soundEditsTurned(s.loop, s.frames), sustain: soundEditsTurned(s.sustain,
    s.frames), cues: [...soundEditsTurnedCues(s)] }) : s, data);
}

export function soundEditsTurned(loop, frames) { return loop === null ? null : ({ ...loop, start: frames - loop.end,
  end: frames - loop.start }); }

export function soundEditsTurnedCues(s) {
  let cues = [];
  for (let i = s.cues.length - 1; i >= 0; i--) cues.push(s.frames - s.cues[i]);
  return Int32Array.from([...cues]);
}

// Takes the mean of each side out of a range.
export function soundEditsRemoveDc(state, sample, from, to) {
  let s = sampleEditsSound(state, sample);
  let r = s === null ? null : soundEditsRange(state, s, from, to);
  if (s === null || r === null) return;
  let data = soundEditsCopy(s);
  for (let c = 0; c < s.channels; c++) {
    let sum = 0;
    for (let f = r[0]; f < r[1]; f++) sum += data[f * s.channels + c];
    let mean = sum / (r[1] - r[0]);
    for (let f = r[0]; f < r[1]; f++) data[f * s.channels + c] = soundEditsFit(s, data[f * s.channels + c] - mean);
  }

  soundEditsKeep(state, sample, s, data);
}

// The sound of a file with the sides, the size and the rate of a sample; null and refused when the file cannot be used.
export function soundEditsLike(state, s, path) {
  let file = state.take(path, '');
  if (file === null) return null;
  if (file.frames === 0) {
    state.bad(`${path} has no sound.`);
    return null;
  }

  let size = file.encoding === s.encoding ? 1 : s.encoding === SampleEncoding.Pcm16 ? 256 : 1.0 / 256;
  let data = file.data;
  let sound = new Float64Array(file.frames * s.channels);
  for (let f = 0; f < file.frames; f++) {
    let left = data[f * file.channels] * size, right = data[f * file.channels + file.channels - 1] * size;
    if (s.channels === 2) {
      sound[f * 2] = left;
      sound[f * 2 + 1] = right;
    } else {
      sound[f] = file.channels === 2 ? (left + right) / 2 : left;
    }
  }

  return file.c5Rate === s.c5Rate ? sound : soundEditsResampled(sound, s.channels, file.c5Rate, s.c5Rate);
}

// Adds the sound of a file from a frame on; a longer sound makes the sample longer.
export function soundEditsMix(state, sample, at, path, percent) {
  let s = sampleEditsSound(state, sample);
  if (s === null || !state.within('The frame', at, 0, s.frames) || !state.within('The percentage', percent, -10000, 10000)) return;
  let sound = soundEditsLike(state, s, path);
  if (sound === null) return;
  let from = at * s.channels;
  if (!soundEditsFits(state, Math.trunc(Math.max(s.data.length, from + sound.length) / s.channels))) return;
  let data = new Int16Array(Math.max(s.data.length, from + sound.length));
  let old = s.data;
  for (let i = 0; i < data.length; i++) {
    let v = i < old.length ? old[i] : 0;
    data[i] = i < from || i - from >= sound.length ? (v << 16 >> 16) : soundEditsFit(s, v + sound[i - from] * percent / 100);
  }

  soundEditsKeep(state, sample, s, data);
}

export function soundEditsFits(state, frames) {
  if (frames <= ModelLimits.Frames) return true;
  state.over(`A sample has at most ${ModelLimits.Frames} frames.`);
  return false;
}

// Puts the sound of a file in at a frame.
export function soundEditsInsert(state, sample, at, path) {
  let s = sampleEditsSound(state, sample);
  if (s === null || !state.within('The frame', at, 0, s.frames)) return;
  let sound = soundEditsLike(state, s, path);
  if (sound === null || !soundEditsFits(state, s.frames + Math.trunc(sound.length / s.channels))) return;
  let from = at * s.channels, count = Math.trunc(sound.length / s.channels);
  let data = new Int16Array(s.data.length + sound.length);
  let old = s.data;
  for (let i = 0; i < data.length; i++) {
    data[i] = i < from ? old[i] : i - from < sound.length ? soundEditsFit(s, sound[i - from]) : old[i - sound.length];
  }
  soundEditsKeep(state, sample, ({ ...s, loop: soundEditsWith(s.loop, at, count), sustain: soundEditsWith(s.sustain, at, count),
    cues: [...soundEditsCuesWith(s, at, count)] }), data);
}

// Makes one side of two.
export function soundEditsToMono(state, sample, use) {
  let s = sampleEditsSound(state, sample);
  if (s === null || state.choice('What to keep', use, ['left', 'right', 'mix']) < 0) return;
  if (s.channels === 1) {
    state.bad(`Sample ${sample} has one side already.`);
    return;
  }

  let data = new Int16Array(s.frames);
  let old = s.data;
  for (let f = 0; f < data.length; f++) {
    let left = old[f * 2], right = old[f * 2 + 1];
    data[f] = use === 'left' ? (left << 16 >> 16) : use === 'right' ? (right << 16 >> 16) : soundEditsFit(s, (left + right) / 2.0);
  }

  soundEditsKeep(state, sample, ({ ...s, channels: 1 }), data);
}

// Makes two equal sides of one.
export function soundEditsToStereo(state, sample) {
  let s = sampleEditsSound(state, sample);
  if (s === null) return;
  if (s.channels === 2) {
    state.bad(`Sample ${sample} has two sides already.`);
    return;
  }

  let data = new Int16Array(s.frames * 2);
  let old = s.data;
  for (let i = 0; i < data.length; i++) data[i] = old[Math.trunc(i / 2)];
  soundEditsKeep(state, sample, ({ ...s, channels: 2 }), data);
}

// Makes 8 bits of 16. Dither adds two random numbers of a step each before the rounding, so what is lost is an even hiss.
export function soundEditsTo8Bit(state, sample, dither, seed) {
  let s = sampleEditsSound(state, sample);
  if (s === null) return;
  if (s.encoding === SampleEncoding.Pcm8) {
    state.bad(`Sample ${sample} has 8 bits already.`);
    return;
  }

  let made = ({ ...s, encoding: SampleEncoding.Pcm8 });
  let random = new EditRandom(seed);
  let data = soundEditsCopy(s);
  for (let i = 0; i < data.length; i++) {
    let noise = dither ? (random.below(65536) + random.below(65536) - 65535) / 65536.0 : 0;
    data[i] = soundEditsFit(made, data[i] / 256.0 + noise);
  }

  soundEditsKeep(state, sample, made, data);
}

// Makes 16 bits of 8.
export function soundEditsTo16Bit(state, sample) {
  let s = sampleEditsSound(state, sample);
  if (s === null) return;
  if (s.encoding === SampleEncoding.Pcm16) {
    state.bad(`Sample ${sample} has 16 bits already.`);
    return;
  }

  let data = soundEditsCopy(s);
  for (let i = 0; i < data.length; i++) data[i] = ((data[i] * 256) << 16 >> 16);
  soundEditsKeep(state, sample, ({ ...s, encoding: SampleEncoding.Pcm16 }), data);
}

export function soundEditsLength(frames, rate, to) { return Math.max(1, Math.trunc((frames * to + Math.trunc(rate / 2)) / rate)); }

// The greatest number that divides both.
export function soundEditsCommon(a, b) {
  while (b !== 0) {
    let rest = a % b;
    a = b;
    b = rest;
  }

  return a;
}

// A sound at another rate: a sinc with 48 points and a Kaiser window, cut off below half of the lower rate. The points of a place add up
// to one, so a level stays a level.
export function soundEditsResampled(sound, channels, rate, to) {
  let frames = Math.trunc(sound.length / channels), length = soundEditsLength(frames, rate, to);
  let low = Math.min(1.0, to / rate) * 0.95, all = kernelBessel(9), reach = Math.trunc(SoundEdits.Taps / 2) / Math.min(1.0, to / rate);
  let wide = (Math.ceil(reach) | 0);

  // The places between two frames come back after a while: their points are kept when there is room for them all.
  let step = soundEditsCommon(rate, to), places = Math.trunc(to / step), points = wide * 2;
  let keeps = places * points <= SoundEdits.MostPoints;
  let made = new Float64Array(length * channels), table = new Float64Array((keeps ? places : 1) * points);
  let known = new Array(keeps ? places : 1).fill(false);
  for (let f = 0; f < length; f++) {
    let place = f * Math.trunc(rate / step);
    let first = Math.trunc(place / places) - wide + 1, rest = (place % places), row = keeps ? rest : 0;
    if (!keeps || !known[row]) {
      let sum = 0;
      for (let k = 0; k < points; k++) {
        let x = k - wide + 1 - rest / places, part = x / reach, turn = Math.PI * x * low;
        let value = Math.abs(part) >= 1 ? 0 : (x === 0 ? 1 : sin(turn) / turn) * kernelBessel(9 * Math.sqrt(1 - part * part)) / all;
        table[row * points + k] = value;
        sum += value;
      }

      for (let k = 0; k < points; k++) table[row * points + k] /= sum;
      known[row] = true;
    }

    for (let c = 0; c < channels; c++) {
      let v = 0;
      for (let k = 0; k < points; k++) {
        v += sound[Math.min(frames - 1, Math.max(0, first + k)) * channels + c] * table[row * points + k];
      }
      made[f * channels + c] = v;
    }
  }

  return made;
}

export function soundEditsMoved(frame, rate, to, frames) { return Math.min(Math.trunc((frame * to + Math.trunc(rate / 2)) / rate),
  frames); }

export function soundEditsMovedLoop(loop, rate, to, frames) {
  if (loop === null) return null;
  let start = Math.min(soundEditsMoved(loop.start, rate, to, frames), frames - 1);
  return ({ ...loop, start, end: Math.max(start + 1, soundEditsMoved(loop.end, rate, to, frames)) });
}

// Gives a sample another rate and the same pitch.
export function soundEditsResample(state, sample, rate) {
  let s = sampleEditsSound(state, sample);
  if (s === null || !state.within('The rate', rate, 100, 768000)) return;
  if (s.c5Rate < 1 || s.frames * rate / s.c5Rate > ModelLimits.Frames) {
    state.over(`A sample has at most ${ModelLimits.Frames} frames.`);
    return;
  }

  if (rate === s.c5Rate) return;
  let old = s.data;
  let sound = new Float64Array(old.length);
  for (let i = 0; i < sound.length; i++) sound[i] = old[i];
  let made = soundEditsResampled(sound, s.channels, s.c5Rate, rate);
  let data = new Int16Array(made.length);
  for (let i = 0; i < data.length; i++) data[i] = soundEditsFit(s, made[i]);
  let frames = Math.trunc(data.length / s.channels), now = s.c5Rate;
  let cues = [];
  for (const cue of s.cues) cues.push(soundEditsMoved(cue, now, rate, frames));
  let next = ({ ...s, c5Rate: rate, loop: soundEditsMovedLoop(s.loop, now, rate, frames), sustain: soundEditsMovedLoop(s.sustain, now,
    rate, frames), cues: [...cues] });
  if (state.format === TrackerFormat.Xm || state.format === TrackerFormat.Mod) {
    // These play by the transpose and the finetune: 128 steps in a semitone of an XM, 8 in one of a MOD.
    let unit = state.format === TrackerFormat.Mod ? 8 : 128,
      steps = s.relativeNote * unit + s.finetune + (Math.floor(logsLog2(rate / now) * 12 * unit + 0.5) | 0);
    let transpose = (Math.floor((steps + Math.trunc(unit / 2)) / unit) | 0);
    if (transpose < -128 || transpose > 127) {
      state.bad(`With the rate ${rate} this sample would need a transpose of ${transpose} semitones; it can have -128 to 127.`);
      return;
    }

    next = ({ ...next, relativeNote: (transpose << 24 >> 24), finetune: ((steps - transpose * unit) << 24 >> 24) });
  }

  soundEditsKeep(state, sample, next, data);
}

// A loop that is there; null and refused when there is none.
export function soundEditsLooped(state, s, sample, sustain) {
  let loop = sustain ? s.sustain : s.loop;
  if (loop === null) state.notThere(`${(sustain ? 'sustain loop' : 'loop')} in sample ${sample}`);
  return loop;
}

// Blends the end of a loop into what stands before its start, so the step back is not heard.
export function soundEditsCrossfade(state, sample, frames, equalPower, sustain) {
  let s = sampleEditsSound(state, sample);
  let found = s === null ? null : soundEditsLooped(state, s, sample, sustain);
  if (s === null || found === null) return;
  let loop = found;
  if (loop.kind === LoopKind.PingPong) {
    state.bad('A ping-pong loop has no step back: unroll it first.');
    return;
  }

  let most = Math.min(loop.start, loop.end - loop.start);
  if (most < 1) {
    state.bad('There is nothing before the start of this loop to blend with.');
    return;
  }

  if (!state.within('The number of frames to blend', frames, 1, most)) return;
  let data = soundEditsCopy(s);
  let old = s.data;
  for (let f = 0; f < frames; f++) {
    // The last frame of the loop becomes wholly the one before its start.
    let into = (f + 1) / frames, a = equalPower ? Math.sqrt(1 - into) : 1 - into, b = equalPower ? Math.sqrt(into) : into;
    let end = (loop.end - frames + f) * s.channels, start = (loop.start - frames + f) * s.channels;
    for (let c = 0; c < s.channels; c++) data[end + c] = soundEditsFit(s, old[end + c] * a + old[start + c] * b);
  }

  soundEditsKeep(state, sample, s, data);
}

// Writes the way back of a ping-pong loop out behind it and makes it a forward loop.
export function soundEditsUnroll(state, sample, sustain) {
  let s = sampleEditsSound(state, sample);
  let found = s === null ? null : soundEditsLooped(state, s, sample, sustain);
  if (s === null || found === null) return;
  let loop = found;
  if (loop.kind !== LoopKind.PingPong) {
    state.bad('This loop goes forward already.');
    return;
  }

  let count = loop.end - loop.start;
  if (!soundEditsFits(state, s.frames + count)) return;
  let data = new Int16Array(s.data.length + count * s.channels);
  let old = s.data;
  for (let f = 0; f < Math.trunc(data.length / s.channels); f++) {
    let from = f < loop.end ? f : f < loop.end + count ? loop.end * 2 - 1 - f : f - count;
    for (let c = 0; c < s.channels; c++) data[f * s.channels + c] = old[from * s.channels + c];
  }

  let longer = ({ ...loop, end: loop.end + count, kind: LoopKind.Forward });
  let other = soundEditsWith(sustain ? s.loop : s.sustain, loop.end, count);
  soundEditsKeep(state, sample, ({ ...s, loop: sustain ? other : longer, sustain: sustain ? longer : other,
    cues: [...soundEditsCuesWith(s, loop.end, count)] }), data);
}

// Writes values from a frame on, on both sides (0), the left (1) or the right (2).
export function soundEditsDraw(state, sample, at, values, side) {
  let s = sampleEditsSound(state, sample);
  if (s === null || !state.within('The first frame', at, 0, s.frames - 1) || !state.within('The side', side, 0,
    s.channels === 2 ? 2 : 0)) return;
  if (!state.within('The number of values', values.length, 1, s.frames - at)) return;
  let data = soundEditsCopy(s);
  let low = soundEditsLow(s);
  for (let i = 0; i < values.length; i++) {
    if (!state.within('A value', values[i], low, -low - 1)) return;
    for (let c = 0; c < s.channels; c++) {
      if (side === 0 || side === c + 1) data[(at + i) * s.channels + c] = (values[i] << 16 >> 16);
    }
  }

  soundEditsKeep(state, sample, s, data);
}
