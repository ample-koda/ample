// The sampler 2.0 of the browser: the JavaScript twin of OneShotSamplerRenderer, SamplerVoice, SampleLoop and the integer resampling of SampleSet (src/Ample.Audio/Engine).
// The samples are 16-bit integers as in the engine: the file is mixed to mono, resampled to the project rate in fixed point, moved in pitch in fixed point, and the hits are
// added into the take one after the other with a clip at every add. Shared with the engine through the vectors of web/lib/dsp-vectors/ (sampler~*). @ample:voice-sampler
import { curveAtSample } from './curve-at-note.mjs';
import { exp2 } from './engine-math.mjs';
import { floatAll } from './float-all.mjs';
import { gainFromCentiDb } from './fixed-math.mjs';
import { requireMath } from './sample-math.mjs';
import { envelopeLevel } from './voice-core.mjs';
import { createFilter, cutoffFor } from './voice-filters.mjs';
import { createShaper, shaperActive } from './voice-shaper.mjs';
import { createModMatrix, findModDestination, applyModDestination, modSourceIndex, modKey, modAge, modRandom, MOD_SOURCES } from './voice-modmatrix.mjs';
import { VELOCITY_CONTROLLER, adjustAmp, adjustVoice, peakResonance, bandResonance, resonanceDb, resonanceBandwidth, SPAN_FREQUENCY_HZ, SPAN_VOLUME_DB, SPAN_RESONANCE_DB, SPAN_BANDWIDTH_OCTAVES } from './sfz-voice.mjs';
import { multiEnvelopeLevel, lfoRunner, modOutput } from './voice-modulators.mjs';
import { roundHalfEven } from './effect-sections.mjs';
import { sampleOnsets, MAX_PARTS } from './sample-onsets.mjs';
import { curveAt, CURVE_LANES, parseCurve } from './note-curves.mjs';
import { AmpleError } from './voice-synth-patch.mjs';
import { sfzZones } from './sfz-twin.mjs';
import { readCcLanes } from './cc-lanes.mjs';
import { beatFrames, tieContinues } from './note-frames.mjs';
import { tuningCents, tuningOfBytes } from './voice-tuning.mjs';
import { voiceMeetings } from './voice-rules.mjs';
import { DualLoopCursor, loopSpec } from './tracker/foundations/dual-loop-cursor.mjs';

const MAX = Number.MAX_SAFE_INTEGER;   // "held to the end" (long.MaxValue in C#)
const DECLICK_MS = 3;   // how fast a note falls silent that a new note cuts (VoiceEngine.DeclickMs)
const MAX_RESAMPLED_FRAMES = 2 ** 26;
const clip16 = (v) => (v < -32768 ? -32768 : v > 32767 ? 32767 : v);
const shr = (v, bits) => Math.floor(v / 2 ** bits);   // sample-math-ok: a whole power of two is exact

// ----- reading a WAV: 8, 16, 24, 32-bit PCM or 32-bit float, one or two channels, mixed to mono or one side, 16 bits, at the project rate -----

/** { samples: Int16Array, stereo } of the bytes of a WAV (twin of SampleSet.ReadWav); channel 1 or 2 picks a side of a stereo file, 0 mixes. */
export function readWav(bytes, targetRate, channel = 0) {
  const b = bytes, view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  const tag = (at) => String.fromCharCode(b[at], b[at + 1], b[at + 2], b[at + 3]);
  if (b.length < 44 || tag(0) !== 'RIFF') throw new AmpleError('not a WAV file');
  let pos = 12, code = 0, channels = 0, rate = 0, bits = 0, dataAt = -1, dataLength = 0;
  while (pos + 8 <= b.length) {
    const id = tag(pos), size = view.getInt32(pos + 4, true), body = pos + 8;
    if (id === 'fmt ' && body + 16 <= b.length) {
      code = view.getInt16(body, true); channels = view.getInt16(body + 2, true); rate = view.getInt32(body + 4, true); bits = view.getInt16(body + 14, true);
    }
    else if (id === 'data') { dataAt = body; dataLength = size < 0 || body + size > b.length ? b.length - body : size; break; }
    const next = body + size + (size & 1);
    if (size < 0 || next > b.length) break;
    pos = next;
  }
  if (dataAt < 0 || channels < 1 || channels > 2 || rate < 1000 || rate > 768000 || !((code === 1 && [8, 16, 24, 32].includes(bits)) || (code === 3 && bits === 32))) {
    throw new AmpleError('only PCM (8, 16, 24, 32 bit) or 32-bit float WAV with one or two channels can be played');
  }
  const bytesPer = bits / 8, frames = Math.trunc(dataLength / (bytesPer * channels)), mono = new Int16Array(frames);
  const used = (channel === 1 || channel === 2) && channels === 2 ? 1 : channels;
  for (let i = 0; i < frames; i++) {
    let sum = 0;
    for (let c = 0; c < channels; c++) {
      if (used === 1 && channels === 2 && c !== channel - 1) continue;
      const at = dataAt + (i * channels + c) * bytesPer;
      sum += code === 3 ? Math.trunc(view.getFloat32(at, true) * 32768) : bits === 8 ? (b[at] - 128) * 256 : bits === 16 ? view.getInt16(at, true)
        : bits === 24 ? shr((b[at + 2] << 24 | b[at + 1] << 16 | b[at] << 8), 16) : shr(view.getInt32(at, true), 16);
    }
    mono[i] = clip16(Math.trunc(sum / used));
  }
  return { samples: rate === targetRate ? mono : resample(mono, Math.floor(rate * 65536 / targetRate)), stereo: channels === 2 };
}

/**
 * Whether import-audio and ambience keep both channels of a file (ImportAudio.TakeOf, ExtraAmbience): two channels, 16 bits and the rate of the
 * build, read from the fixed places of the header as the engine reads them. Anything else is mixed to one channel and resampled.
 */
export function keepsStereo(b, rate) {
  if (b.length < 44) return false;
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  return view.getInt16(22, true) === 2 && view.getInt32(24, true) === rate && view.getInt16(34, true) === 16;
}

/** The sample rate a WAV file says (twin of SampleSet.NativeRateOf), or 0 when it is not a WAV. */
export function nativeRateOf(b) {
  if (b.length < 44 || String.fromCharCode(b[0], b[1], b[2], b[3]) !== 'RIFF') return 0;
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  let pos = 12;
  while (pos + 8 <= b.length) {
    const id = String.fromCharCode(b[pos], b[pos + 1], b[pos + 2], b[pos + 3]), size = view.getInt32(pos + 4, true), body = pos + 8;
    if (id === 'fmt ' && body + 16 <= b.length) return view.getInt32(body + 4, true);
    const next = body + size + (size & 1);
    if (size < 0 || next > b.length) break;
    pos = next;
  }
  return 0;
}

// ----- the integer resampling of SampleSet -----

function resample(x, stepQ16) {
  if (x.length < 2 || stepQ16 <= 0) return x;
  const frames = Math.floor((x.length - 1) * 65536 / stepQ16);
  if (frames > MAX_RESAMPLED_FRAMES) throw new AmpleError('the sample would be longer than 67108864 frames after the change of its rate');
  const y = new Int16Array(frames);
  for (let i = 0; i < frames; i++) {
    const p = i * stepQ16, k = Math.floor(p / 65536), f = p % 65536;
    y[i] = Math.floor((x[k] * (65536 - f) + x[Math.min(k + 1, x.length - 1)] * f) / 65536);
  }
  return y;
}

const SEMITONE_Q16 = [65536, 69433, 73562, 77936, 82570, 87480, 92682, 98193, 104032, 110218, 116772, 123715];
function ratioQ16(semitones) {
  let octaves = Math.trunc(semitones / 12), rest = semitones - octaves * 12;
  if (rest < 0) { rest += 12; octaves--; }
  return octaves >= 0 ? SEMITONE_Q16[rest] * 2 ** octaves : Math.floor(SEMITONE_Q16[rest] / 2 ** -octaves);   // sample-math-ok: a whole power of two is exact
}
const RATIOS = (() => {
  const t = new Array(49);
  for (let n = 0; n <= 24; n++) t[24 + n] = Math.round(exp2(n / 12) * 65536);   // the engine's exp2: the same whole numbers on every browser (#2515)
  for (let n = 1; n <= 24; n++) t[24 - n] = Math.round(65536 * 65536 / t[24 + n]);
  return t;
})();
const ratioOfSemitones = (s) => RATIOS[Math.max(-24, Math.min(24, s)) + 24];
function ratioQ16Cents(cents) {
  let whole = Math.trunc(cents / 100), rest = cents - whole * 100;
  if (rest < 0) { rest += 100; whole--; }
  const low = ratioQ16(whole), high = ratioQ16(whole + 1);
  return low + Math.trunc((high - low) * rest / 100);
}
// (whole cents take the table step, cents with a fraction, a key of a tuning, the rounded power: twin of SampleSet.RatioQ16OfCents)
const ratioQ16OfCents = (cents) => {
  const bounded = Math.max(-2400, Math.min(2400, cents));
  if (!Number.isInteger(cents)) return roundHalfEven(65536 * exp2(bounded / 1200));
  return cents % 100 === 0 ? ratioOfSemitones(cents / 100) : ratioQ16Cents(bounded);
};
/** The file moved by hundredths of a semitone (twin of SampleSet.ShiftCents): a whole number of semitones takes the table step. */
export const shiftCents = (sample, cents) => (!Number.isInteger(cents) ? resample(sample, ratioQ16OfCents(cents)) : cents % 100 === 0 ? (cents === 0 ? sample : resample(sample, ratioOfSemitones(cents / 100))) : resample(sample, ratioQ16Cents(Math.max(-2400, Math.min(2400, cents)))));

/**
 * Pitch synchronous overlap-add (twin of TimeStretch.Psola): the period is followed (autocorrelation, 70 to 800 Hz), a window of two periods is taken
 * around every pitch mark and laid down a period divided by the ratio apart. The length and the formants stay. Integer only.
 */
function psola(x, ratioQ16, rate) {
  const frame = Math.max(1, Math.trunc(rate / 100)), minLag = Math.max(2, Math.trunc(rate / 800)), maxLag = Math.max(minLag + 2, Math.trunc(rate / 70));
  const window = Math.max(maxLag * 2, Math.trunc(rate / 25)), frames = Math.trunc(x.length / frame) + 1, fallback = Math.trunc(rate / 100);
  const period = new Int32Array(frames);
  for (let f = 0; f < frames; f++) {
    const start = f * frame - Math.trunc(window / 2), to = Math.min(x.length - 1, start + window), from = Math.max(0, start);
    let bestScore = 0, energy = 0, bestLag = 0;
    for (let i = from; i <= to; i += 2) energy += x[i] * x[i];
    if (energy > 0) {
      for (let lag = minLag; lag <= maxLag; lag++) {
        let sum = 0;
        for (let i = from; i + lag <= to; i += 2) sum += x[i] * x[i + lag];
        if (sum > bestScore) { bestScore = sum; bestLag = lag; }
      }
    }
    // voiced when the best lag explains enough of the energy
    period[f] = bestLag > 0 && bestScore * 10 > energy * 3 ? bestLag : fallback;
  }
  const periodAt = (position) => period[Math.max(0, Math.min(frames - 1, Math.trunc(position / frame)))];
  // the pitch marks: one period apart, each moved to the strongest sample close to where it should be
  const marks = [];
  let mark = periodAt(0);
  while (mark < x.length) {
    const p = periodAt(mark), lo = Math.max(0, mark - Math.trunc(p / 4)), hi = Math.min(x.length - 1, mark + Math.trunc(p / 4));
    let peak = mark;
    if (p !== fallback) for (let i = lo; i <= hi; i++) if (Math.abs(x[i]) > Math.abs(x[peak])) peak = i;
    marks.push(peak);
    const next = peak + periodAt(peak);
    mark = next > mark ? next : mark + Math.max(2, periodAt(peak));
    if (marks.length > x.length) break;
  }
  if (marks.length === 0) return Int32Array.from(x);
  const y = new Int32Array(x.length), gain = Math.floor(65536 * 65536 / ratioQ16);
  let at = marks[0];
  while (at < x.length) {
    let nearest = 0, bestDistance = 2 ** 31 - 1, lowIndex = 0, highIndex = marks.length - 1;
    while (lowIndex <= highIndex) {
      const mid = (lowIndex + highIndex) >> 1, distance = Math.abs(marks[mid] - at);
      if (distance < bestDistance) { bestDistance = distance; nearest = mid; }
      if (marks[mid] < at) lowIndex = mid + 1; else highIndex = mid - 1;
    }
    const center = marks[nearest], p = Math.max(2, periodAt(center));
    for (let i = -p; i < p; i++) {
      const o = at + i, src = center + i;
      if (o < 0 || o >= y.length || src < 0 || src >= x.length) continue;
      const weight = Math.trunc(32768 * (p - Math.abs(i)) / p);
      y[o] += shr(shr(x[src] * weight, 15) * gain, 16);
    }
    at += Math.max(1, Math.floor(p * 65536 / ratioQ16));
  }
  return y;
}

/**
 * A note moved to its pitch (twin of OneShotSampler.Moved): resampled, so the formants move with it, or with formant keep a psola shift that keeps the
 * formants and the length.
 */
export const movedNote = (sample, cents, keepFormants, rate) => (cents === 0 ? sample : keepFormants
  ? Int16Array.from(psola(sample, Number.isInteger(cents) ? ratioQ16Cents(Math.max(-2400, Math.min(2400, cents))) : ratioQ16OfCents(cents), rate), clip16)
  : shiftCents(sample, cents));

// ----- the time stretch of fit with keep-pitch (twin of TimeStretch.StretchWsola) -----

function stretchWsola(x, outputLength, speedQ16, rate) {
  const grain = Math.max(256, Math.trunc(rate / 25)), hopOut = Math.trunc(grain / 2), reach = Math.max(16, Math.trunc(rate / 200)), step = 4, hopIn = Math.floor(hopOut * speedQ16 / 65536);
  const window = new Int32Array(grain);
  for (let i = 0; i < grain; i++) window[i] = Math.trunc(32768 * Math.min(i, grain - i) * 2 / grain);
  const y = new Int32Array(outputLength);
  let previous = 0, first = true;
  for (let count = 0, outPos = 0; outPos < outputLength; count++, outPos += hopOut) {
    const nominal = count * hopIn;
    let best = nominal;
    if (nominal >= x.length) break;
    if (!first) {
      const target = previous + hopOut;
      let bestScore = -Infinity;
      for (let candidate = Math.max(0, nominal - reach); candidate <= nominal + reach; candidate++) {
        let score = 0;
        for (let i = 0; i < grain / 2; i += step) {
          const a = target + i, c = candidate + i;
          if (a >= x.length || c >= x.length) break;
          score += x[a] * x[c];
        }
        if (score > bestScore) { bestScore = score; best = candidate; }
      }
    }
    first = false;
    previous = best;
    for (let i = 0; i < grain; i++) {
      const o = outPos + i, src = best + i;
      if (o >= outputLength) break;
      if (src < x.length) y[o] += shr(x[src] * window[i], 15);
    }
  }
  return y;
}

// the part made as long as asked: read faster or slower (whole numbers, linear between samples), or stretched in time
function fit(part, length, stretch, rate) {
  if (length === part.length) return part;
  if (stretch === 'keep-pitch') return Int16Array.from(stretchWsola(part, length, Math.floor(part.length * 65536 / length), rate), clip16);
  const fitted = new Int16Array(length);
  for (let i = 0; i < length; i++) {
    const position = i * part.length, index = Math.floor(position / length), fraction = position % length, next = index + 1 < part.length ? part[index + 1] : part[index];
    fitted[i] = Math.trunc((part[index] * (length - fraction) + next * fraction) / length);
  }
  return fitted;
}

// the part of the file a 2.0 sampler plays: start and end are places in the file as recorded, reverse turns that part round
function region(sample, two, rate, block) {
  const from = roundHalfEven(two.startMs * rate / 1000), to = two.endMs > 0 ? Math.min(sample.length, roundHalfEven(two.endMs * rate / 1000)) : sample.length;
  if (from >= to) throw new AmpleError(`${block}: play: there is no sound between start and end (the file is ${Math.trunc(sample.length * 1000 / rate)} ms long)`);
  const part = Int16Array.from(sample.subarray(from, to));
  if (two.reverse) part.reverse();
  return two.fitMs > 0 ? fit(part, Math.max(1, roundHalfEven(two.fitMs * rate / 1000)), two.stretch, rate) : part;
}

// ----- the loop inside the played part (twin of SampleLoop.Extend) -----

function cycleAt(cycle, fade, period, k) {
  const size = cycle.length;
  if (k < size - fade) return cycle[k];
  const r = (k - (size - fade)) % period;
  if (r >= fade) return cycle[r];
  return Math.trunc((cycle[size - fade + r] * (fade - r) + cycle[r] * r) / fade);
}

// where a loop lies in the part, in samples (twin of SampleLoop.Bounds)
function loopBounds(part, startMs, endMs, rate, section) {
  const start = Math.min(part.length - 1, roundHalfEven(startMs * rate / 1000));
  const end = endMs > 0 ? Math.min(part.length, roundHalfEven(endMs * rate / 1000)) : part.length;
  if (end - start < 2) throw new AmpleError(`${section}: the loop must be at least 2 samples long (start, end)`);
  return [start, end];
}

// one lap of a loop as it is read, the samples of its crossfade and the samples from one lap to the next (twin of SampleLoop.LapsOf)
function lapsOf(part, spec, rate) {
  const [start, end] = loopBounds(part, spec.startMs, spec.endMs, rate, 'loop');
  const body = part.subarray(start, end), reversed = Int16Array.from(body).reverse();
  const cycle = spec.mode === 'backward' ? reversed : spec.mode === 'ping-pong' ? Int16Array.from([...body, ...reversed]) : body;
  const fade = spec.mode === 'ping-pong' ? 0 : Math.min(Math.trunc(cycle.length / 2), roundHalfEven(spec.crossfadeMs * rate / 1000));
  return { start, end, cycle, fade, period: cycle.length - fade };
}

function extendLoop(part, spec, rate, length, gate) {
  const { start, end, cycle, fade, period } = lapsOf(part, spec, rate), result = new Int16Array(length), blend = 64;
  const neverEntered = spec.release === 'play-on' && gate < start;   // the note ended before the loop: the sample plays on as the file says
  for (let i = 0; i < length; i++) {
    if (neverEntered) { result[i] = i < part.length ? part[i] : 0; continue; }
    let v = i < start ? part[i] : cycleAt(cycle, fade, period, i - start);
    if (spec.release === 'play-on' && i >= gate) {
      const d = i - gate, at = end + d, tail = at < part.length ? part[at] : 0;
      v = d < blend ? Math.trunc((v * (blend - d) + tail * d) / blend) : tail;
    }
    result[i] = v;
  }
  return result;
}

/**
 * The samples a note with a loop of its held part reads (sustain-loop; twin of SampleLoop.Hold): that loop until the note is let go, then on from the place it is
 * at, through the loop of the sampler when there is one that keeps looping, else to the end of the part.
 */
export function holdLoop(part, hold, loop, rate, length, gate) {
  const [from, to] = loopBounds(part, hold.startMs, hold.endMs, rate, 'sustain-loop'), cursor = new DualLoopCursor(), result = new Int16Array(length);
  cursor.start(loopSpec(part.length, 0, 0, false, from, to, hold.pingPong), 0);
  let i = 0;
  for (; i < length && i < gate; i++) {
    result[i] = part[cursor.position];
    cursor.advance(1, 0, 1);
  }
  if (i === length) return result;
  cursor.release();
  let at = cursor.position;
  if (!loop || loop.release === 'play-on') {
    for (; i < length && at < part.length; i++) result[i] = part[at++];
    return result;
  }
  const { start, cycle, fade, period } = lapsOf(part, loop, rate);
  for (; i < length; i++, at++) result[i] = at < start ? part[at] : cycleAt(cycle, fade, period, at - start);
  return result;
}

// ----- a note through the filters and the matrix (twin of SamplerVoice.Shape) -----

const COUNTS = { oscillators: 0, filters: 8, envelopes: 8, lfos: 8, operators: 0, links: 0 };
const dest = (path) => findModDestination(path, COUNTS);
const panGain = (side, place, stereoSource, M) => {
  if (stereoSource) return side === 1 ? Math.min(1, 1 - place) : Math.min(1, 1 + place);
  const angle = (place + 1) * Math.PI / 4;
  return side === 1 ? M.cos(angle) : M.sin(angle);
};
/**
 * The voice a note plays with (twin of SamplerVoice.Of): the one of an SFZ region with its own sound, else the one of the block. The region replaces the
 * filters, envelopes, LFOs and routes of the block; SFZ has no waveshaper, so the shaper of the block stays.
 */
export const samplerVoiceOf = (region, block) => (!region ? block : region.shaper || !block?.shaper ? region : { ...region, shaper: block.shaper });

const EMPTY_VOICE = { filters: [], envelopes: new Array(8).fill(null), lfos: new Array(8).fill(null), mods: [] };

// the curves inside a note, from the texts of the notes data: { lane: points } or null
function curvesOf(texts) {
  if (!texts) return null;
  const found = {};
  for (const l of CURVE_LANES) {
    const points = texts[l.lane] ? parseCurve(texts[l.lane], l.min, l.max) : null;
    if (points) found[l.lane] = points;
  }
  return Object.keys(found).length ? found : null;
}

/** The longest a bent note may last, as a multiple of its sample (twin of SamplerVoice.MaxBendStretch). */
export const MAX_BEND_STRETCH = 8;

/** The most the pitch curve and amp.pitch may bend a note down and up together, in semitones (twins of SamplerVoice.MaxBendDown and MaxBendUp). */
export const MAX_BEND_DOWN = 36;
export const MAX_BEND_UP = 24;

/** The most frames the shaped and looped notes of one sampler block may take together (twin of SamplerVoice.MaxShapedFrames). */
export const MAX_SHAPED_FRAMES = 2 ** 28;

/** The most frames a shaped note can take, known before it is made (twin of SamplerVoice.WorstLength). */
export const worstLength = (frames, bends) => (bends ? frames * MAX_BEND_STRETCH + 16 : frames);

/** Whether the voice settings or the curves can bend a note (twin of SamplerVoice.Bends). */
export const bendsOf = (spec, curves) => !!curves?.pitch || !!spec?.mods?.some((m) => m.destination === 'amp.pitch');

/** Adds the frames of a note that is about to be made to those of the block and refuses it past the budget (twin of SamplerVoice.Reserve). */
/** The fastest a note reads its sample: two octaves up (twin of SamplerVoice.MaxReadSpeed). */
export const MAX_READ_SPEED = 4;

/**
 * The part of the sample of a held note that can reach its hit (twin of SamplerVoice.Heard, #2443, ample 3 on): the hit ends gate + 4 x release after its start
 * and the shape reads at most MAX_READ_SPEED times faster and only ahead, so the frames after that (plus two for the interpolation) are never heard.
 */
export function heardPart(pitched, gate, amp, rate) {
  if (gate === MAX || !amp) return pitched;
  const needed = (gate + Math.ceil(amp.release * 4 * rate / 1000)) * MAX_READ_SPEED + 2;
  return needed >= pitched.length ? pitched : pitched.subarray(0, needed);
}

export function reserveShaped(used, frames) {
  const total = used + frames;
  if (total > MAX_SHAPED_FRAMES) {
    throw new AmpleError(`The sampler notes with a bend or a pitch modulation would take more than ${MAX_SHAPED_FRAMES} samples. Use a shorter sample, fewer notes or no bend.`);
  }
  return total;
}

/** How many times faster than the recorded pitch a note may read its sample (twin of SamplerVoice.BendFactor): 1 without a bend, else 2 to the power of the highest bend of its curve (the matrix: two octaves), at most 4. */
export function bendFactor(spec, curves, M) {
  requireMath(M);
  let cents = curves?.pitch?.length ? Math.max(0, ...curves.pitch.map((p) => p[1] ?? p.value ?? 0)) : 0;
  if (spec?.mods?.some((m) => m.destination === 'amp.pitch')) cents = 2400;
  return Math.max(1, Math.min(4, M.exp2(cents / 1200)));
}

// M: the block's maths (sample-math.mjs, #2515), required (#2707); the filters of the voice (the block's or an SFZ region's) run in it too
function shape(pitched, spec, rate, note, velocity, gate, songFrame, bpm, beatsPerBar, panSide, stereoSource, pan, expr, cc, M, clockStart = 0) {
  requireMath(M);
  expr ??= {};
  cc ??= null;
  const n = pitched.length, matrix = createModMatrix(spec.mods, rate, M), values = new Float64Array(MOD_SOURCES.length);
  const idx = modSourceIndex;
  // the controllers the slots read (as a source or via): each one is read from the clip at the frame of the take
  const ccUsed = [...new Set(spec.mods.flatMap((m) => [m.source, m.via]).filter((s) => s && /^cc[0-9]+$/.test(s)))].map((s) => [idx(s), Number(s.slice(2))]);
  values[idx('velocity')] = velocity / 127;
  values[idx('release-velocity')] = velocity / 127;
  values[idx('key')] = modKey(note);
  values[idx('constant')] = 1;
  // the shaper, and its drive, bias and mix as the matrix moves them (a shaper written at mix 0 runs when a slot opens it), as in the synth 2.0
  const shapeHas = (name) => spec.mods.some((m) => m.destination === name);
  const shaper = spec.shaper && (shaperActive(spec.shaper) || shapeHas('shaper.mix')) ? createShaper(spec.shaper, M) : null, shapeAfter = !!spec.shaper?.after;
  values[idx('x')] = expr.x ?? 0;
  values[idx('y')] = expr.y ?? 0;
  values[idx('pressure')] = expr.pressure ?? 0;
  values[idx('timbre')] = expr.timbre ?? 0;
  const filterSpecs = spec.filters.map((f) => (f.spec.maths === M ? f.spec : { ...f.spec, maths: M }));
  const filters = filterSpecs.map((f) => createFilter(f, rate)), seg = { velocity, note };
  const filterDest = (name) => spec.filters.map((_, k) => dest(`filter${k + 1}.${name}`));
  const cutoffDest = filterDest('cutoff'), resonanceDest = filterDest('resonance'), gainDest = filterDest('gain');
  // the destinations of an SFZ region, in the unit of the opcode (see sfz-voice.mjs): the offset is added in that unit first, then converted
  const names = (name) => spec.filters.map((_, k) => `sfz.filter${k + 1}.${name}`), sfzFreq = names('freq'), sfzRes = names('resonance'), sfzBand = names('bw');
  const amplitudeMoves = matrix.destinations.includes('sfz.amp.amplitude'), volumeMoves = matrix.destinations.includes('sfz.amp.volume');
  const pitchDest = dest('amp.pitch'), levelDest = dest('amp.level'), panDest = dest('amp.pan'), has = (name) => matrix.destinations.includes(name);
  const panMoves = has('amp.pan'), bends = has('amp.pitch') || !!expr.curves?.pitch, depth = new Float64Array(8), raw = new Float64Array(8);
  // a bend moves the read position, not the end of the note: the note lasts until the sample is read to its end (earlier when bent up, later with its whole tail when bent down)
  if (bends) reserveShaped(0, worstLength(n, true));
  const cap = bends ? Math.min(2 ** 30, n * MAX_BEND_STRETCH + 16) : n;
  let result = new Int16Array(n), count = 0;
  // what the loop asks for every frame, found once; the depth of each LFO comes from the matrix of the frame before (as in the synth 2.0), so the
  // matrix runs once per frame and its smoothing advances once
  const envIndex = [], lfoIndex = [], depthName = [], depthDest = [];
  for (let k = 0; k < 8; k++) {
    envIndex.push(idx(`env${k + 1}`)); lfoIndex.push(idx(`lfo${k + 1}`)); depthName.push(`lfo${k + 1}.depth`);
    depthDest.push(has(depthName[k]) ? dest(depthName[k]) : null);
  }
  depth.fill(1);
  const slotOf = (name) => matrix.destinations.indexOf(name), offsetAt = (j) => (j < 0 ? 0 : matrix.offsets[j]);
  const depthSlot = depthName.map(slotOf), pitchSlot = slotOf('amp.pitch'), levelSlot = slotOf('amp.level'), panSlot = slotOf('amp.pan');
  const amplitudeSlot = slotOf('sfz.amp.amplitude'), volumeSlot = slotOf('sfz.amp.volume'), ageIndex = idx('age');
  const sc = { ...COUNTS, shaper: true }, sDriveDest = findModDestination('shaper.drive', sc), sBiasDest = findModDestination('shaper.bias', sc);
  const sMixDest = findModDestination('shaper.mix', sc), sDriveSlot = slotOf('shaper.drive'), sBiasSlot = slotOf('shaper.bias'), sMixSlot = slotOf('shaper.mix');
  const shapeMoves = sDriveSlot >= 0 || sBiasSlot >= 0 || sMixSlot >= 0;
  const shapeOne = (x) => (!shapeMoves ? shaper(x) : shaper(x,
    sDriveSlot >= 0 ? applyModDestination(sDriveDest, spec.shaper.driveDb, offsetAt(sDriveSlot), M) : spec.shaper.driveDb,
    sBiasSlot >= 0 ? applyModDestination(sBiasDest, spec.shaper.bias, offsetAt(sBiasSlot), M) : spec.shaper.bias,
    sMixSlot >= 0 ? applyModDestination(sMixDest, spec.shaper.mix, offsetAt(sMixSlot), M) : spec.shaper.mix));
  const filterSlots = spec.filters.map((_, k) => ({ cutoff: slotOf(`filter${k + 1}.cutoff`), resonance: slotOf(`filter${k + 1}.resonance`), gain: slotOf(`filter${k + 1}.gain`),
    freq: slotOf(sfzFreq[k]), res: slotOf(sfzRes[k]), band: slotOf(sfzBand[k]) }));
  const lfoRun = spec.lfos.slice(0, 8).map((l) => (l ? lfoRunner(l, rate, bpm, beatsPerBar, M) : null));
  const cutMemo = spec.filters.map(() => ({ envelope: NaN, cut: 0 }));
  let position = 0;
  const rawEnv = (def, i) => (!def ? 0 : def.multi ? multiEnvelopeLevel(def.multi, i, gate, rate, 0, M) : def.adsr ? envelopeLevel(def.adsr, i, gate, rate, seg.velocity, seg.note, 0, M) : 0);
  for (let i = 0; i < cap; i++) {
    if (bends && position >= n) break;
    if (i >= result.length) { const grown = new Int16Array(Math.min(cap, result.length * 2)); grown.set(result); result = grown; }
    for (let k = 0; k < 8; k++) {
      const e = spec.envelopes[k];
      raw[k] = rawEnv(e, i);
      values[envIndex[k]] = modOutput(raw[k], e?.bipolar ?? false, e?.invert ?? false);
      values[lfoIndex[k]] = spec.lfos[k] ? lfoRun[k](i, clockStart + songFrame + i) * depth[k] : 0;
    }
    values[ageIndex] = modAge(i / rate);
    for (const [index, number] of ccUsed) {
      const fallback = spec.ccDefaults?.[number] ?? 0;
      values[index] = cc ? cc.value(number, songFrame + i, fallback) : fallback;
    }
    let curveCents = 0;
    if (expr.curves) {
      // a curve inside the note replaces the value of the mark from the note start on (positions are beats from there)
      const micro = (i * 1_000_000 * bpm) / (60 * rate), c = expr.curves;
      if (c.x) values[idx('x')] = curveAt(c.x, micro) / 100;
      if (c.y) values[idx('y')] = curveAt(c.y, micro) / 100;
      if (c.pressure) values[idx('pressure')] = curveAt(c.pressure, micro) / 100;
      if (c.timbre) values[idx('timbre')] = (curveAt(c.timbre, micro) - 50) / 50;
      if (c.pitch) curveCents = curveAt(c.pitch, micro);
    }
    matrix.evaluate(values);
    for (let k = 0; k < 8; k++) depth[k] = depthDest[k] ? applyModDestination(depthDest[k], 1, offsetAt(depthSlot[k]), M) : 1;
    let x;
    if (bends) {
      const at = Math.floor(position), frac = position - at;
      x = at + 1 < n ? pitched[at] * (1 - frac) + pitched[at + 1] * frac : at < n ? pitched[at] * (1 - frac) : 0;
      const bendSemitones = (pitchSlot >= 0 ? applyModDestination(pitchDest, 0, offsetAt(pitchSlot), M) : 0) + curveCents / 100;
      position += M.exp2(Math.max(-MAX_BEND_DOWN, Math.min(MAX_BEND_UP, bendSemitones)) / 12);
    } else x = pitched[i];
    if (shaper && !shapeAfter) x = shapeOne(x / 32768) * 32768;
    for (let k = 0; k < filters.length; k++) {
      const def = spec.filters[k], envelope = def.env >= 1 && def.env <= 8 ? raw[def.env - 1] : 0;
      const memo = cutMemo[k], fs = filterSlots[k];
      if (!Object.is(memo.envelope, envelope)) { memo.envelope = envelope; memo.cut = cutoffFor(filterSpecs[k], note, velocity, envelope, rate); }
      let cutoff = memo.cut, resonance = def.spec.resonance;
      if (fs.cutoff >= 0) cutoff = applyModDestination(cutoffDest[k], cutoff, matrix.offsets[fs.cutoff], M);
      if (fs.resonance >= 0) resonance = applyModDestination(resonanceDest[k], resonance, matrix.offsets[fs.resonance], M);
      if (fs.freq >= 0) cutoff = Math.max(20, Math.min(20000, cutoff + matrix.offsets[fs.freq] * SPAN_FREQUENCY_HZ));
      if (fs.res >= 0) resonance = peakResonance(resonanceDb(resonance, M) + matrix.offsets[fs.res] * SPAN_RESONANCE_DB, M);
      if (fs.band >= 0) resonance = bandResonance(resonanceBandwidth(resonance, M) + matrix.offsets[fs.band] * SPAN_BANDWIDTH_OCTAVES, M);
      if (fs.gain >= 0) filters[k].set(def.spec.drive, applyModDestination(gainDest[k], def.spec.gainDb, matrix.offsets[fs.gain], M), def.spec.vowel);
      x = filters[k].process(x, cutoff, resonance);
    }
    if (shaper && shapeAfter) x = shapeOne(x / 32768) * 32768;
    if (amplitudeMoves) x *= Math.max(0, 1 + offsetAt(amplitudeSlot));
    if (volumeMoves) x *= M.exp10(Math.max(-144, Math.min(48, (spec.volumeBaseDb ?? 0) + offsetAt(volumeSlot) * SPAN_VOLUME_DB)) / 20);
    if (levelSlot >= 0) x *= M.exp10(applyModDestination(levelDest, 0, offsetAt(levelSlot), M) / 20);
    if (panSide !== 0) {
      const place = Math.max(-1, Math.min(1, (panMoves ? applyModDestination(panDest, pan * 100, offsetAt(panSlot), M) : pan * 100) / 100));
      x *= panGain(panSide, place, stereoSource, M);
    }
    result[i] = clip16(roundHalfEven(x));
    count = i + 1;
  }
  return count === result.length ? result : result.slice(0, count);
}

// ----- the hits -----

// one note: its first sample at start, total samples, step(i) the integer of the sample i (steps come in order)
const samplerHit = (start, pitched, length, noteGain, hold, fade, wide = false) => {
  const total = length;
  return { start, total, step(i) {
    // wide (ample 3, a plain block on the clock): the double of the build, no integer step (MixHit.SampleWide)
    if (wide) { const w = pitched[i] * noteGain / 32768; return hold && i > total - fade ? w * (total - i) / fade : w; }
    let v = Math.floor(pitched[i] * noteGain / 32768);
    if (hold && i > total - fade) v = Math.trunc(v * (total - i) / fade);
    return v;
  } };
};
const envelopeHit = (start, pitched, noteGain, amp, gate, rate, velocity, pitch, M, float) => {
  const total = gate === MAX ? pitched.length : Math.min(pitched.length, gate + Math.ceil(amp.release * 4 * rate / 1000));
  // ample 3 (EnvelopeSamplerHit.SampleWide): no integer step and no rounding
  const level = (i) => envelopeLevel(amp, i, gate, rate, velocity, pitch, 0, M);
  return { start, total, step: (i) => (float ? pitched[i] * noteGain / 32768 * level(i) : roundHalfEven(Math.floor(pitched[i] * noteGain / 32768) * level(i))) };
};
const chokedHit = (inner, cutAt, fade, float = false) => ({
  start: inner.start, total: Math.min(inner.total, cutAt + fade),
  step(i) { const v = inner.step(i); return i < cutAt ? v : float ? v * (fade - (i - cutAt)) / fade : Math.trunc(v * (fade - (i - cutAt)) / fade); },
});

/** The stages of one note of the sampler 2.0 (filters, shaper, matrix, pan), for the tests of their order. */
export const shapeSamplerVoice = shape;

/**
 * The Q15 gain of hundredths of a dB of the drum sets and SFZ kits: FixedAudio.GainFromCentiDb, as the build has always read them. It was the platform's
 * power, rounded half up, which gives the same whole number for every input from -60 to +48 dB on V8 (all 10,801 compared, #2515); now no machine differs.
 */
export const gainOfCentiDb = (c) => gainFromCentiDb(c);
/** The Q15 gain of hundredths of a dB of the sampler in a maths: FixedAudio.GainFromCentiDb in both, as the build (#2515); the maths is still required. */
export const centiDbGain = (c, M) => (requireMath(M), gainFromCentiDb(c));
// how far a tuning moves a key from the file as recorded (its root in equal temperament), moved by the key tracking as the key is
const centsOf = (two, semitones, velocity, tune = 0, tuning = null, root = 60) => {
  const scale = tuningCents(tuning, root + Math.max(-36, Math.min(36, semitones))) * two.tracking;
  const tracked = roundHalfEven(Math.max(-36, Math.min(36, semitones)) * 100 * two.tracking), route = roundHalfEven(two.velocityPitchCents * (velocity - 1) / 126);
  return Math.max(-2400, Math.min(2400, tracked + route + tune + (two.tuneCents ?? 0) + scale));
};
const sliceCents = (two) => Math.max(-2400, Math.min(2400, two.tuneCents ?? 0));
const skipOf = (two, velocity, rate, length) => Math.min(Math.max(0, length - 2), roundHalfEven(two.velocityStartMs * (127 - velocity) / 126 * rate / 1000));
const unitsOf = (text, fallback) => { const m = /^\s*(-?\d+(\.\d+)?)/.exec(String(text ?? '')); return m ? Number(m[1]) : fallback; };

/**
 * Renders the sampler for the bars asked (twin of the render of OneShotSamplerRenderer): { left, right } as Float32Array, the integers over 32768.
 * o: { params: { enabled, root, mode, ties, release, gain }, patch: the result of readSampler or null for 1.x, notes: [{ bar, beat, beats, pitch, velocity, tie }],
 * chokeNotes, files: { 'path in the project': Uint8Array of the WAV }, rate, firstBar, bars, samplesPerBar, beatsPerBar, bpm, seed (BigInt), block,
 * ampleVersion (the song's; 3 when left out), sfzKeys: how an SFZ file moves its keys (sfzKeyReading), maths: the block's maths (sample-math.mjs, #2515), required (#2707) }.
 */
export function renderSampler(o) {
  requireMath(o.maths);
  const { patch: two, rate, bars, samplesPerBar, beatsPerBar } = o, total = bars * samplesPerBar;
  const probe = { seen: false };
  const panned = !!two && (two.pan !== 0 || (two.zones ?? []).some((z) => z.pan !== 0) || (two.voice?.mods.some((m) => m.destination === 'amp.pan') ?? false)
    || (!!two.sfz && sfzZones(o, two.sfz, 0).some((z) => z.pan !== 0 || (z.sfz?.voice?.mods.some((m) => m.destination === 'amp.pan') ?? false))));
  const float = o.float ?? floatAll();   // ample 3: the hits are added without the clip (InstrumentOut.Hits)
  const pass = (sampleChannel, panSide) => hitsToBuffer(hitsOf(o, sampleChannel, panSide, probe), total, float, o.wide === true);
  if (panned) {
    const left = pass(1, 1), right = pass(2, 2);
    return { left: toFloat(left), right: toFloat(right) };
  }
  const first = pass(1, 0);
  return { left: toFloat(first), right: toFloat(probe.seen ? pass(2, 0) : first) };
}

const toFloat = (buffer) => Float32Array.from(buffer, (v) => v / 32768);
function hitsToBuffer(hits, total, float = false, wide = false) {
  const buffer = wide && float ? new Float64Array(total) : new Int32Array(total);
  for (const hit of hits) {
    for (let s = 0; s < hit.total; s++) {
      const place = hit.start + s;
      if (place >= total) break;
      const v = hit.step(s);
      if (place >= 0) buffer[place] = float ? buffer[place] + v : clip16(buffer[place] + v);
    }
  }
  return buffer;
}

function readFile(o, path, what, sampleChannel, probe) {
  const bytes = o.files?.[path];
  if (!bytes) throw new AmpleError(`${o.block ?? 'sampler'}: the ${what} file '${path}' is not in the project.`);
  const { samples, stereo } = readWav(bytes, o.rate, sampleChannel);
  if (stereo && probe) probe.seen = true;
  return samples;
}

function hitsOf(o, sampleChannel, panSide, probe) {
  const { patch: two, params = {}, rate, firstBar, samplesPerBar, beatsPerBar, bars, maths: M } = o, total = bars * samplesPerBar, block = o.block ?? 'sampler';
  const ccLanes = readCcLanes(o.controls, firstBar, samplesPerBar, rate, total, o.ctlPoints ?? null);
  // a free LFO counts from the bar the song says (FreePhase): the song's first bar, or with the older word the first bar of the block
  const clockStart = (firstBar - (o.freeBar ?? 1)) * samplesPerBar;
  const hits = [];
  if (params.enabled === 'off') return hits;
  const blockHold = params.mode === 'hold', restrike = params.ties === 'restrike';
  const gain = centiDbGain(Math.max(-3600, Math.min(4800, Math.round(unitsOf(params.gain, 0) * 100))), M);
  const fadeMs = Math.max(1, Math.min(2000, unitsOf(params.release, 30))), fade = Math.max(1, roundHalfEven(fadeMs * rate / 1000));
  // a curve on the release is read at each note's start ("follows": "note"; twin of FadeAt in OneShotSampler.cs)
  const fadeAt = (atFrame) => {
    const ms = curveAtSample(params.release, (firstBar - 1) * samplesPerBar + atFrame, samplesPerBar, rate, 1, 2000);
    return ms === null ? fade : Math.max(1, Math.trunc(Math.max(100, Math.min(200000, Math.round(ms * 100))) * rate / 100000));
  };
  const bpm = o.bpm ?? 120, spanOf = (n) => {
    const bar = n.bar ?? 1;
    if (bar < firstBar || bar >= firstBar + bars) return [Number.MIN_SAFE_INTEGER, Number.MIN_SAFE_INTEGER];
    const start = (bar - firstBar) * samplesPerBar + beatFrames(n.beat ?? 0, samplesPerBar, beatsPerBar);
    return [start, start + Math.max(1, beatFrames(n.beats ?? 1, samplesPerBar, beatsPerBar))];
  };
  // the zones: the written zones, or the one file of the block
  let zones;
  if (two?.zones || two?.sfz) {
    zones = (two.zones ?? []).map((z) => ({
      sample: readFile(o, z.file, 'zone', sampleChannel, probe), root: z.root, keyLo: z.keyLo, keyHi: z.keyHi, velLo: z.velLo, velHi: z.velHi, tune: roundHalfEven(z.tuneCents),
      gain: centiDbGain(Math.round(z.gainDb * 100), M), group: z.group, cuts: z.cuts, cutBy: 0, loop: z.loop, oneShot: false, seqLength: 1, seqPos: 1, randLo: 0, randHi: 1,
      isRelease: false, trigger: 'attack', pan: z.pan,
    }));
    if (two.sfz) zones.push(...sfzZones(o, two.sfz, sampleChannel, probe));   // a sampler with sections is ample 2: a stereo SFZ sample plays per side
  } else {
    if (!params.file) throw new AmpleError('The sampler block has no file: choose a WAV file of the project.');
    let sample = readFile(o, params.file, 'audio', sampleChannel, probe);
    if (two) sample = region(sample, two, rate, block);
    // slices { mode transients }: the starts are found on both sides mixed, so every side of a stereo file is cut at the same places
    const cut = two?.slices;
    const onsets = cut?.transients ? sampleOnsets(region(readFile(o, params.file, 'audio', 0, null), two, rate, block), rate, cut.sensitivity,
      Math.max(1, roundHalfEven(cut.gapMs * rate / 1000)), cut.count === 0 ? MAX_PARTS : cut.count) : null;
    zones = [{ sample, root: Math.max(0, Math.min(127, Math.trunc(unitsOf(params.root, 60)))), keyLo: 0, keyHi: 127, velLo: 1, velHi: 127, tune: 0, gain: 32768, group: 0, cuts: 0, cutBy: 0,
      loop: null, oneShot: false, seqLength: 1, seqPos: 1, randLo: 0, randHi: 1, isRelease: false, trigger: 'attack', pan: 0, onsets }];
  }
  const notes = o.notes ?? [], spans = notes.map(spanOf), groups = [], releasedNotes = new Set();
  let allStruck = [];
  const heads = restrike ? notes.map((_, i) => i) : tieHeads(notes, spans);
  let shapedFrames = 0;   // the frames of the shaped and looped notes, reserved before each one is made
  // what a new note does to the notes before it (voice { new-note duplicate }): known when every note is, so the hits are made after the last one
  const rules = two?.rules ?? null, played = [], float = o.float ?? floatAll();
  const tuning = two?.tuningFile ? tuningOfBytes(block, two.tuningFile, o.files?.[two.tuningFile], two.tuningRoot ?? 60) : null;
  for (const [zoneIndex, zone] of zones.entries()) {
    if (zone.isRelease) continue;
    const hold = blockHold && !zone.oneShot, struck = [];
    let matched = 0, root = zone.root;
    const sample = zone.sample, sliceList = two?.slices ? slice(sample, two.slices, rate, zone.onsets) : null;
    if (two?.slices) root = two.slices.firstKey;
    const shifted = new Map();
    notes.forEach((note, noteIndex) => {
      const bar = note.bar ?? 1;
      if (bar < firstBar || bar >= firstBar + bars) return;
      // a piece that goes on with a note struck before it is no new note: no turn of a round robin, no new random pick (twin of OneShotSampler)
      if (heads[noteIndex] !== noteIndex) {
        const head = struck.findLastIndex((s) => s.note === heads[noteIndex]);
        if (head >= 0) {
          const s = struck[head], end = spans[noteIndex][1];
          struck[head] = { ...s, end };
          if (hold && !rules) hits[s.index] = s.made(s.start, s.pitched, s.gain, end - s.start, s.pitch, s.velocity, MAX);
        }
        return;
      }
      const key = note.pitch ?? root, semitones = Math.max(-36, Math.min(36, key - root));
      if (sliceList && (key < root || key >= root + sliceList.length)) return;
      const whole = sliceList ? sliceList[semitones] : sample, velocity = Math.max(1, Math.min(127, note.velocity ?? 96)), rawKey = note.pitch ?? zone.root;
      if (rawKey < zone.keyLo || rawKey > zone.keyHi || velocity < zone.velLo || velocity > zone.velHi) return;
      if (matched++ % zone.seqLength + 1 !== zone.seqPos && zone.seqLength > 1) return;
      if (zone.randLo > 0 || zone.randHi < 1) {
        const pick = modRandom(o.seed ?? 0n, noteIndex);
        if (pick < zone.randLo || (pick >= zone.randHi && zone.randHi < 1)) return;
      }
      const [start] = spanOf(note), beats = note.beats ?? 1;
      const cents = !two ? semitones * 100 : sliceList ? sliceCents(two) : centsOf(two, semitones, velocity, zone.tune, tuning, root);
      const skip = !two ? 0 : skipOf(two, velocity, rate, whole.length), cacheKey = `${cents}/${skip}/${sliceList ? semitones : 0}`;
      let pitched = shifted.get(cacheKey);
      if (!pitched) {
        const source = skip > 0 ? whole.subarray(skip) : whole;
        pitched = movedNote(source, cents, !!two?.keepFormants, rate);
        shifted.set(cacheKey, pitched);
      }
      const noteSamples = Math.max(1, beatFrames(beats, samplesPerBar, beatsPerBar));
      if (zone.trigger === 'first' || zone.trigger === 'legato') {
        const otherSounds = spans.some((span, index) => index !== noteIndex && span[0] < start && span[1] > start);
        if (otherSounds === (zone.trigger === 'first')) return;
      }
      // an SFZ region with its own sound: its amplifier envelope, filter, LFOs and velocity response replace the ones of the block
      const baseSpec = samplerVoiceOf(zone.sfz?.voice, two?.voice), baseAmp = zone.sfz?.amp ?? two?.amp, envMoves = zone.sfz?.envMoves ?? null;
      // the controllers that move a time, a sustain or a level of an envelope are read at the start of the note (twin of EnvMove)
      const ccAtStart = (atFrame) => (n, ms) => n === VELOCITY_CONTROLLER ? velocity / 127 : ccLanes?.smoothed(n, atFrame, zone.sfz?.ccDefaults?.[n] ?? 0, ms, rate, M)
        ?? zone.sfz?.ccDefaults?.[n] ?? 0;
      const ampAt = (atFrame) => (baseAmp && envMoves ? adjustAmp(baseAmp, envMoves, ccAtStart(atFrame)) : baseAmp);
      const specAt = (atFrame) => (baseSpec && envMoves ? adjustVoice(baseSpec, envMoves, ccAtStart(atFrame)) : baseSpec);
      const voiceSpec = baseSpec;
      let noteGain = zone.sfz?.velGain ? Math.floor(Math.floor(zone.sfz.velGain[velocity] * gain / 32768) * zone.gain / 32768) : Math.floor(Math.floor(velocity * gain / 127) * zone.gain / 32768);
      // the expression marks of the note: x, y, pressure and timbre are sources of the matrix, the gain (tenths of a dB) scales the note
      const expr = { x: (note.x ?? 0) / 100, y: (note.y ?? 0) / 100, pressure: (note.pressure ?? 0) / 100, timbre: ((note.timbre ?? 50) - 50) / 50, curves: curvesOf(note.curves) };
      if (note.gain) noteGain = roundHalfEven(noteGain * M.exp10(note.gain / 200));
      const shaped = (atFrame, from, noteLength, notePitch, noteVelocity, held) => (two && (panSide !== 0 || expr.curves || (voiceSpec && (voiceSpec.filters.length > 0 || voiceSpec.mods.length > 0
          || shaperActive(voiceSpec.shaper))))
        ? shapeHeard(atFrame, (o.ampleVersion ?? 3) >= 3 ? heardPart(from, held ? Math.max(1, noteLength) : MAX, ampAt(atFrame), rate) : from, noteLength, notePitch, noteVelocity, held)
        : from);
      // from ample 3 on a held note is costed and shaped only as far as its hit can hear it (heardPart, #2443)
      const shapeHeard = (atFrame, from, noteLength, notePitch, noteVelocity, held) =>
        shape((shapedFrames = reserveShaped(shapedFrames, worstLength(from.length, bendsOf(specAt(atFrame), expr.curves))), from),
          specAt(atFrame) ?? EMPTY_VOICE, rate, notePitch, noteVelocity, held ? Math.max(1, noteLength) : MAX, atFrame, bpm, Math.trunc(beatsPerBar), panSide, probe.seen,
          Math.max(-1, Math.min(1, two.pan + zone.pan)), expr, ccLanes, M, clockStart);
      // off: the frame after the start a new note lets this one go at (MAX for none), also a one-shot
      const made = (atFrame, from, level, writtenLength, notePitch, noteVelocity, off) => {
        const noteLength = Math.min(writtenLength, off), held = hold || off !== MAX;
        if (!two) return samplerHit(atFrame, from, hold ? Math.min(from.length, Math.max(1, noteLength)) : from.length, level, hold, fadeAt(atFrame), o.wide === true);
        const loop = zone.loop ?? two.loop;
        if (loop || two.sustainLoop) {
          const part = sliceList ? sliceList[notePitch - root] : sample, skip2 = skipOf(two, noteVelocity, rate, part.length);
          const skipped = skip2 > 0 ? part.subarray(skip2) : part;
          // a loop that is bent reads faster than the recorded pitch: it is made that much longer so it still loops when the note is let go
          const stretch = two && (panSide !== 0 || expr.curves || (voiceSpec && (voiceSpec.filters.length > 0 || voiceSpec.mods.length > 0 || shaperActive(voiceSpec.shaper))))
            ? bendFactor(specAt(atFrame), expr.curves, M) : 1;
          shapedFrames = reserveShaped(shapedFrames, Math.ceil(noteLength * stretch));
          const looped = loopedPart(skipped, loop, two.sustainLoop, ampAt(atFrame), rate, two.keepFormants,
            sliceList ? sliceCents(two) : centsOf(two, notePitch - root, noteVelocity, zone.tune, tuning, root), Math.ceil(noteLength * stretch), Math.ceil((total - atFrame) * stretch));
          return envelopeHit(atFrame, shaped(atFrame, looped, noteLength, notePitch, noteVelocity, true), level, ampAt(atFrame),
            Math.max(1, noteLength), rate, noteVelocity, notePitch, M, float);
        }
        return envelopeHit(atFrame, shaped(atFrame, from, noteLength, notePitch, noteVelocity, held), level, ampAt(atFrame),
          held ? Math.max(1, noteLength) : MAX, rate, noteVelocity, notePitch, M, float);
      };
      if (start < total) {
        struck.push({ index: hits.length, start, pitched, gain: noteGain, pitch: root + semitones, end: start + noteSamples, velocity, note: noteIndex, made,
          channel: note.channel ?? 0, key: rawKey, zone: zoneIndex, hold });
        // with rules its place in the order; the hit comes after the last note
        hits.push(rules ? { start, total: 0, step: () => 0 } : made(start, pitched, noteGain, noteSamples, root + semitones, velocity, MAX));
        groups.push(zone.group);
      }
    });
    // a release sounds once for a note, however many attack zones (layers) answered it
    for (const s of struck) if (!releasedNotes.has(s.note)) { releasedNotes.add(s.note); allStruck.push(s); }
    played.push(...struck);
  }
  if (rules) allStruck = meetNotes(hits, played, allStruck, rules, spans, rate, float);
  if (two && groups.some((g) => g > 0)) groupChoke(hits, groups, zones, two.chokeFadeMs, rate, float);
  if (two) choke(hits, o, two, float);
  // a release-triggered zone sounds where each note ends
  for (const zone of zones.filter((z) => z.isRelease)) {
    for (const s of allStruck) {
      if (s.end >= total || s.pitch < zone.keyLo || s.pitch > zone.keyHi || s.velocity < zone.velLo || s.velocity > zone.velHi) continue;
      const cents = Math.max(-2400, Math.min(2400, (s.pitch - zone.root) * 100 + zone.tune + tuningCents(tuning, s.pitch))), tail = movedNote(zone.sample, cents, !!two?.keepFormants, rate);
      hits.push(samplerHit(s.end, tail, tail.length, Math.floor(Math.floor(s.velocity * gain / 127) * zone.gain / 32768), false, fade));
      groups.push(0);
    }
  }
  if (two?.release) {
    const tail = readFile(o, two.release.file, 'release sample', sampleChannel, probe);
    const releaseGain = centiDbGain(Math.max(-6000, Math.min(2400, Math.round(two.release.gainDb * 100))), M);
    for (const s of allStruck) {
      if (s.end >= total) continue;
      const scale = 1 - two.release.velocity + two.release.velocity * s.velocity / 127;
      hits.push(samplerHit(s.end, tail, tail.length, roundHalfEven(releaseGain * scale), false, fade));
    }
  }
  return hits;
}

// makes the hits of the notes with what the notes after them do to them; returns the notes whose release still sounds, with the frame their key is let go at
function meetNotes(hits, played, allStruck, rules, spans, rate, float) {
  const of = voiceMeetings(rules, played.map((n) => ({ channel: n.channel, note: n.key, sample: n.zone, start: spans[n.note][0] })));
  const cutFade = Math.max(1, roundHalfEven(DECLICK_MS * rate / 1000)), fadeOut = roundHalfEven(rules.fadeOutMs * rate / 1000), ends = new Map();
  for (const n of played) {
    const [from, to] = spans[n.note], length = n.hold ? n.end - n.start : to - from, { off, cut, fade } = of(n.channel, n.key, n.zone, n.start);
    let hit = n.made(n.start, n.pitched, n.gain, length, n.pitch, n.velocity, off === MAX ? MAX : off - n.start);
    if (fade !== MAX && fade - n.start < hit.total) hit = chokedHit(hit, fade - n.start, fadeOut, float);
    if (cut !== MAX && cut - n.start < hit.total) hit = chokedHit(hit, cut - n.start, cutFade, float);
    hits[n.index] = hit;
    const letGo = Math.min(n.end, off);
    ends.set(n.index, Math.min(cut, fade) < letGo ? -1 : letGo);   // -1: a new note silences it before its key is let go
  }
  return allStruck.filter((s) => ends.get(s.index) >= 0).map((s) => ({ ...s, end: ends.get(s.index) }));
}

// the first piece of the note each piece belongs to: a piece marked tie goes on with the piece of the same key and channel that ends where it starts (twin of TieHeads)
export function tieHeads(notes, spans) {
  const heads = notes.map((_, i) => i), open = new Map();
  const order = notes.map((_, i) => i).sort((a, b) => (spans[a][0] < spans[b][0] ? -1 : spans[a][0] > spans[b][0] ? 1 : a - b));
  for (const i of order) {
    if (spans[i][0] === Number.MIN_SAFE_INTEGER) continue;
    const key = `${notes[i].pitch ?? -1}:${notes[i].channel ?? -1}`;
    if (!open.has(key)) open.set(key, []);
    const ends = open.get(key);
    const before = notes[i].tie === true ? ends.findLastIndex((e) => tieContinues(e.end, spans[i][0])) : -1;
    if (before >= 0) { heads[i] = ends[before].head; ends.splice(before, 1); }
    ends.push({ end: spans[i][1], head: heads[i] });
  }
  return heads;
}

// a note of a looping sampler: the loop is made long enough for the note and its release at the recorded pitch, then moved to the pitch of the note
// (with formant keep the move keeps the length, so the loop is made as long as the note)
function loopedPart(part, loop, held, amp, rate, keepFormants, cents, noteLength, room) {
  const tail = Math.ceil(amp.release * 4 * rate / 1000), wanted = Math.max(1, Math.min(Math.max(1, room), noteLength + tail)), clamped = Math.max(-2400, Math.min(2400, cents));
  const ratio = keepFormants ? 65536 : ratioQ16OfCents(clamped), source = Math.floor((wanted + 1) * ratio / 65536) + 2, gate = Math.floor(noteLength * ratio / 65536) + 1;
  const extended = held ? holdLoop(part, held, loop, rate, source, gate) : extendLoop(part, loop, rate, source, gate);
  return movedNote(extended, clamped, !!keepFormants, rate);
}

function choke(hits, o, two, float) {
  const cuts = [];
  // self on, or a group that cuts itself (cutsItself of voice-sampler-patch.mjs, SamplerPatch.CutsItself)
  if (two.chokeSelf || (two.chokeGroup && two.chokeGroup === two.chokeCuts)) cuts.push(...hits.map((h) => h.start));
  for (const note of o.chokeNotes ?? []) {
    const bar = note.bar ?? 1;
    if (note.tie === true || bar < o.firstBar || bar >= o.firstBar + o.bars) continue;
    if (cuts.length >= 100000) throw new AmpleError(`${o.block ?? 'sampler'}: more than 100000 choke notes`);
    cuts.push((bar - o.firstBar) * o.samplesPerBar + beatFrames(note.beat ?? 0, o.samplesPerBar, o.beatsPerBar));
  }
  if (!cuts.length) return;
  const sorted = [...new Set(cuts)].sort((a, b) => a - b), fade = Math.max(1, roundHalfEven(two.chokeFadeMs * o.rate / 1000));
  for (let i = 0; i < hits.length; i++) {
    const hit = hits[i];
    let next = sorted.findIndex((c) => c > hit.start);
    if (next < 0) next = sorted.length;
    if (next < sorted.length && sorted[next] - hit.start < hit.total) hits[i] = chokedHit(hit, sorted[next] - hit.start, fade, float);
  }
}

// a note of a group cuts the sounding notes of the groups its zone names (cuts)
function groupChoke(hits, groups, zones, fadeMs, rate, float) {
  const rules = new Set();
  for (const z of zones) { if (z.group > 0 && z.cuts > 0) rules.add(`${z.group}/${z.cuts}`); if (z.group > 0 && z.cutBy > 0) rules.add(`${z.cutBy}/${z.group}`); }
  const fade = Math.max(1, roundHalfEven(fadeMs * rate / 1000)), starts = hits.map((h, i) => [h.start, groups[i]]);
  for (let i = 0; i < hits.length; i++) {
    if (groups[i] <= 0) continue;
    let cut = Infinity;
    for (const [start, group] of starts) if (start > hits[i].start && start < cut && rules.has(`${group}/${groups[i]}`)) cut = start;
    if (cut !== Infinity && cut - hits[i].start < hits[i].total) hits[i] = chokedHit(hits[i], cut - hits[i].start, fade, float);
  }
}

// the file cut into parts: equal, or at the points
function slice(part, cut, rate, onsets) {
  if (cut.transients && !onsets) throw new AmpleError('slices mode transients needs the file of the block, not zones or an sfz');
  const starts = onsets ? [0, ...onsets.map((s) => Math.min(part.length, s))] : cut.pointsMs.length > 0 ? [0, ...cut.pointsMs.map((ms) => Math.min(part.length, roundHalfEven(ms * rate / 1000)))]
    : Array.from({ length: cut.count }, (_, i) => Math.floor(part.length * i / cut.count));
  return starts.map((s, i) => { const to = i + 1 < starts.length ? starts[i + 1] : part.length; return to > s ? part.subarray(s, to) : new Int16Array(0); });
}

export { shape as shapeNote, EMPTY_VOICE };
