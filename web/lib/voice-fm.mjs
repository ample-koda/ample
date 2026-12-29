// The FM operators of the voice engine (plan instrument-depth M7): the JavaScript twin of Ample.Audio.Voice.FmOperators. Waves of the oscillators that modulate each other through a
// free matrix (phase, frequency, ring or amplitude). At every frame they are worked out from the last to the first, so a connection from a higher numbered operator arrives in the same
// frame and one from a lower numbered operator one frame later. Feedback is the mean of the operator's last two samples. Quality high runs the whole stack at 4 times the rate.
// Shared with the engine through the vectors of web/lib/dsp-vectors/ (synth~fm-*). @ample:voice-fm
import { StableRng } from './stable-rng.mjs';
import { envelopeLevel } from './voice-core.mjs';
import { findModDestination, applyModDestination } from './voice-modmatrix.mjs';
import { ringGain } from './clientside-ringmod.mjs';
import { wave as shapeWave, pulseOffset, unit, decimation, DECIMATION_PAD, wavetableFromSamples, namedWavetable, sampleSpeed } from './voice-oscillators.mjs';
import { requireMath } from './sample-math.mjs';

export const MAX_OPERATORS = 8;
/** The most the keyboard scaling multiplies a level by (about 24 dB). */
export const MAX_KEY_GAIN = 16;
const MASK = (1n << 64n) - 1n;
const TWO_PI = 2 * Math.PI;

/** What the keyboard scaling makes of the level of an operator at a note (twin of FmOperators.KeyGain): 1 at the break note. */
// M: the block's maths (sample-math.mjs, #2515), required (#2707), as for addFm
export function keyGain(op, note, M) {
  requireMath(M);
  const below = note < op.keyBreak, depth = below ? op.keyLow : op.keyHigh, octaves = Math.abs(note - op.keyBreak) / 12;
  if (depth === 0 || octaves === 0) return 1;
  const gain = (below ? op.keyLowCurve : op.keyHighCurve) === 'linear' ? 1 + (M.exp10(depth / 20) - 1) * octaves : M.exp10(depth * octaves / 20);
  return Math.max(0, Math.min(MAX_KEY_GAIN, gain));
}

const DESTINATIONS = (() => {
  const counts = { oscillators: 0, filters: 0, envelopes: 0, lfos: 0, operators: 1, links: 1 }, find = (path) => findModDestination(path, counts);
  return { op: { level: find('op1.level'), output: find('op1.output'), ratio: find('op1.ratio'), feedback: find('op1.feedback'), detune: find('op1.detune') },
    link: { index: find('link1.index'), depth: find('link1.depth') } };
})();
// an option as the matrix moves it at this frame (the lane has one value per frame of the voice), or as written
const moved = (lane, kind, option, written, frame, oversample, M) => (lane
  ? applyModDestination(DESTINATIONS[kind][option], written, lane[Math.min(Math.floor(frame / oversample), lane.length - 1)], M) : written);

/**
 * Adds the heard operators of one voice to the channels of where each goes (twin of FmOperators.AddInto).
 * fm: { operators, links }; at(i): { pitch, envelopeFrame, gateOff, velocity, note } of frame i of the voice; target: { left, right, left2, right2, directLeft, directRight } (Float64Arrays
 * or null); options: { tables (by name), samples (by operator index), seed (BigInt), startFrame, moves (offsets by destination path) }; M: the block's maths.
 */
export function addFm(fm, at, frames, sampleRate, target, options, M) {
  requireMath(M);
  options ??= {};
  if (!fm.operators.some((o) => o.quality === 'high')) { addCore(fm, at, frames, sampleRate, 1, target, options, M); return; }
  const DECIMATION = decimation(M);
  // high quality: the whole stack runs at 4 times the rate, so what a modulation makes above half the rate is filtered off before it can fold back
  const factor = 4, middle = (DECIMATION.length - 1) / 2, total = factor * (frames + DECIMATION_PAD);
  const own = (t) => (t ? new Float64Array(total) : null);
  const fast = {
    left: own(target.left), right: own(target.right), left2: own(target.left2), right2: own(target.right2), directLeft: own(target.directLeft), directRight: own(target.directRight),
  };
  const MAX = Number.MAX_SAFE_INTEGER;
  const atFast = (j) => {
    const i = Math.min(Math.floor(j / factor), frames - 1), v = at(i);
    return { ...v, envelopeFrame: v.envelopeFrame * factor + (j - factor * i), gateOff: v.gateOff === MAX ? MAX : v.gateOff * factor };
  };
  addCore(fm, atFast, total, sampleRate * factor, factor, fast, { ...options, startFrame: (options.startFrame ?? 0) * factor }, M);
  const down = (to, from) => {
    if (!to) return;
    for (let k = 0; k < frames; k++) {
      let sum = 0;
      for (let n = 0; n < DECIMATION.length; n++) {
        const j = factor * k - middle + n;
        if (j >= 0 && j < total) sum += DECIMATION[n] * from[j];
      }
      to[k] += sum;
    }
  };
  for (const name of Object.keys(fast)) down(target[name], fast[name]);
}

function addCore(fm, at, frames, sampleRate, oversample, target, options, M) {
  const { left, right, left2 = null, right2 = null, directLeft = null, directRight = null } = target;
  const { tables = null, samples = null, seed = 0n, startFrame = 0, moves = null } = options;
  const n = fm.operators.length;
  if (n > MAX_OPERATORS) throw new Error(`At most ${MAX_OPERATORS} operators.`);
  const lane = (path) => moves?.[path] ?? null;
  const matrix = new Array(n * n).fill(null), linkLane = new Array(n * n).fill(null);
  for (const link of fm.links) {
    matrix[link.from * n + link.to] = link;
    if (link.number > 0) linkLane[link.from * n + link.to] = lane(link.type === 'ring' || link.type === 'amplitude' ? `link${link.number}.depth` : `link${link.number}.index`);
  }
  const lanes = (name) => Array.from({ length: n }, (_, o) => lane(`op${o + 1}.${name}`));
  const levelLane = lanes('level'), outputLane = lanes('output'), ratioLane = lanes('ratio'), feedbackLane = lanes('feedback'), detuneLane = lanes('detune');
  const phase = new Float64Array(n), now = new Float64Array(n), last = new Float64Array(n), before = new Float64Array(n), hz = new Float64Array(n), position = new Float64Array(n);
  const random = [], noise = [], table = [], waveOf = [];
  for (let o = 0; o < n; o++) {
    const op = fm.operators[o];
    random[o] = new StableRng(BigInt.asUintN(64, BigInt(seed) ^ ((BigInt(o + 1) * 0xD6E8FEB86659FD93n) & MASK)));
    noise[o] = { p0: 0, p1: 0, p2: 0, p3: 0, p4: 0, p5: 0, p6: 0, brown: 0 };
    waveOf[o] = { wave: op.wave };
    phase[o] = op.phaseMode === 'random' ? unit(random[o]) : op.phase / 360;
    table[o] = null;
    if (op.wave === 'wavetable' && op.drawn) table[o] = wavetableFromSamples(op.drawn, M);
    else if (op.wave === 'wavetable') table[o] = tables?.[op.table] ?? namedWavetable(op.table, M);
  }
  const nextNoise = (state, wave, rng) => {
    if (wave === 'white') return 2 * unit(rng) - 1;
    if (wave === 'brown') { state.brown = 0.98 * state.brown + (2 * unit(rng) - 1) * 0.1; return state.brown * 3.5; }
    const w = 2 * unit(rng) - 1;
    state.p0 = 0.99886 * state.p0 + w * 0.0555179; state.p1 = 0.99332 * state.p1 + w * 0.0750759; state.p2 = 0.96900 * state.p2 + w * 0.1538520;
    state.p3 = 0.86650 * state.p3 + w * 0.3104856; state.p4 = 0.55000 * state.p4 + w * 0.5329522; state.p5 = -0.7616 * state.p5 - w * 0.0168980;
    const s = (state.p0 + state.p1 + state.p2 + state.p3 + state.p4 + state.p5 + state.p6 + w * 0.5362) * 0.11;
    state.p6 = w * 0.115926;
    return s;
  };
  const sampleAt = (data, p) => { const i = Math.floor(p); return !data || i < 0 || i + 1 >= data.length ? 0 : data[i] + (data[i + 1] - data[i]) * (p - i); };
  for (let i = 0; i < frames; i++) {
    const v = at(i), key = 440 * M.exp2((v.pitch - 69) / 12);
    let first = 0, second = 0, direct = 0;
    for (let o = 0; o < n; o++) {
      const op = fm.operators[o], ratio = moved(ratioLane[o], 'op', 'ratio', op.ratio, i, oversample, M);
      hz[o] = op.fixedHz > 0 ? op.fixedHz : key * ratio;
      if (detuneLane[o]) hz[o] *= M.exp2(moved(detuneLane[o], 'op', 'detune', 0, i, oversample, M) / 1200);
    }
    if (i === 0) {
      for (let o = 0; o < n; o++) {
        if (fm.operators[o].phaseMode !== 'free') continue;
        phase[o] += startFrame * hz[o] / sampleRate;
        phase[o] -= Math.floor(phase[o]);
      }
    }
    for (let o = n - 1; o >= 0; o--) {
      const op = fm.operators[o];
      let modulation = moved(feedbackLane[o], 'op', 'feedback', op.feedback, i, oversample, M) * (last[o] + before[o]) / 2, deviation = 0, gain = 1;
      for (let from = 0; from < n; from++) {
        const link = matrix[from * n + o];
        if (!link || from === o) continue;
        const m = from > o ? now[from] : last[from], ll = linkLane[from * n + o];
        if (link.type === 'frequency') deviation += moved(ll, 'link', 'index', link.amount, i, oversample, M) * hz[from] * m;
        else if (link.type === 'ring') gain *= ringGain(m, moved(ll, 'link', 'depth', link.amount, i, oversample, M));
        else if (link.type === 'amplitude') gain *= ringGain((m + 1) / 2, moved(ll, 'link', 'depth', link.amount, i, oversample, M));
        else modulation += moved(ll, 'link', 'index', link.amount, i, oversample, M) * m;
      }
      const envelope = envelopeLevel(op.env, v.envelopeFrame, v.gateOff, sampleRate, v.velocity, v.note, 0, M);
      let wave;
      if (op.wave === 'sine') wave = M.sin(TWO_PI * phase[o] + modulation);
      else if (op.wave === 'white' || op.wave === 'pink' || op.wave === 'brown') wave = nextNoise(noise[o], op.wave, random[o]);
      else if (op.wave === 'sample') {
        const rootHz = 440 * M.exp2((op.rootNote - 69) / 12), file = samples?.[o] ?? null, speed = sampleSpeed(file, sampleRate / oversample);
        wave = sampleAt(file?.frames ?? null, position[o] + modulation / TWO_PI * sampleRate / oversample / rootHz * speed);
        position[o] += (hz[o] + deviation) / rootHz / oversample * speed;
      } else {
        const read = phase[o] + modulation / TWO_PI, dt = Math.min(0.5, Math.abs(hz[o] + deviation) / sampleRate);
        wave = shapeWave(waveOf[o], read - Math.floor(read), dt, table[o], op.quality !== 'draft', op.pulseWidth, op.tablePosition, M);
      }
      now[o] = wave * envelope * moved(levelLane[o], 'op', 'level', op.level, i, oversample, M) * gain * keyGain(op, v.note, M);
      const average = op.centred && op.wave === 'pulse' ? pulseOffset(op.pulseWidth) * envelope * moved(levelLane[o], 'op', 'level', op.level, i, oversample, M) * gain * keyGain(op, v.note, M) : 0;
      const heard = moved(outputLane[o], 'op', 'output', op.output, i, oversample, M) * (now[o] - average);
      if (op.filter === 'off' && directLeft) direct += heard;
      else if (op.filter === '2' && left2) second += heard;
      else first += heard;
      phase[o] += (hz[o] + deviation) / sampleRate;
      phase[o] -= Math.floor(phase[o]);
    }
    for (let o = 0; o < n; o++) { before[o] = last[o]; last[o] = now[o]; }
    left[i] += first; right[i] += first;
    if (left2) left2[i] += second;
    if (right2) right2[i] += second;
    if (directLeft) directLeft[i] += direct;
    if (directRight) directRight[i] += direct;
  }
}
