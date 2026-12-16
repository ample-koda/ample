// The envelopes and LFOs of the voice engine beyond the DAHDSR envelope (plan instrument-depth ID04): the JavaScript twin of Ample.Audio.Voice.Modulators.
// Shared corpus: spec-tests/voice-modulators/cases.json (values within 1e-9). @ample:voice-modulators
import { envelopeShape } from './voice-core.mjs';
import { requireMath } from './sample-math.mjs';
import { explicitKey, seededStep } from './note-random.mjs';

export const MAX_ENVELOPE_POINTS = 32;
export const LFO_SHAPES = ['sine', 'triangle', 'saw-up', 'saw-down', 'square', 'pulse', 'sample-hold', 'smooth-random', 'custom'];
export const LFO_OUTPUTS = ['bipolar', 'unipolar', 'one-shot'];
const RANDOM_STEPS = 1 << 24;
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/** The seconds of a synced time (twin of Modulators.SyncedSeconds): a note value 1/64..32/1 (d dotted, t triplet) or 1..32 bars. */
export function syncedSeconds(text, bpm, beatsPerBar = 4) {
  let t = String(text).trim(), beats;
  const bad = () => new Error(`"${text}" is not a synced time: write a note value from 1/64 to 32/1 (1/8d dotted, 1/4t triplet) or 1 to 32 bars.`);
  if (t.endsWith('bars') || t.endsWith('bar')) {
    const number = t.replace(/s$/, '').slice(0, -3).trim(), bars = /^[0-9]+(\.[0-9]+)?$/.test(number) ? Number(number) : NaN;
    if (!(bars >= 1 && bars <= 32)) throw bad();
    beats = bars * beatsPerBar;
  } else {
    const factor = t.endsWith('d') ? 1.5 : t.endsWith('t') ? 2 / 3 : 1;
    if (factor !== 1) t = t.slice(0, -1);
    const m = /^([0-9]+)\/([0-9]+)$/.exec(t);
    if (!m || Number(m[1]) < 1 || Number(m[2]) < 1) throw bad();
    const whole = Number(m[1]) / Number(m[2]);
    if (whole < 1 / 64 || whole > 32) throw bad();
    beats = 4 * whole * factor;
  }
  return beats * 60 / bpm;
}

/** The output of an envelope level (twin of Modulators.Output). */
export function modOutput(level, bipolar, invert) {
  const v = bipolar ? 2 * level - 1 : level;
  return !invert ? v : bipolar ? -v : 1 - v;
}

/** The level of a multi-point envelope { points: [{ ms, level, curve, tension }], loopStart, loopEnd, sustainPoint, loopCount } (twin of Modulators.Level). */
// M: the block's maths (sample-math.mjs, #2515), required (#2707), as for every level and LFO below
export function multiEnvelopeLevel(e, frame, gateOff, rate, startLevel, M) {
  requireMath(M);
  const p = e.points, n = p.length, loopStart = e.loopStart ?? -1, loopEnd = e.loopEnd ?? -1, sustainPoint = e.sustainPoint ?? -1;
  if (n < 1 || n > MAX_ENVELOPE_POINTS) throw new Error('A multi-point envelope has 1 to 32 points.');
  const looping = loopStart >= 0 && loopEnd > loopStart && loopEnd < n, sustain = sustainPoint >= 0 && sustainPoint < n ? sustainPoint : -1;
  const dur = (i) => Math.max(0, p[i].ms) * rate / 1000;
  const into = (i, from, f) => {
    const d = dur(i);
    return d <= 0 ? p[i].level : from + (p[i].level - from) * envelopeShape(p[i].curve ?? 'linear', f / d, p[i].tension ?? 0.5, M);
  };
  const run = (first, last, from, f) => {
    for (let i = first; i <= last; i++) {
      const d = dur(i);
      if (f < d) return { level: into(i, from, f), left: 0, inside: true };
      f -= d;
      from = p[i].level;
    }
    return { level: from, left: f, inside: false };
  };
  const held = (at) => {
    const stop = looping ? loopEnd : sustain >= 0 ? sustain : n - 1, r = run(0, stop, startLevel, at);
    if (r.inside || !looping) return r.level;
    let length = 0;
    for (let i = loopStart + 1; i <= loopEnd; i++) length += dur(i);
    if (length <= 0) return r.level;
    if ((e.loopCount ?? 0) > 0 && r.left >= (e.loopCount - 1) * length) return p[loopEnd].level;
    return run(loopStart + 1, loopEnd, p[loopEnd].level, r.left % length).level;
  };
  const release = looping ? loopEnd + 1 : sustain >= 0 ? sustain + 1 : -1;
  if (frame < 0) return startLevel;
  if (frame < gateOff || release < 0) return held(frame);
  return run(release, n - 1, held(gateOff), frame - gateOff).level;
}

// the random value of an LFO step (the key is made only for a random shape)
const lfoRandom = (s, k) => seededStep(explicitKey(BigInt(s.seed)), 'lfo.random', k, RANDOM_STEPS) / (RANDOM_STEPS - 1) * 2 - 1;
const smoothRandom = (a, b, t, M) => a + (b - a) * (1 - M.cos(Math.PI * t)) / 2;
function custom(points, phase) {
  if (!points?.length) return 0;
  const p = [...points].sort((a, b) => a[0] - b[0]);
  for (let i = 0; i + 1 < p.length; i++) {
    if (phase >= p[i][0] && phase <= p[i + 1][0]) {
      const w = p[i + 1][0] - p[i][0];
      return w <= 0 ? p[i + 1][1] : p[i][1] + (p[i + 1][1] - p[i][1]) * (phase - p[i][0]) / w;
    }
  }
  const last = p[p.length - 1], firstX = p[0][0] + 1, x = phase < p[0][0] ? phase + 1 : phase, span = firstX - last[0];
  return span <= 0 ? last[1] : last[1] + (p[0][1] - last[1]) * (x - last[0]) / span;
}

/** The value of an LFO (twin of Modulators.Lfo); points of a custom shape are [x, y] pairs. */
export function lfoValue(spec, noteFrame, songFrame, rate, bpm, beatsPerBar, M) {
  requireMath(M);
  const s = lfoSettings(spec);
  return lfoAt(s, lfoHz(s, bpm ?? 120, beatsPerBar ?? 4), noteFrame, songFrame, rate, M);
}

/** lfoValue for one spec, tempo and rate: (noteFrame, songFrame) => the value; the settings and the rate are worked out once. */
export function lfoRunner(spec, rate, bpm, beatsPerBar, M) {
  requireMath(M);
  const s = lfoSettings(spec), hz = lfoHz(s, bpm ?? 120, beatsPerBar ?? 4);
  return (noteFrame, songFrame) => lfoAt(s, hz, noteFrame, songFrame, rate, M);
}

const lfoSettings = (spec) => ({ shape: 'sine', rateHz: 1, sync: '', width: 0.5, phase: 0, delayMs: 0, fadeInMs: 0, retrigger: 'note', output: 'bipolar', points: null, seed: 0, ...spec });
const lfoHz = (s, bpm, beatsPerBar) => (s.sync ? 1 / syncedSeconds(s.sync, bpm, beatsPerBar) : Math.max(0, s.rateHz));
function lfoAt(s, hz, noteFrame, songFrame, rate, M) {
  const ms = noteFrame * 1000 / rate;
  const depth = ms < s.delayMs ? 0 : s.fadeInMs > 0 ? clamp((ms - s.delayMs) / s.fadeInMs, 0, 1) : 1;
  const cycles = (s.retrigger === 'free' ? songFrame : noteFrame) * hz / rate + s.phase, once = s.output === 'one-shot';
  const phase = once ? clamp(cycles - s.phase, 0, 1) : cycles - Math.floor(cycles);
  const step = once ? 0 : Math.floor(cycles);
  const v = s.shape === 'triangle' ? (phase < 0.25 ? 4 * phase : phase < 0.75 ? 2 - 4 * phase : 4 * phase - 4)
    : s.shape === 'saw-up' ? 2 * phase - 1 : s.shape === 'saw-down' ? 1 - 2 * phase : s.shape === 'square' ? (phase < 0.5 ? 1 : -1)
      : s.shape === 'pulse' ? (phase < clamp(s.width, 0, 1) ? 1 : -1) : s.shape === 'sample-hold' ? lfoRandom(s, step)
        : s.shape === 'smooth-random' ? smoothRandom(lfoRandom(s, step), lfoRandom(s, step + 1), phase, M) : s.shape === 'custom' ? custom(s.points, phase)
          : M.sin(2 * Math.PI * phase);
  return s.output === 'bipolar' ? v * depth : (v + 1) / 2 * depth;
}
