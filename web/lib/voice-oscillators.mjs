// The oscillators of the voice engine (plan instrument-depth ID02): the JavaScript twin of Ample.Audio.Voice.Oscillators. Shared corpus:
// spec-tests/voice-oscillators/cases.json (samples within 1e-9). @ample:voice-oscillators
import { StableRng } from './stable-rng.mjs';
import { ringGain } from './clientside-ringmod.mjs';
import { requireMath } from './sample-math.mjs';

// M, the last argument of every function here that makes a sample, a table or a frequency: the block's maths (sample-math.mjs, #2515), required (#2707);
// a table made with it is kept per maths

export const TABLE_SIZE = 2048;
export const WAVES = ['sine', 'triangle', 'saw', 'saw-down', 'square', 'pulse', 'white', 'pink', 'brown', 'wavetable', 'sample'];
export const DEFAULT_OSCILLATOR = {
  wave: 'saw', pulseWidth: 50, octave: 0, semitones: 0, cents: 0, keyTracking: 100, fixedHz: 0, ratio: 1, levelDb: 0, pan: 0, invert: false, phase: 0,
  phaseMode: 'reset', syncTo: -1, ringWith: -1, ringMix: 100, amWith: -1, amDepth: 100, quality: 'normal', table: 'basic', tablePosition: 0, rootNote: 60, unison: null,
  rightPhase: 0, rightDetune: 0, rightRandom: 0, amMode: 'unipolar', mute: false, centred: false,
};
export const DEFAULT_UNISON = { voices: 1, detune: 0, curve: 'linear', spread: 0, blend: 100, pitchSpread: 0, phase: 'random' };
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const MASK = (1n << 64n) - 1n;
export const unit = (rng) => Number(rng.next() >> 11n) / 2 ** 53;

export const LEVELS = 11;

/** A radix-2 FFT in place on re and im (Float64Array); the inverse is scaled by 1/n (twin of Ample.Audio.Voice.Fft). */
export function fft(re, im, inverse, M) {
  requireMath(M);
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) { [re[i], re[j]] = [re[j], re[i]]; [im[i], im[j]] = [im[j], im[i]]; }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const half = len / 2;
    for (let k = 0; k < half; k++) {
      const angle = 2 * Math.PI * k / len * (inverse ? 1 : -1), s = M.sin(angle), c = M.cos(angle);
      for (let i = 0; i < n; i += len) {
        const p = i + k, q = p + half, tr = re[q] * c - im[q] * s, ti = re[q] * s + im[q] * c;
        re[q] = re[p] - tr; im[q] = im[p] - ti; re[p] += tr; im[p] += ti;
      }
    }
  }
  if (inverse) for (let i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
}

/** A band-limited wavetable from the harmonics of its frames [{ sine, cosine }] (twin of Wavetable.FromHarmonics): { frames, level(l, f) }. */
export function wavetableFromHarmonics(spectra, M) {
  const n = TABLE_SIZE, levels = Array.from({ length: LEVELS }, () => []);
  spectra.forEach(({ sine, cosine }, frame) => {
    let peak = 0;
    for (let l = LEVELS - 1; l >= 0; l--) {
      const cap = Math.min(1 << l, n / 2 - 1), re = new Float64Array(n), im = new Float64Array(n);
      for (let h = 1; h <= cap && h < sine.length; h++) { re[h] = cosine[h] * n / 2; im[h] = -sine[h] * n / 2; re[n - h] = re[h]; im[n - h] = -im[h]; }
      fft(re, im, true, M);
      if (l === LEVELS - 1) for (let i = 0; i < n; i++) peak = Math.max(peak, Math.abs(re[i]));
      const scale = peak > 0 ? 1 / peak : 1;
      for (let i = 0; i < n; i++) re[i] *= scale;
      levels[l][frame] = re;
    }
  });
  return { frames: spectra.length, frame: (l, f) => levels[clamp(l, 0, LEVELS - 1)][f] };
}

/** A wavetable from the samples of a project WAV (twin of Wavetable.FromSamples): frames of 2048 samples, or one cycle of another length. */
export function wavetableFromSamples(samples, M) {
  const n = TABLE_SIZE, frames = [];
  if (samples.length >= n && samples.length % n === 0) for (let at = 0; at < samples.length && frames.length < 256; at += n) frames.push(Float64Array.from(samples.slice(at, at + n)));
  else {
    const len = Math.max(1, samples.length), frame = new Float64Array(n);
    for (let i = 0; i < n; i++) {
      const at = i * len / n, k = Math.trunc(at), x = samples.length ? samples[k % len] : 0, y = samples.length ? samples[(k + 1) % len] : 0;
      frame[i] = x + (y - x) * (at - k);
    }
    frames.push(frame);
  }
  return wavetableFromHarmonics(frames.map((frame) => {
    const re = Float64Array.from(frame), im = new Float64Array(n);
    fft(re, im, false, M);
    const sine = new Float64Array(n / 2), cosine = new Float64Array(n / 2);
    for (let h = 1; h < n / 2; h++) { cosine[h] = re[h] * 2 / n; sine[h] = -im[h] * 2 / n; }
    return { sine, cosine };
  }), M);
}

const builtIns = new Map();
/** A built-in table of AMPLE: basic (sine, triangle, saw, square) or pwm (twin of Wavetable.Named). */
export function namedWavetable(name, M) {
  requireMath(M);
  const key = `${name} ${M.exact ? 'exact' : 'platform'}`;
  if (builtIns.has(key)) return builtIns.get(key);
  const n = TABLE_SIZE / 2;
  const of = (amplitude) => { const sine = new Float64Array(n), cosine = new Float64Array(n); for (let h = 1; h < n; h++) sine[h] = amplitude(h); return { sine, cosine }; };
  const spectra = name === 'pwm'
    ? Array.from({ length: 8 }, (_, k) => {
      const width = 0.5 - k * 0.45 / 7, sine = new Float64Array(n), cosine = new Float64Array(n);
      for (let h = 1; h < n; h++) { const angle = 2 * Math.PI * h * width; sine[h] = 2 / (h * Math.PI) * (1 - M.cos(angle)); cosine[h] = 2 / (h * Math.PI) * M.sin(angle); }
      return { sine, cosine };
    })
    : [
      of((h) => (h === 1 ? 1 : 0)),
      of((h) => (h % 2 === 1 ? ((Math.trunc((h - 1) / 2) % 2 === 0) ? 1 : -1) * 8 / (Math.PI * Math.PI * h * h) : 0)),
      of((h) => 2 / (Math.PI * h)),
      of((h) => (h % 2 === 1 ? 4 / (Math.PI * h) : 0)),
    ];
  const table = wavetableFromHarmonics(spectra, M);
  builtIns.set(key, table);
  return table;
}

/** The level for a frequency (twin of Wavetable.LevelFor): the most harmonics below half the sample rate. */
export function levelFor(hz, rate) {
  const harmonics = rate / 2 / Math.max(hz, 1e-9);
  let level = 0;
  while (level + 1 < LEVELS && (1 << (level + 1)) <= harmonics) level++;
  return level;
}

/** The offsets of the unison voices, -1..1 (twin of Oscillators.UnisonOffsets). */
export function unisonOffsets(voices, curve) {
  voices = clamp(voices, 1, 64);
  if (voices === 1) return [0];
  const supersaw = [-1, -0.6667, -0.3333, 0, 0.3200, 0.6400, 1];
  const interpolate = (where) => { const at = where * (supersaw.length - 1), i = Math.min(Math.floor(at), supersaw.length - 2); return supersaw[i] + (supersaw[i + 1] - supersaw[i]) * (at - i); };
  return Array.from({ length: voices }, (_, v) => {
    const t = 2 * v / (voices - 1) - 1;
    return curve === 'exponential' ? Math.sign(t) * t * t : curve === 'supersaw' ? interpolate((t + 1) / 2) : t;
  });
}

const polyBlep = (t, dt) => {
  if (dt <= 0) return 0;
  if (t < dt) { t /= dt; return t + t - t * t - 1; }
  if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
  return 0;
};
// the polyBLAMP residual at a corner (twin of Oscillators.PolyBlamp); the triangle uses it at both corners, scaled by its slope (4 per cycle)
const polyBlamp = (t, dt) => {
  if (dt <= 0) return 0;
  if (t < dt) { t = t / dt - 1; return -t * t * t / 3; }
  if (t > 1 - dt) { t = (t - 1) / dt + 1; return t * t * t / 3; }
  return 0;
};

// the decimation filter of the high quality (twin of Oscillators.Decimation): a Blackman-windowed sinc of 127 taps cut at 90 % of half the output rate,
// with a delay of 15 frames that the render makes up by running 15 frames further
export const DECIMATION_PAD = 15;
const decimations = new Map();
/** The taps of the decimation filter in a maths (made once per maths). */
export function decimation(M) {
  requireMath(M);
  if (decimations.has(M)) return decimations.get(M);
  const middle = 4 * DECIMATION_PAD + 3, length = 2 * middle + 1, cut = 0.9 * 0.5 / 4, h = new Float64Array(length);
  let sum = 0;
  for (let n = 0; n < length; n++) {
    const x = n - middle, sinc = x === 0 ? 2 * cut : M.sin(2 * Math.PI * cut * x) / (Math.PI * x), t = 2 * Math.PI * n / (length - 1);
    h[n] = sinc * (0.42 - 0.5 * M.cos(t) + 0.08 * M.cos(2 * t));
    sum += h[n];
  }
  const taps = h.map((v) => v / sum);
  decimations.set(M, taps);
  return taps;
}
const read = (frame, phase) => { const at = phase * frame.length, i = Math.floor(at) % frame.length, frac = at - Math.floor(at); return frame[i] + (frame[(i + 1) % frame.length] - frame[i]) * frac; };

/** The average of a pulse over a cycle (Oscillators.PulseOffset). */
export const pulseOffset = (width) => (2 * clamp(width, 1, 99) / 100) - 1;

export function wave(o, phase, dt, table, bandLimit, pulseWidth, tablePosition, M) {
  switch (o.wave) {
    case 'sine': return M.sin(2 * Math.PI * phase);
    case 'triangle': {
      const v = phase < 0.5 ? 4 * phase - 1 : 3 - 4 * phase, half = phase + 0.5;
      return bandLimit ? v + 4 * dt * (polyBlamp(phase, dt) - polyBlamp(half - Math.floor(half), dt)) : v;
    }
    case 'saw': return 2 * phase - 1 - (bandLimit ? polyBlep(phase, dt) : 0);
    case 'saw-down': return 1 - 2 * phase + (bandLimit ? polyBlep(phase, dt) : 0);
    case 'square': case 'pulse': {
      const w = o.wave === 'square' ? 0.5 : clamp(pulseWidth, 1, 99) / 100;
      let v = phase < w ? 1 : -1;
      if (bandLimit) { v += polyBlep(phase, dt); const shifted = phase - w; v -= polyBlep(shifted - Math.floor(shifted), dt); }
      return v;
    }
    case 'wavetable': {
      if (!table?.frames) return 0;
      const level = bandLimit ? levelFor(dt, 1) : LEVELS - 1;   // the most harmonics below half the (oversampled) rate
      const at = clamp(tablePosition, 0, 1) * (table.frames - 1), f = Math.min(Math.floor(at), table.frames - 1), a = read(table.frame(level, f), phase);
      return f + 1 < table.frames ? a + (read(table.frame(level, f + 1), phase) - a) * (at - f) : a;
    }
    default: return 0;
  }
}

/** How many points the quality nectar averages per sample for a frequency, as the nectar oscillator: max(1, floor(f * 1024 / 44100)) (twin of Oscillators.NectarPoints). */
export const nectarPoints = (hz) => Math.max(1, Math.floor(hz * 1024 / 44100));

// the plain saw, square and triangle (nectar's triangle starts at 0 going up); end: the point lies exactly on the end of a cycle, which takes the end value
const nectarPlain = (type, p, end) => {
  if (end) return nectarPlain(type, 1, false);
  if (type === 'saw') return 2 * p - 1;
  if (type === 'square') return p < 0.5 ? 1 : -1;
  return p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4;
};

/** One sample of the saw, square or triangle of the quality nectar: the average of the plain wave at points even places within the sample (twin of Oscillators.NectarShape). */
export function nectarShape(type, phase, dt, points, first = false) {
  let sum = 0;
  for (let j = 0; j < points; j++) {
    const q = phase + j * dt / points, p = q - Math.floor(q);
    sum += nectarPlain(type, p, p === 0 && !(first && j === 0));
  }
  return sum / points;
}

/** The frequency of an oscillator for a pitch and a unison offset in semitones (twin of Oscillators.Frequency). */
export function frequency(o, pitch, offset, M) {
  requireMath(M);
  o = { ...DEFAULT_OSCILLATOR, ...o };
  return frequencyOf(o, o.semitones, o.cents, pitch, offset ?? 0, M);
}

// frequency of an oscillator merged with the defaults, with its semitones and cents given (a lane of the matrix moves them)
function frequencyOf(o, semitones, cents, pitch, offset, M) {
  if (o.fixedHz > 0) return o.fixedHz * o.ratio * M.exp2(offset / 12);
  const tracked = 60 + (pitch - 60) * clamp(o.keyTracking, 0, 100) / 100;
  const semis = tracked + 12 * o.octave + semitones + cents / 100 + offset;
  return 440 * M.exp2((semis - 69) / 12) * o.ratio;
}

/**
 * Renders the oscillators of one note (twin of Oscillators.Render): { left, right }. seed is a BigInt. lanes (the modulation matrix, twin of OscillatorLanes)
 * groups (optional) says per oscillator 0 or 1: group 1 goes to left2/right2 (the second filter of a split routing).
 * Lanes hold per option an array by oscillator of Float64Array values per frame or null:
 * pitch, fine, levelDb, pan, width, position, phase, ring, am, detune, spread, blend, pitchSpread.
 */
/** How many frames of a recording ({ frames, rate }) one frame at the given rate moves on: exactly 1 at the same rate or without a rate (twin of SampleRecording.Speed, #1839). */
export const sampleSpeed = (file, rate) => (!file || !(file.rate > 0) || file.rate === rate ? 1 : file.rate / rate);

export function renderOscillators(oscillators, pitch, frames, rate, seed, startFrame, tables, samples, lanes, groups, M) {
  requireMath(M);
  const DECIMATION = decimation(M);
  const left = new Float64Array(frames), right = new Float64Array(frames), mono = [], wraps = [];
  const left2 = groups ? new Float64Array(frames) : null, right2 = groups ? new Float64Array(frames) : null;
  oscillators.forEach((spec, i) => {
    const o = { ...DEFAULT_OSCILLATOR, ...spec }, u = { ...DEFAULT_UNISON, ...(o.unison || {}) };
    if (o.syncTo >= i || o.ringWith >= i || o.amWith >= i) throw new Error(`Oscillator ${i + 1} can only use an earlier oscillator for sync, ring or AM.`);
    const offsets = unisonOffsets(u.voices, u.curve), voices = offsets.length, factor = o.quality === 'high' ? 4 : 1, bandLimit = o.quality !== 'draft';
    const table = o.wave === 'wavetable' ? (tables?.[o.table] ?? namedWavetable(o.table, M)) : null;
    const l = new Float64Array(frames), r = new Float64Array(frames), centre = new Float64Array(frames), wrap = new Uint8Array(frames), norm = 1 / Math.sqrt(voices);
    const lane = (name) => lanes?.[name]?.[i] ?? null;
    const laneSemis = lane('pitch'), laneCents = lane('fine'), laneDetune = lane('detune'), lanePitchSpread = lane('pitchSpread'), lanePan = lane('pan');
    const laneSpread = lane('spread'), laneBlend = lane('blend'), laneWidth = lane('width'), lanePosition = lane('position'), lanePhase = lane('phase');
    const placeMoves = !!(lanePan || laneSpread);
    for (let v = 0; v < voices; v++) {
      const x = offsets[v], offset = x * u.detune / 100 + x * u.pitchSpread * 12;
      const place = clamp(o.pan / 100 + x * u.spread / 100, -1, 1), side = v === Math.trunc(voices / 2) || voices === 1 ? 1 : clamp(u.blend, 0, 100) / 100;
      const gl = M.cos((place + 1) * Math.PI / 4) * Math.sqrt(2), gr = M.sin((place + 1) * Math.PI / 4) * Math.sqrt(2);
      const rng = new StableRng(BigInt.asUintN(64, BigInt(seed) ^ ((BigInt(i + 1) * 0x9E3779B97F4A7C15n) & MASK) ^ ((BigInt(v + 1) * 0xC2B2AE3D27D4EB4Fn) & MASK)));
      let phase = o.phase / 360;
      if (o.phaseMode === 'random' || (voices > 1 && u.phase === 'random' && v !== Math.trunc(voices / 2))) phase = unit(rng);
      if (o.phaseMode === 'free') phase += (startFrame ?? 0) * frequency(o, pitch(0), offset, M) / rate;
      phase -= Math.floor(phase);
      // the right channel's own phase (right-phase, right-random) and pitch (right-detune): a second phase that runs beside the first
      const split = o.rightPhase !== 0 || o.rightDetune !== 0 || o.rightRandom > 0;
      let phaseR = phase + o.rightPhase / 360;
      if (o.rightRandom > 0) {
        const rightRng = new StableRng(BigInt.asUintN(64, BigInt(seed) ^ ((BigInt(i + 1) * 0xD6E8FEB86659FD93n) & MASK) ^ ((BigInt(v + 1) * 0xA0761D6478BD642Fn) & MASK)));
        phaseR += unit(rightRng) * clamp(o.rightRandom, 0, 100) / 100;
      }
      phaseR -= Math.floor(phaseR);
      const rightRatio = o.rightDetune === 0 ? 1 : M.exp2(o.rightDetune / 1200), nectar = o.quality === 'nectar' && (o.wave === 'saw' || o.wave === 'square' || o.wave === 'triangle');
      let p0 = 0, p1 = 0, p2 = 0, p3 = 0, p4 = 0, p5 = 0, p6 = 0, brown = 0, samplePos = 0;
      const pad = factor > 1 ? DECIMATION_PAD : 0, history = factor > 1 ? new Float64Array(DECIMATION.length) : null;
      const historyR = split && factor > 1 ? new Float64Array(DECIMATION.length) : null;
      let head = 0, lastPitch = NaN, lastOffset = NaN, lastHz = 0;
      const white = o.wave === 'white', pink = o.wave === 'pink', brownNoise = o.wave === 'brown', sampled = o.wave === 'sample', synced = o.syncTo >= 0;
      const copiesLeft = split && (white || pink || brownNoise || sampled), centreVoice = v === Math.trunc(voices / 2);
      for (let f = 0; f < frames + pad; f++) {
        const at0 = Math.min(f, frames - 1);
        const frameOffset = !laneDetune && !lanePitchSpread ? offset : x * (laneDetune?.[at0] ?? u.detune) / 100 + x * (lanePitchSpread?.[at0] ?? u.pitchSpread) * 12;
        const pNow = pitch(at0);
        // the frequency is worked out again only when the pitch, the unison offset or a lane can have changed it
        if (laneSemis || laneCents || pNow !== lastPitch || frameOffset !== lastOffset) {
          lastPitch = pNow;
          lastOffset = frameOffset;
          lastHz = frequencyOf(o, laneSemis?.[at0] ?? o.semitones, laneCents?.[at0] ?? o.cents, pNow, frameOffset, M);
        }
        const hz = lastHz;
        const dt = hz / rate / factor;
        const widthNow = laneWidth?.[at0] ?? o.pulseWidth, positionNow = lanePosition?.[at0] ?? o.tablePosition, phaseShift = lanePhase ? (lanePhase[at0] - o.phase) / 360 : 0;
        let sum = 0, sumR = 0;
        const points = nectar ? nectarPoints(hz) : 1;
        for (let k = 0; k < factor; k++) {
          if (synced && f < frames && wraps[o.syncTo][f] && k === 0) { phase = 0; phaseR = o.rightPhase / 360; }
          let s, sR = 0;
          if (white) s = 2 * unit(rng) - 1;
          else if (pink) {
            const w = 2 * unit(rng) - 1;
            p0 = 0.99886 * p0 + w * 0.0555179; p1 = 0.99332 * p1 + w * 0.0750759; p2 = 0.96900 * p2 + w * 0.1538520;
            p3 = 0.86650 * p3 + w * 0.3104856; p4 = 0.55000 * p4 + w * 0.5329522; p5 = -0.7616 * p5 - w * 0.0168980;
            s = (p0 + p1 + p2 + p3 + p4 + p5 + p6 + w * 0.5362) * 0.11;
            p6 = w * 0.115926;
          } else if (brownNoise) { brown = 0.98 * brown + (2 * unit(rng) - 1) * 0.1; s = brown * 3.5; }
          else if (sampled) {
            const file = samples?.[i] ?? null, data = file?.frames ?? null, at = Math.floor(samplePos);
            s = !data || at + 1 >= data.length ? 0 : data[at] + (data[at + 1] - data[at]) * (samplePos - at);
            samplePos += hz / (440 * M.exp2((o.rootNote - 69) / 12) * factor) * sampleSpeed(file, rate);
          } else {
            const shifted = phase + phaseShift;
            const here = phaseShift === 0 ? phase : shifted - Math.floor(shifted);
            s = nectar ? nectarShape(o.wave, here, dt, points, f === 0 && o.phase === 0) : wave(o, here, dt, table, bandLimit, widthNow, positionNow, M);
            if (split) {
              const shiftedR = phaseR + phaseShift, hereR = shiftedR - Math.floor(shiftedR), dtR = dt * rightRatio;
              sR = nectar ? nectarShape(o.wave, hereR, dtR, points, f === 0 && o.rightPhase === 0 && o.phase === 0) : wave(o, hereR, dtR, table, bandLimit, widthNow, positionNow, M);
            }
          }
          if (copiesLeft) sR = s;
          if (historyR) historyR[head] = sR; else sumR += sR;
          if (history) { history[head] = s; head = (head + 1) % DECIMATION.length; } else sum += s;
          if (split) { phaseR += dt * rightRatio; if (phaseR >= 1) phaseR -= Math.floor(phaseR); }
          phase += dt;
          if (phase >= 1) { phase -= Math.floor(phase); if (centreVoice && f < frames) wrap[f] = 1; }
        }
        const outAt = f - pad;
        if (outAt < 0) continue;
        let value = sum, valueR = sumR;
        if (history) { value = 0; for (let j = 0; j < DECIMATION.length; j++) value += DECIMATION[j] * history[(head + j) % DECIMATION.length]; }
        if (historyR) { valueR = 0; for (let j = 0; j < DECIMATION.length; j++) valueR += DECIMATION[j] * historyR[(head + j) % DECIMATION.length]; }
        if (!split) valueR = value;
        const sideNow = laneBlend && !(v === Math.trunc(voices / 2) || voices === 1) ? clamp(laneBlend[outAt], 0, 100) / 100 : side;
        let gainL = gl, gainR = gr;
        if (placeMoves) {
          const placeNow = clamp((lanePan?.[outAt] ?? o.pan) / 100 + x * (laneSpread?.[outAt] ?? u.spread) / 100, -1, 1);
          gainL = M.cos((placeNow + 1) * Math.PI / 4) * Math.sqrt(2);
          gainR = M.sin((placeNow + 1) * Math.PI / 4) * Math.sqrt(2);
        }
        if (centreVoice) centre[outAt] += value;
        if (o.centred && o.wave === 'pulse') { const average = pulseOffset(laneWidth?.[outAt] ?? o.pulseWidth); value -= average; valueR -= average; }
        l[outAt] += value * norm * sideNow * gainL;
        r[outAt] += valueR * norm * sideNow * gainR;
      }
    }
    const level = M.exp10(o.levelDb / 20) * (o.invert ? -1 : 1);
    const laneLevel = lane('levelDb'), laneRing = lane('ring'), laneAm = lane('am');
    for (let f = 0; f < frames; f++) {
      let gain = laneLevel ? M.exp10(laneLevel[f] / 20) * (o.invert ? -1 : 1) : level;
      if (o.ringWith >= 0) gain *= ringGain(mono[o.ringWith][f], clamp(laneRing?.[f] ?? o.ringMix, 0, 100) / 100);
      if (o.amWith >= 0 && o.amMode === 'bipolar') gain *= 1 + clamp(laneAm?.[f] ?? o.amDepth, 0, 100) / 100 * mono[o.amWith][f] * (oscillators[o.amWith].invert ? -1 : 1);
      else if (o.amWith >= 0) gain *= ringGain((mono[o.amWith][f] + 1) / 2, clamp(laneAm?.[f] ?? o.amDepth, 0, 100) / 100);
      if (o.mute) continue;
      if (groups?.[i] === 1) { left2[f] += l[f] * gain; right2[f] += r[f] * gain; } else { left[f] += l[f] * gain; right[f] += r[f] * gain; }
    }
    mono[i] = centre;
    wraps[i] = wrap;
  });
  return { left, right, left2, right2 };
}
