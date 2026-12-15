// The modulation matrix of the voice engine (plan instrument-depth ID05): the JavaScript twin of Ample.Audio.Voice.ModMatrix.
// Shared corpus: spec-tests/voice-modmatrix/cases.json (values within 1e-9). @ample:voice-modmatrix
import { explicitKey, seededStep } from './note-random.mjs';
import { requireMath } from './sample-math.mjs';

export const MOD_SLOT_CEILING = 256;
export const MOD_CURVES = ['linear', 'exponential', 'logarithmic', 's-curve'];
const FIXED_SOURCES = ['velocity', 'release-velocity', 'key', 'aftertouch', 'poly-aftertouch', 'modwheel', 'pitchbend', 'x', 'y', 'pressure', 'age', 'random', 'follow', 'constant', 'accent'];
/** Every source, in the order of the value array: env1..8, lfo1..8, macro1..8, the fixed ones, cc0..cc127. */
export const MOD_SOURCES = [
  ...[1, 2, 3, 4, 5, 6, 7, 8].map((i) => `env${i}`),
  ...[1, 2, 3, 4, 5, 6, 7, 8].map((i) => `lfo${i}`),
  ...[1, 2, 3, 4, 5, 6, 7, 8].map((i) => `macro${i}`),
  ...FIXED_SOURCES,
  ...Array.from({ length: 128 }, (_, i) => `cc${i}`),
  'timbre', // last, so that no older source changes its place
];
const SOURCE_INDEX = new Map(MOD_SOURCES.map((n, i) => [n, i]));
export const modSourceIndex = (name) => SOURCE_INDEX.get(name) ?? -1;

const add = (span, min, max, unit) => ({ mode: 'add', span, min, max, unit });
const octaves = (span, min, max, unit) => ({ mode: 'octaves', span, min, max, unit });
const TABLE = {
  'osc.pitch': ['osc', add(48, -96, 96, 'semitones')], 'osc.fine': ['osc', add(100, -100, 100, 'cents')],
  'osc.level': ['osc', add(48, -96, 12, 'dB')], 'osc.pan': ['osc', add(100, -100, 100, '%')],
  'osc.width': ['osc', add(49, 1, 99, '%')], 'osc.position': ['osc', add(1, 0, 1, '')],
  'osc.phase': ['osc', add(360, 0, 360, 'degrees')], 'osc.ring': ['osc', add(100, 0, 100, '%')], 'osc.am': ['osc', add(100, 0, 100, '%')],
  'osc.unison.detune': ['osc', add(100, 0, 1200, 'cents')], 'osc.unison.spread': ['osc', add(100, 0, 100, '%')],
  'osc.unison.blend': ['osc', add(100, 0, 100, '%')], 'osc.unison.pitch-spread': ['osc', add(1, 0, 4, 'octaves')],
  'filter.cutoff': ['filter', octaves(8, 20, 20000, 'Hz')], 'filter.resonance': ['filter', add(100, 0, 100, '%')],
  'filter.drive': ['filter', add(100, 0, 100, '%')], 'filter.gain': ['filter', add(24, -24, 24, 'dB')], 'filter.vowel': ['filter', add(4, 0, 4, '')],
  'filters.mix': ['filters', add(100, 0, 100, '%')],
  'env.delay': ['env', octaves(4, 0, 60000, 'ms')], 'env.attack': ['env', octaves(4, 0, 60000, 'ms')], 'env.hold': ['env', octaves(4, 0, 60000, 'ms')],
  'env.decay': ['env', octaves(4, 0, 60000, 'ms')], 'env.sustain': ['env', add(1, 0, 1, '')], 'env.release': ['env', octaves(4, 0, 60000, 'ms')],
  'lfo.rate': ['lfo', octaves(4, 0.001, 200, 'Hz')], 'lfo.depth': ['lfo', add(1, 0, 2, '')], 'lfo.width': ['lfo', add(1, 0, 1, '')],
  'op.level': ['op', add(1, 0, 1, '')], 'op.output': ['op', add(1, 0, 1, '')], 'op.ratio': ['op', octaves(4, 0, 64, '')],
  'op.feedback': ['op', add(8, 0, 8, '')], 'op.detune': ['op', add(1200, -1200, 1200, 'cents')],
  'link.index': ['link', add(10, 0, 100, '')], 'link.depth': ['link', add(1, 0, 1, '')],
  'amp.level': ['amp', add(48, -96, 12, 'dB')], 'amp.pan': ['amp', add(100, -100, 100, '%')], 'amp.pitch': ['amp', add(48, -96, 96, 'semitones')],
  'shaper.drive': ['shaper', add(48, 0, 48, 'dB')], 'shaper.bias': ['shaper', add(100, -100, 100, '%')], 'shaper.mix': ['shaper', add(100, 0, 100, '%')],
};
export const MOD_DESTINATION_KINDS = Object.keys(TABLE);

/** The destination of a path (twin of ModDestinations.Find), or null. counts: { oscillators, filters, envelopes, lfos, operators, links, shaper }. */
export function findModDestination(path, counts) {
  if (typeof path !== 'string' || !path) return null;
  const dot = path.indexOf('.');
  if (dot < 1) return null;
  const head = path.slice(0, dot), rest = path.slice(dot + 1);
  let cut = head.length;
  while (cut > 0 && head[cut - 1] >= '0' && head[cut - 1] <= '9') cut--;
  const kind = head.slice(0, cut), digits = head.slice(cut);
  if (digits.length === 0) {
    const one = Object.hasOwn(TABLE, `${head}.${rest}`) ? TABLE[`${head}.${rest}`] : null;
    return one && one[0] === head && (head === 'amp' || head === 'filters' || (counts.shaper === true && head === 'shaper')) ? one[1] : null;
  }
  if (digits.length > 2 || digits[0] === '0') return null;
  const n = Number(digits);
  const max = { osc: counts.oscillators, filter: counts.filters, env: counts.envelopes, lfo: counts.lfos, op: counts.operators, link: counts.links }[kind] ?? 0;
  if (n < 1 || n > max) return null;
  const hit = Object.hasOwn(TABLE, `${kind}.${rest}`) ? TABLE[`${kind}.${rest}`] : null;
  return hit && hit[0] === kind ? hit[1] : null;
}

/** Applies an offset (1 is the full span) to a base value (twin of ModDestinations.Apply). */
// M: the block's maths (sample-math.mjs, #2515), required (#2707); exp(x ln 2) is EngineMath.Exp2 under exact, the legacy reading's own form else
export function applyModDestination(d, base, offset, M) {
  const v = d.mode === 'add' ? base + offset * d.span : base * M.exp(offset * d.span * Math.LN2);
  return Math.max(d.min, Math.min(d.max, v));
}

/** A source value shaped by a curve, symmetric around 0 (twin of ModMatrix.Shape). */
export function shapeModSource(curve, v) {
  const a = Math.min(1, Math.abs(v));
  const y = curve === 'exponential' ? a * a : curve === 'logarithmic' ? Math.sqrt(a) : curve === 's-curve' ? a * a * (3 - 2 * a) : a;
  return v < 0 ? -y : y;
}

export const modKey = (note) => Math.max(-1, Math.min(1, (note - 60) / 60));
export const modAge = (seconds) => Math.max(0, Math.min(1, seconds / 10));
/** The source `random` of a note: 0..1 from the seed and the number of the note. */
export function modRandom(seed, noteIndex) {
  const steps = 1 << 24;
  return seededStep(explicitKey(BigInt(seed)), 'mod.random', noteIndex, steps) / (steps - 1);
}
/** The value of the source `accent` for a note: the amount at or above the threshold velocity, else 0. */
export const accentValue = (accent, velocity) => (velocity >= (accent?.threshold ?? 128) ? (accent?.amount ?? 1) : 0);

/** The problems of a list of slots (twin of ModMatrix.Problems); limit is the project's mod-slots maximum. */
export function modMatrixProblems(slots, counts, limit = 32) {
  const problems = [];
  if (slots.length > limit) problems.push(`the matrix asks for ${slots.length} mod-slots, the project allows ${limit}`);
  slots.forEach((s, i) => {
    const at = `mod ${i + 1}`;
    if (modSourceIndex(s.source) < 0) problems.push(`${at}: "${s.source}" is not a modulation source`);
    if (s.via && modSourceIndex(s.via) < 0) problems.push(`${at}: "${s.via}" is not a modulation source (via)`);
    if (!findModDestination(s.destination, counts)) problems.push(`${at}: "${s.destination}" is not a destination of this instrument`);
    if (!MOD_CURVES.includes(s.curve ?? 'linear')) problems.push(`${at}: the curve "${s.curve}" is not one of ${MOD_CURVES.join(', ')}`);
    if (!((s.amount ?? 1) >= -1 && (s.amount ?? 1) <= 1)) problems.push(`${at}: the amount must be from -100 % to 100 %`);
    if (!((s.smoothMs ?? 0) >= 0 && (s.smoothMs ?? 0) <= 10000)) problems.push(`${at}: the smoothing must be from 0 to 10000 ms`);
  });
  return problems;
}

/** The value of a 128-point curve at a source value (twin of ModMatrix.TableAt). */
export function tableAt(table, v) {
  const at = Math.min(1, Math.max(0, v)) * (table.length - 1), i = Math.min(Math.floor(at), table.length - 2);
  return table[i] + (table[i + 1] - table[i]) * (at - i);
}

// the source of a slot after its step and its curve or table (twin of ModMatrix.Shaped)
export function shaped(s, v) {
  if ((s.stepCc ?? 0) > 0) v = Math.floor(Math.round(v * 127) / s.stepCc) * s.stepCc / 127;
  return s.table && s.table.length >= 2 ? tableAt(s.table, v) : shapeModSource(s.curve ?? 'linear', v);
}

/** A matrix of slots { source, destination, amount, curve, via, smoothMs, table, stepCc } (twin of ModMatrix); evaluate(values) fills offsets. */
export function createModMatrix(slots, rate, M) {
  requireMath(M);
  if (slots.length > MOD_SLOT_CEILING) throw new Error(`A matrix has at most ${MOD_SLOT_CEILING} slots.`);
  const names = [], src = [], via = [], target = [], pole = [], smoothed = slots.map(() => 0);
  for (const s of slots) {
    const a = modSourceIndex(s.source), b = s.via ? modSourceIndex(s.via) : -1;
    if (a < 0) throw new Error(`"${s.source}" is not a modulation source.`);
    if (s.via && b < 0) throw new Error(`"${s.via}" is not a modulation source.`);
    let at = names.indexOf(s.destination);
    if (at < 0) { names.push(s.destination); at = names.length - 1; }
    src.push(a); via.push(b); target.push(at);
    const ms = Math.max(0, s.smoothMs ?? 0);
    pole.push(ms <= 0 ? 0 : M.exp(-1000 / (ms * rate)));
  }
  const offsets = names.map(() => 0);
  return {
    destinations: names,
    offsets,
    reset() { smoothed.fill(0); },
    evaluate(values) {
      for (let j = 0; j < offsets.length; j++) offsets[j] = 0;   // a loop: Array fill was most of the time of a matrix with one slot
      for (let i = 0; i < slots.length; i++) {
        const s = slots[i];
        let v = shaped(s, values[src[i]]) * (s.amount ?? 1);
        if (via[i] >= 0) v *= values[via[i]];
        if (pole[i] > 0) { smoothed[i] = pole[i] * smoothed[i] + (1 - pole[i]) * v; v = smoothed[i]; }
        offsets[target[i]] += v;
      }
      return offsets;
    },
    offsetOf(destination) { const i = names.indexOf(destination); return i < 0 ? 0 : offsets[i]; },
  };
}

/** The envelope follower (twin of EnvelopeFollower): process(x) gives the level of an audio input. */
export function createEnvelopeFollower(attackMs, releaseMs, rate, M) {
  requireMath(M);
  const attack = attackMs <= 0 ? 0 : M.exp(-1000 / (attackMs * rate)), release = releaseMs <= 0 ? 0 : M.exp(-1000 / (releaseMs * rate));
  let level = 0;
  return { process(x) { const a = Math.abs(x), p = a > level ? attack : release; level = p * level + (1 - p) * a; return level; } };
}
