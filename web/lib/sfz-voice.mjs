// What a region of an SFZ file says about its own sound, on the voice of the sampler 2.0 (plan instrument-depth ID11): the JavaScript twin of Sfz.SfzVoice and
// Sfz.SfzFilter (src/Ample.Audio/Engine/Sfz): filter (fil_type, cutoff, resonance, fil_keytrack, fil_keycenter, fil_veltrack, fil_gain, fileg_*), amplifier envelope
// (ampeg_*), pitch envelope (pitcheg_*), LFOs (pitchlfo_*, amplfo_*, fillfo_*) and the velocity response (amp_veltrack, amp_velcurve_N). @ample:sfz-voice
import { shaped } from './voice-modmatrix.mjs';
import { requireMath } from './sample-math.mjs';

// M, the last argument of every function here that works out a frequency or a resonance: the block's maths (sample-math.mjs, #2515), required (#2707)

const FILTER_TYPES = {
  lpf_1p: ['lowpass', 6], hpf_1p: ['highpass', 6], bpf_1p: ['bandpass', 12], brf_1p: ['notch', 12], apf_1p: ['allpass', 6], lpf_2p: ['lowpass', 12], hpf_2p: ['highpass', 12],
  bpf_2p: ['bandpass', 12], brf_2p: ['notch', 12], lpf_2p_sv: ['lowpass', 12], hpf_2p_sv: ['highpass', 12], bpf_2p_sv: ['bandpass', 12], brf_2p_sv: ['notch', 12],
  lpf_4p: ['lowpass', 24], hpf_4p: ['highpass', 24], lpf_6p: ['lowpass', 36], hpf_6p: ['highpass', 36], pkf_2p: ['peak', 12], peq: ['peak', 12], lsh: ['lowshelf', 12],
  hsh: ['highshelf', 12], comb: ['comb+', 12],
};
export const SPAN_FREQUENCY_HZ = 10000, SPAN_RESONANCE_DB = 40, SPAN_BANDWIDTH_OCTAVES = 4;
const SPAN_LEVEL_DB = 48, SPAN_PITCH_SEMITONES = 48, SPAN_CUTOFF_OCTAVES = 8;
/** The span of sfz.amp.volume: the dB a volume opcode and its controllers add, summed and applied once (twin of SfzVoice.SpanVolumeDb). */
export const SPAN_VOLUME_DB = 144;
const MAX_EG_POINTS = 32;
const TARGETS = ['pitch', 'cutoff', 'cutoff2', 'resonance', 'resonance2', 'volume', 'pan', 'amplitude', 'eq1freq', 'eq1bw', 'eq1gain', 'eq2freq', 'eq2bw', 'eq2gain', 'eq3freq', 'eq3bw', 'eq3gain'];
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const awayFromZero = (x) => Math.sign(x) * Math.round(Math.abs(x));

// the number of an opcode, or null (double.TryParse with the invariant culture: a plain decimal or exponent number)
const numberOf = (opcodes, name) => {
  const text = opcodes.get(name);
  return text !== undefined && /^\s*[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?\s*$/.test(text) ? Number(text) : null;
};

/** The filter of a region on a voice filter, or null (twin of SfzFilter.SpecOf). */
export function sfzFilter(opcodes, warnings, which, M) {
  requireMath(M);
  warnings ??= [];
  which ??= 1;
  const two = which === 2 ? '2' : '', fil = which === 2 ? 'fil2_' : 'fil_';
  let cutoff = numberOf(opcodes, `cutoff${two}`);
  if (cutoff === null || cutoff <= 0) return null;
  const filType = (opcodes.get(`${fil}type`) ?? 'lpf_2p').toLowerCase(), shape = FILTER_TYPES[filType];
  if (!shape) { warnings.push(`${fil}type '${filType}' has no filter of the voice engine; no filter is applied.`); return null; }
  const resonanceDb = clamp(numberOf(opcodes, `resonance${two}`) ?? 0, 0, 40), resonance = peakResonance(resonanceDb, M);
  const keytrack = clamp(numberOf(opcodes, `${fil}keytrack`) ?? 0, 0, 1200), keycenter = numberOf(opcodes, `${fil}keycenter`) ?? 60, tracking = Math.min(keytrack, 100);
  cutoff *= M.exp2((60 - keycenter) * tracking / 1200);
  const veltrack = numberOf(opcodes, `${fil}veltrack`) ?? 0, depth = which === 1 ? numberOf(opcodes, 'fileg_depth') ?? 0 : 0;
  return {
    type: shape[0], model: 'clean', slope: shape[1], cutoff, resonance, drive: 0, gainDb: clamp(numberOf(opcodes, `${fil}gain`) ?? 0, -24, 24), keyTracking: tracking,
    velocity: clamp(veltrack / 48, 0, 100), envelopeAmount: clamp(depth / 48, -100, 100), vowel: 0,
  };
}

/** The resonance (percent) of a filter whose peak at the cutoff is db dB (twin of SfzFilter.PeakResonance). */
export const peakResonance = (db, M) => clamp((2 - requireMath(M).exp10(-clamp(db, 0, 40) / 20)) / 1.98 * 100, 0, 100);
/** The resonance (percent) of a band that is bw octaves wide (twin of SfzFilter.BandResonance). */
export function bandResonance(bw, M) {
  const octave = requireMath(M).exp2(clamp(bw, 0.001, 4));
  return clamp((2 - (octave - 1) / Math.sqrt(octave)) / 1.98 * 100, 0, 100);
}

/** The peak in dB (0 to 40) that gives a resonance of the percent: the inverse of peakResonance (twin of SfzFilter.ResonanceDb). */
export const resonanceDb = (resonance, M) => clamp(-8.685889638065035 * requireMath(M).log(Math.max(1e-9, 2 - 0.0198 * clamp(resonance, 0, 100))), 0, 40);
/** The width in octaves of the band that gives a resonance of the percent: the inverse of bandResonance (twin of SfzFilter.ResonanceBandwidth). */
// exact: the engine's 2 ln(t) / ln 2 (SfzFilter.ResonanceBandwidth); the legacy reading kept its own log2
export function resonanceBandwidth(resonance, M) {
  requireMath(M);
  const k = 2 - 0.0198 * clamp(resonance, 0, 100), t = (k + Math.sqrt(k * k + 4)) / 2;
  return clamp(M.exact ? 2 * M.log(t) * 1.4426950408889634 : 2 * M.log2(t), 0.001, 4);
}

/** The band eqN (N 1 to 3) on a peak or shelf filter, or null when its gain is 0 and nothing moves it (twin of SfzFilter.EqOf). */
export function sfzEq(opcodes, n, warnings, modulated, M) {
  requireMath(M);
  warnings ??= [];
  const p = `eq${n}_`, gainDb = clamp(numberOf(opcodes, `${p}gain`) ?? 0, -24, 24);
  if (gainDb === 0 && !modulated) return null;
  const kind = (opcodes.get(`${p}type`) ?? 'peak').toLowerCase(), type = { peak: 'peak', lshelf: 'lowshelf', hshelf: 'highshelf' }[kind];
  if (!type) { warnings.push(`${p}type '${kind}' is not peak, lshelf or hshelf; the band is left out.`); return null; }
  const freq = clamp(numberOf(opcodes, `${p}freq`) ?? [50, 500, 5000][n - 1], 20, 20000), bw = clamp(numberOf(opcodes, `${p}bw`) ?? 1, 0.001, 4);
  return { type, model: 'clean', slope: 12, cutoff: freq, resonance: bandResonance(bw, M), drive: 0, gainDb, keyTracking: 0, velocity: 0, envelopeAmount: 0, vowel: 0 };
}

/** The 128 levels (Q15) of amp_velcurve_N, or null (twin of SfzReader.BuildVelCurve). */
export function sfzVelCurve(opcodes) {
  const points = new Map();
  for (const [name, value] of opcodes) {
    const m = /^amp_velcurve_(\d+)$/.exec(name);
    if (m && Number(m[1]) <= 127 && numberOf(opcodes, name) !== null) points.set(Number(m[1]), clamp(Number(value), 0, 1));
  }
  if (!points.size) return null;
  const known = [...points].sort((a, b) => a[0] - b[0]), table = new Array(128);
  for (let v = 0; v < 128; v++) {
    const before = [...known].reverse().find((p) => p[0] <= v) ?? known[0], after = known.find((p) => p[0] >= v) ?? known[known.length - 1];
    const level = before[0] === after[0] ? before[1] : before[1] + (after[1] - before[1]) * (v - before[0]) / (after[0] - before[0]);
    table[v] = awayFromZero(level * 32768);
  }
  return table;
}

/** The voice of a region (twin of SfzVoice.Of): { voice, amp, velGain }, or null when the region writes none of the opcodes. */
export function sfzVoice(opcodes, warnings, curves, M) {
  requireMath(M);
  warnings ??= [];
  curves ??= null;
  // the controllers a name is moved by: name_onccN (or the older name_ccN, and nameccN for the depth of an LFO)
  const ccsOf = (name) => [...new Set([...numbered(opcodes, `${name}_oncc`, ''), ...numbered(opcodes, `${name}_cc`, ''), ...numbered(opcodes, `${name}cc`, '')])].sort((a, b) => a - b);
  const cc = (name, n) => numberOf(opcodes, `${name}_oncc${n}`) ?? numberOf(opcodes, `${name}_cc${n}`) ?? numberOf(opcodes, `${name}cc${n}`) ?? 0;
  const any = (prefix) => [...opcodes.keys()].some((k) => k.startsWith(prefix));
  const envelope = (prefix) => {
    if (!any(prefix)) return null;
    const ms = (name, fallback) => clamp(numberOf(opcodes, prefix + name) ?? fallback, 0, 100) * 1000;
    return {
      delay: ms('delay', 0), attack: ms('attack', 0), hold: ms('hold', 0), decay: ms('decay', 0), sustain: clamp(numberOf(opcodes, `${prefix}sustain`) ?? 100, 0, 100) / 100,
      release: Math.max(1, ms('release', 0.001)), attackCurve: 'linear', decayCurve: 'linear', releaseCurve: 'linear', tension: 0.5, retrigger: 'zero', velocityAmount: 0,
      velocityAttack: 0, keyScaling: 0, start: clamp(numberOf(opcodes, `${prefix}start`) ?? 0, 0, 100) / 100,
    };
  };
  const amp = envelope('ampeg_'), filterEnvelope = envelope('fileg_'), pitchEnvelope = envelope('pitcheg_'), filters = [], mods = [];
  // the filters of the voice, in this order: fil, fil2, then the bands eq1 to eq3 that have a gain
  const filterSpec = sfzFilter(opcodes, warnings, 1, M), filter2 = sfzFilter(opcodes, warnings, 2, M);
  if (filterSpec) filters.push({ spec: filterSpec, env: filterEnvelope ? 1 : 0 });
  const filA = filters.length;
  if (filter2) filters.push({ spec: filter2, env: 0 });
  const filB = filters.length - filA > 0 ? filters.length : 0;
  const eqAt = [0, 0, 0, 0];   // the filter (1-based) of each band that exists, else 0
  for (let band = 1; band <= 3; band++) {
    const moved = [...opcodes.keys()].some((k) => k.includes(`_eq${band}`) && (numberOf(opcodes, k) ?? 0) !== 0) || (numberOf(opcodes, `eq${band}_vel2gain`) ?? 0) !== 0
      || [...opcodes.keys()].some((k) => k.startsWith(`eq${band}`) && !k.startsWith(`eq${band}_`) && k.includes('cc') && (numberOf(opcodes, k) ?? 0) !== 0);
    const eq = sfzEq(opcodes, band, warnings, moved, M);
    if (eq) { filters.push({ spec: eq, env: 0 }); eqAt[band] = filters.length; }
  }
  const envelopes = new Array(8).fill(null), lfos = new Array(8).fill(null);
  // the controllers that move a time, a sustain or a level of an envelope (ampeg_attack_oncc5): read once when a note starts (twin of EnvMove)
  const envMoves = [];
  const movesOf = (slotNumber, prefix, field, unit) => {
    for (const n of ccsOf(prefix + field)) {
      const amount = cc(prefix + field, n) * unit;
      if (amount === 0) continue;
      const step = clamp(Math.trunc(numberOf(opcodes, `${prefix}${field}_stepcc${n}`) ?? 0), 0, 127);
      const table = curveOf(Math.trunc(numberOf(opcodes, `${prefix}${field}_curvecc${n}`) ?? 0), curves, warnings, `${prefix}${field}_curvecc${n}`);
      envMoves.push({ slot: slotNumber, field, cc: n, amount, table, stepCc: step, smoothMs: Math.max(0, numberOf(opcodes, `${prefix}${field}_smoothcc${n}`) ?? 0) });
    }
  };
  const adsrMoves = (slotNumber, prefix) => {
    for (const field of ENV_MOVE_FIELDS) movesOf(slotNumber, prefix, field, field === 'sustain' || field === 'start' ? 0.01 : 1000);
    // ampeg_vel2attack and the like: what the envelope gains at full velocity (seconds for a time, percent for the sustain)
    for (const field of ENV_MOVE_FIELDS.filter((f) => f !== 'start')) {
      const byVelocity = (numberOf(opcodes, `${prefix}vel2${field}`) ?? 0) * (field === 'sustain' ? 0.01 : 1000);
      if (byVelocity !== 0) envMoves.push({ slot: slotNumber, field, cc: VELOCITY_CONTROLLER, amount: byVelocity, table: null, stepCc: 0, smoothMs: 0 });
    }
  };
  if (amp) adsrMoves(0, 'ampeg_');
  if (filterEnvelope && filA > 0) {
    envelopes[0] = { adsr: filterEnvelope, multi: null, bipolar: false, invert: false };
    adsrMoves(1, 'fileg_');
  }
  const pitchDepth = numberOf(opcodes, 'pitcheg_depth') ?? 0;
  const pitchDepthCc = ccsOf('pitcheg_depth');
  if (pitchEnvelope && (pitchDepth !== 0 || pitchDepthCc.length > 0)) {
    envelopes[1] = { adsr: pitchEnvelope, multi: null, bipolar: false, invert: false };
    adsrMoves(2, 'pitcheg_');
    if (pitchDepth !== 0) mods.push(slot('env2', 'amp.pitch', clamp(pitchDepth / 100 / SPAN_PITCH_SEMITONES, -1, 1)));
    for (const n of pitchDepthCc) mods.push(slot('env2', 'amp.pitch', clamp(cc('pitcheg_depth', n) / 100 / SPAN_PITCH_SEMITONES, -1, 1), { via: `cc${n}` }));
  }
  if (filterEnvelope && filA > 0) {
    for (const n of ccsOf('fileg_depth')) mods.push(slot('env1', `filter${filA}.cutoff`, clamp(cc('fileg_depth', n) / 1200 / SPAN_CUTOFF_OCTAVES, -1, 1), { via: `cc${n}` }));
  }
  // eqN_vel2freq (Hz at full velocity) and eqN_vel2gain (dB at full velocity); the frequency follows in octaves
  for (let band = 1; band <= 3; band++) {
    if (!eqAt[band]) continue;
    const vel2gain = numberOf(opcodes, `eq${band}_vel2gain`) ?? 0, vel2freq = numberOf(opcodes, `eq${band}_vel2freq`) ?? 0;
    if (vel2gain !== 0) mods.push(slot('velocity', `filter${eqAt[band]}.gain`, clamp(vel2gain / 24, -1, 1)));
    if (vel2freq !== 0) mods.push(slot('velocity', `sfz.filter${eqAt[band]}.freq`, clamp(vel2freq / SPAN_FREQUENCY_HZ, -1, 1)));
  }
  // the targets of an LFO or an envelope of SFZ 2: pitch, cutoff, cutoff2, resonance, resonance2, volume, amplitude, pan and the bands eqNfreq, eqNbw, eqNgain
  const targets = (source, p, what, via = '', read = null, shape = null) => {
    const value = (t) => (read ? read(t) : numberOf(opcodes, p + t) ?? 0);
    const route = (destination, amount) => mods.push(slot(source, destination, clamp(amount, -1, 1), { via, smoothMs: shape?.smoothMs ?? 0, table: shape?.table ?? null, stepCc: shape?.stepCc ?? 0 }));
    for (const [filter, name] of [[filA, 'resonance'], [filB, 'resonance2']]) {
      if (value(name) === 0) continue;
      if (filter === 0) { warnings.push(`${p}${name} needs ${name === 'resonance' ? 'a filter (cutoff)' : 'a second filter (cutoff2)'}; that target of the ${what} is left out.`); continue; }
      route(`sfz.filter${filter}.resonance`, value(name) / SPAN_RESONANCE_DB);
    }
    if (value('amplitude') !== 0) route('sfz.amp.amplitude', value('amplitude') / 100);
    for (let band = 1; band <= 3; band++) {
      const freq = value(`eq${band}freq`), bw = value(`eq${band}bw`), gain = value(`eq${band}gain`);
      if (freq === 0 && bw === 0 && gain === 0) continue;
      if (!eqAt[band]) { warnings.push(`${p}eq${band}* needs the band eq${band}; that target of the ${what} is left out.`); continue; }
      if (freq !== 0) route(`sfz.filter${eqAt[band]}.freq`, freq / SPAN_FREQUENCY_HZ);
      if (bw !== 0) route(`sfz.filter${eqAt[band]}.bw`, bw / SPAN_BANDWIDTH_OCTAVES);
      if (gain !== 0) route(`filter${eqAt[band]}.gain`, gain / 24);
    }
    let cutoff = value('cutoff'), cutoff2 = value('cutoff2');
    if (cutoff !== 0 && filA === 0) { warnings.push(`${p}cutoff needs a filter (cutoff); that target of the ${what} is left out.`); cutoff = 0; }
    if (cutoff2 !== 0 && filB === 0) { warnings.push(`${p}cutoff2 needs a second filter (cutoff2); that target of the ${what} is left out.`); cutoff2 = 0; }
    if (value('pitch') !== 0) route('amp.pitch', value('pitch') / 100 / SPAN_PITCH_SEMITONES);
    if (cutoff !== 0) route(`filter${filA}.cutoff`, cutoff / 1200 / SPAN_CUTOFF_OCTAVES);
    if (cutoff2 !== 0) route(`filter${filB}.cutoff`, cutoff2 / 1200 / SPAN_CUTOFF_OCTAVES);
    if (value('volume') !== 0) route('sfz.amp.volume', value('volume') / SPAN_VOLUME_DB);
    if (value('pan') !== 0) route('amp.pan', value('pan') / 100);
  };
  const hasTarget = (p) => TARGETS.some((t) => (numberOf(opcodes, p + t) ?? 0) !== 0 || ccsOf(p + t).some((n) => cc(p + t, n) !== 0));
  // the controllers that move the depth of a target of an LFO or an envelope: the slot is scaled by the controller (via)
  const targetsByCc = (source, p, what) => {
    for (const n of [...new Set(TARGETS.flatMap((t) => ccsOf(p + t)))].sort((a, b) => a - b)) targets(source, p, what, `cc${n}`, (name) => cc(p + name, n));
  };
  const lfo = (n, prefix, destination, span, unit) => {
    const depth = numberOf(opcodes, `${prefix}depth`) ?? 0, freq = numberOf(opcodes, `${prefix}freq`) ?? 0, depthCc = ccsOf(`${prefix}depth`);
    if ((depth === 0 && depthCc.length === 0) || freq <= 0) return;
    if (destination === 'filter.cutoff' && filA === 0) { warnings.push(`${prefix}depth needs a filter (cutoff); the LFO is left out.`); return; }
    lfos[n - 1] = {
      shape: 'triangle', rateHz: freq, sync: '', width: 0.5, phase: 0, delayMs: Math.max(0, numberOf(opcodes, `${prefix}delay`) ?? 0) * 1000,
      fadeInMs: Math.max(0, numberOf(opcodes, `${prefix}fade`) ?? 0) * 1000, retrigger: 'note', output: 'bipolar', points: null, seed: 0,
    };
    const target = destination === 'filter.cutoff' ? `filter${filA}.cutoff` : destination;
    if (depth !== 0) mods.push(slot(`lfo${n}`, target, clamp(depth / unit / span, -1, 1)));
    for (const c of depthCc) mods.push(slot(`lfo${n}`, target, clamp(cc(`${prefix}depth`, c) / unit / span, -1, 1), { via: `cc${c}` }));
  };
  lfo(1, 'pitchlfo_', 'amp.pitch', SPAN_PITCH_SEMITONES, 100);
  lfo(2, 'amplfo_', 'amp.level', SPAN_LEVEL_DB, 1);
  lfo(3, 'fillfo_', 'filter.cutoff', SPAN_CUTOFF_OCTAVES, 1200);
  // the LFOs of SFZ 2 (lfoNN_*): the next free slots (4 to 8)
  const WAVES = [['triangle', 0.5], ['sine', 0.5], ['pulse', 0.75], ['square', 0.5], ['pulse', 0.25], ['pulse', 0.125], ['saw-up', 0.5], ['saw-down', 0.5]];
  let next = 4;
  for (const n of numbered(opcodes, 'lfo', '_freq')) {
    const p = `lfo${String(n).padStart(2, '0')}_`, freq = numberOf(opcodes, `${p}freq`) ?? 0;
    if (freq <= 0 || !hasTarget(p)) continue;
    if (next > 8) { warnings.push(`${p}freq: a region has at most 8 LFOs; the LFO is left out.`); continue; }
    const [shape, width] = WAVES[Math.trunc(numberOf(opcodes, `${p}wave`) ?? 0)] ?? WAVES[0];
    lfos[next - 1] = {
      shape, rateHz: freq, sync: '', width, phase: clamp(numberOf(opcodes, `${p}phase`) ?? 0, 0, 1), delayMs: Math.max(0, numberOf(opcodes, `${p}delay`) ?? 0) * 1000,
      fadeInMs: Math.max(0, numberOf(opcodes, `${p}fade`) ?? 0) * 1000, retrigger: 'note', output: 'bipolar', points: null, seed: 0,
    };
    targets(`lfo${next}`, p, 'LFO');
    targetsByCc(`lfo${next}`, p, 'LFO');
    next++;
  }
  // the envelopes of SFZ 2 (egNN_*): the next free slots (3 to 8); point M is egNN_timeM (seconds) and egNN_levelM (-1 to 1), egNN_sustain the held point
  let nextEnv = 3;
  const egs = [...new Set([...numbered(opcodes, 'eg', '_time0'), ...numbered(opcodes, 'eg', '_time1'), ...numbered(opcodes, 'eg', '_level1')])].sort((a, b) => a - b);
  for (const n of egs) {
    const p = `eg${String(n).padStart(2, '0')}_`;
    if (!hasTarget(p)) continue;
    if (nextEnv > 8) { warnings.push(`${p}time1: a region has at most 8 envelopes; the envelope is left out.`); continue; }
    let last = 0;
    for (let m = 0; m < MAX_EG_POINTS; m++) if (opcodes.has(`${p}time${m}`) || opcodes.has(`${p}level${m}`) || any(`${p}time${m}_`) || any(`${p}level${m}_`)) last = m;
    const levels = Array.from({ length: last + 1 }, (_, m) => clamp(numberOf(opcodes, `${p}level${m}`) ?? 0, -1, 1)), bipolar = levels.some((v) => v < 0);
    const points = levels.map((level, m) => ({ ms: clamp(numberOf(opcodes, `${p}time${m}`) ?? 0, 0, 100) * 1000, level: bipolar ? (level + 1) / 2 : level, curve: 'linear', tension: 0.5 }));
    const held = numberOf(opcodes, `${p}sustain`);
    const sustain = held !== null && held >= 0 && held <= last ? Math.trunc(held) : -1, start = numberOf(opcodes, `${p}loop`);
    let loop = start !== null && start >= 0 && start < last ? Math.trunc(start) : -1;
    if (loop >= 0 && sustain <= loop) { warnings.push(`${p}loop needs ${p}sustain after it; the loop is left out.`); loop = -1; }
    const times = numberOf(opcodes, `${p}loop_count`), loopCount = loop >= 0 && times !== null && times >= 1 ? Math.min(Math.trunc(times), 1000000) : 0;
    envelopes[nextEnv - 1] = { adsr: null, multi: { points, loopStart: loop, loopEnd: loop >= 0 ? sustain : -1, sustainPoint: sustain, loopCount }, bipolar, invert: false };
    for (let m = 0; m <= last; m++) { movesOf(nextEnv, p, `time${m}`, 1000); movesOf(nextEnv, p, `level${m}`, 1); }
    targets(`env${nextEnv}`, p, 'envelope');
    targetsByCc(`env${nextEnv}`, p, 'envelope');
    nextEnv++;
  }
  // a controller that moves a target of the region itself (cutoff_oncc74=1200): the amount is at controller 127, in the unit of the target
  for (const [opcode, target] of [...TARGETS.map((t) => [t, t]), ['tune', 'pitch'], ['gain', 'volume']]) {
    for (const n of ccsOf(opcode)) {
      const amount = cc(opcode, n);
      if (amount === 0) continue;
      const table = curveOf(Math.trunc(numberOf(opcodes, `${opcode}_curvecc${n}`) ?? 0), curves, warnings, `${opcode}_curvecc${n}`);
      const smoothMs = clamp(numberOf(opcodes, `${opcode}_smoothcc${n}`) ?? 0, 0, 10000), stepCc = clamp(Math.trunc(numberOf(opcodes, `${opcode}_stepcc${n}`) ?? 0), 0, 127);
      targets(`cc${n}`, '', `controller ${n}`, '', (name) => (name === target ? amount : 0), { smoothMs, stepCc, table });
    }
  }
  const ccDefaults = {};
  for (const n of numbered(opcodes, 'set_cc', '')) ccDefaults[n] = clamp((numberOf(opcodes, `set_cc${n}`) ?? 0) / 127, 0, 1);
  for (const n of numbered(opcodes, 'set_hdcc', '')) ccDefaults[n] = clamp(numberOf(opcodes, `set_hdcc${n}`) ?? 0, 0, 1);
  const velCurve = sfzVelCurve(opcodes);
  let velGain = null;
  if (velCurve || numberOf(opcodes, 'amp_veltrack') !== null) {
    const track = clamp((numberOf(opcodes, 'amp_veltrack') ?? 100) / 100, -1, 1);
    velGain = Array.from({ length: 128 }, (_, v) => {
      const curve = velCurve ? velCurve[v] / 32768 : v / 127;
      return awayFromZero(clamp(track >= 0 ? 1 - track + track * curve : -track * (1 - curve) + (1 + track), 0, 1) * 32768);
    });
  }
  const voice = filters.length || mods.length ? { filters, envelopes, lfos, mods, ccDefaults: Object.keys(ccDefaults).length ? ccDefaults : null,
    volumeBaseDb: mods.some((m) => m.destination === 'sfz.amp.volume') ? clamp(numberOf(opcodes, 'volume') ?? numberOf(opcodes, 'gain') ?? 0, -144, 6) : null } : null;
  return !voice && !amp && !velGain && !envMoves.length ? null
    : { voice, amp, velGain, envMoves: envMoves.length ? envMoves : null, ccDefaults: Object.keys(ccDefaults).length ? ccDefaults : null };
}

// the numbers N of the opcodes head + N + tail (lfo01_freq: 'lfo', '_freq'), ascending; a number that fits no int of the engine is no such opcode
const numbered = (opcodes, head, tail) => [...new Set([...opcodes.keys()].filter((k) => k.length > head.length + tail.length && k.startsWith(head) && k.endsWith(tail)
  && /^[0-9]+$/.test(k.slice(head.length, k.length - tail.length))).map((k) => Number(k.slice(head.length, k.length - tail.length))).filter((n) => n <= 2147483647))].sort((a, b) => a - b);

/** The number the velocity of the note has as a controller of an envelope move (the vel2 opcodes; twin of EnvMove.VelocityController). */
export const VELOCITY_CONTROLLER = 128;
const ENV_MOVE_FIELDS = ['delay', 'attack', 'hold', 'decay', 'sustain', 'release', 'start'];

const slot = (source, destination, amount, more = {}) => ({
  source, destination, amount, curve: 'linear', via: more.via ?? '', smoothMs: more.smoothMs ?? 0, table: more.table ?? null, stepCc: more.stepCc ?? 0,
});

/**
 * The curve of an SFZ curve index as 128 points: a <curve> block of the file, else one of the built-in curves 0 (the source as it is), 1 (bipolar),
 * 2 (inverted), 3 (inverted bipolar), 4 (squared), 5 (square root) (twin of SfzVoice.CurveOf).
 */
export function curveOf(index, curves, warnings, opcode) {
  if (curves?.has(index)) return curves.get(index);
  const make = { 1: (x) => 2 * x - 1, 2: (x) => 1 - x, 3: (x) => 1 - 2 * x, 4: (x) => x * x, 5: (x) => Math.sqrt(x), 6: (x) => Math.sqrt(1 - x) }[index];
  if (index === 0) return null;
  if (!make) { warnings.push(`${opcode}: the curve ${index} is not in the file and not built in; the controller is used as it is.`); return null; }
  return Array.from({ length: 128 }, (_, v) => make(v / 127));
}

/** Whether an opcode is one of the controller opcodes the voice reads (twin of SfzVoice.ReadsController). */
export function readsController(opcode) {
  if (opcode.startsWith('set_cc') || opcode.startsWith('set_hdcc')) return true;
  for (const marker of ['_oncc', '_curvecc', '_smoothcc', '_stepcc', '_cc', 'cc']) {
    const at = opcode.lastIndexOf(marker);
    if (at > 0 && at + marker.length < opcode.length && /^[0-9]+$/.test(opcode.slice(at + marker.length))) return true;
  }
  return false;
}

// what a controller adds to the value of an envelope, at a controller value 0..1 (twin of EnvMove.Offset)
const moveOffset = (move, value) => shaped({ table: move.table, stepCc: move.stepCc, curve: 'linear' }, value) * move.amount;

function adsrMoved(spec, slotNumber, moves, cc) {
  const moved = (field, current) => {
    let sum = current;
    for (const m of moves) if (m.slot === slotNumber && m.field === field) sum += moveOffset(m, cc(m.cc, m.smoothMs ?? 0));
    return field === 'sustain' || field === 'start' ? clamp(sum, 0, 1) : clamp(sum, field === 'release' ? 1 : 0, 100000);
  };
  return { ...spec, delay: moved('delay', spec.delay), attack: moved('attack', spec.attack), hold: moved('hold', spec.hold), decay: moved('decay', spec.decay),
    sustain: moved('sustain', spec.sustain), release: moved('release', spec.release), start: moved('start', spec.start) };
}

/** The amplifier envelope of a note: the one of the region moved by the controllers at the start of the note (twin of EnvMove.Adjust). cc(n) is 0..1. */
export const adjustAmp = (spec, moves, cc) => adsrMoved(spec, 0, moves, cc);

/** The voice of a note: its envelopes moved by the controllers at the start of the note (twin of EnvMove.Adjust). */
export function adjustVoice(spec, moves, cc) {
  if (!moves.some((m) => m.slot >= 1)) return spec;
  const envelopes = spec.envelopes.map((def, k) => {
    if (!def || !moves.some((m) => m.slot === k + 1)) return def;
    if (def.adsr) return { ...def, adsr: adsrMoved(def.adsr, k + 1, moves, cc) };
    const points = def.multi.points.map((p, i) => {
      let ms = p.ms, level = p.level;
      for (const m of moves) {
        if (m.slot !== k + 1) continue;
        if (m.field === `time${i}`) ms += moveOffset(m, cc(m.cc, m.smoothMs ?? 0));
        else if (m.field === `level${i}`) level += moveOffset(m, cc(m.cc, m.smoothMs ?? 0)) * (def.bipolar ? 0.5 : 1);
      }
      return { ...p, ms: clamp(ms, 0, 100000), level: clamp(level, 0, 1) };
    });
    return { ...def, multi: { ...def.multi, points } };
  });
  return { ...spec, envelopes };
}
