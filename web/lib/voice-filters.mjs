// The filters of the voice engine (plan instrument-depth ID03): the JavaScript twin of Ample.Audio.Voice.Filters. Shared corpus: spec-tests/voice-filters/cases.json
// (samples within 1e-9). @ample:voice-filters

import { PLATFORM, requireMath } from './sample-math.mjs';

// the maths of a filter (#2515): the block's (spec.maths, from the patch reader, sampleMath of the block); a spec made without one (the filter block,
// a drum voice of a kit without a math word) keeps the platform's, as the preview played it before
const mathsOf = (spec) => requireMath(spec.maths ?? PLATFORM);

const NECTAR_MOMENTUM = [[0, 0], [64, 0.633088], [128, 0.866043], [168, 0.929061], [200, 0.957625], [256, 0.983304]];

/** The momentum m of the nectar Fast LP for a resonance 0..1 (of 256): the measured table, ln(1 - m) linear between its points (twin of Filters.NectarFastMomentum). */
export function nectarFastMomentum(res, M) {
  requireMath(M);
  const r = Math.min(1, Math.max(0, res)) * 256;
  if (r <= 0) return 0;
  let i = 0;
  while (i < NECTAR_MOMENTUM.length - 2 && NECTAR_MOMENTUM[i + 1][0] < r) i++;
  const [r0, m0] = NECTAR_MOMENTUM[i], [r1, m1] = NECTAR_MOMENTUM[i + 1], t = (r - r0) / (r1 - r0);
  return 1 - M.exp(M.log(1 - m0) + (M.log(1 - m1) - M.log(1 - m0)) * t);
}

export const TYPES = ['lowpass', 'highpass', 'bandpass', 'notch', 'peak', 'allpass', 'lowshelf', 'highshelf', 'comb+', 'comb-', 'formant'];
/** The rate nectar's Fast LP was measured at (twin of Filters.NectarFastReferenceRate). */
export const NECTAR_FAST_REFERENCE_RATE = 44100;

/**
 * The coefficients of nectar's Fast LP, y = g x + a1 y1 + a2 y2 (twin of Filters.NectarFastCoefficients): at 44100 Hz g, 1 - g + m and -m as measured; at another rate the
 * two poles of that filter are moved to the same place in time (raised to the power 44100 / rate) and g keeps the gain at DC 1, so the preview has the response of the full build.
 */
// M: the block's maths (#2515): sampleMath(true) for math exact, sampleMath(false) for the platform's; required (#2707)
export function nectarFastCoefficients(fc, res, rate, M) {
  requireMath(M);
  const g0 = 1 - M.exp(-2 * Math.PI * fc / NECTAR_FAST_REFERENCE_RATE), m = nectarFastMomentum(res, M), a1 = 1 - g0 + m;
  if (rate === NECTAR_FAST_REFERENCE_RATE) return { g: g0, a1, a2: -m };
  const k = NECTAR_FAST_REFERENCE_RATE / rate, disc = a1 * a1 - 4 * m;
  let sum, product;
  if (disc < 0) {
    const rk = M.exp(0.5 * k * M.log(m)), theta = M.atan2(Math.sqrt(-disc) / 2, a1 / 2);
    sum = 2 * rk * M.cos(k * theta);
    product = rk * rk;
  } else {
    const root = Math.sqrt(disc), p1 = (a1 + root) / 2, p2 = (a1 - root) / 2;
    const q1 = p1 > 0 ? M.exp(k * M.log(p1)) : 0, q2 = p2 > 0 ? M.exp(k * M.log(p2)) : 0;
    sum = q1 + q2;
    product = q1 * q2;
  }
  return { g: 1 - sum + product, a1: sum, a2: -product };
}

export const MODELS = ['clean', 'ladder', 'diode', 'nectar-svf', 'nectar-fast'];
export const SLOPES = [6, 12, 18, 24, 36, 48];
export const DEFAULT_FILTER = {
  type: 'lowpass', model: 'clean', slope: 12, cutoff: 1000, resonance: 0, drive: 0, gainDb: 0, keyTracking: 0, velocity: 0, envelopeAmount: 0, vowel: 0,
  envelopeLaw: 'octaves',
};
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const VOWEL_FORMANTS = [[800, 1150, 2900], [350, 2000, 2800], [270, 2140, 2950], [450, 800, 2830], [325, 700, 2530]];
const VOWEL_GAINS = [[1, 0.5, 0.025], [1, 0.1, 0.18], [1, 0.25, 0.05], [1, 0.28, 0.08], [1, 0.25, 0.04]];

/** Whether a model has a type (twin of Filters.Takes). */
export const takes = (model, type) => (model === 'clean' ? TYPES.includes(type)
  : model === 'ladder' ? ['lowpass', 'highpass', 'bandpass'].includes(type) : model === 'diode' ? ['lowpass', 'bandpass'].includes(type)
  : model === 'nectar-svf' || model === 'nectar-fast' ? type === 'lowpass' : false);

/** nectar's channel filter knob (0..256) for a cutoff: f = 2 sin(pi fc / rate), c = 256 ln(25 f + 1) / ln 26 (twin of Filters.HzToNectarKnob). */
export const hzToNectarKnob = (hz, rate, M) => 256 * requireMath(M).log(25 * (2 * M.sin(Math.PI * hz / rate)) + 1) / M.log(26);

/** The cutoff for nectar's channel filter knob (0..256): f = (26^(c/256) - 1) / 25, fc = rate / pi x asin(f / 2) (twin of Filters.NectarKnobToHz). */
export function nectarKnobToHz(c, rate, M) {
  const half = Math.min(1, (requireMath(M).exp(M.log(26) * c / 256) - 1) / 50);
  let x = half;
  for (let i = 0; i < 40; i++) {
    const s = M.sin(x), co = M.cos(x);
    if (co <= 1e-12) break;
    const step = (s - half) / co;
    x -= step;
    if (Math.abs(step) < 1e-15) break;
  }
  return x * rate / Math.PI;
}

/** The cutoff of a note (twin of Filters.CutoffFor); envelopeLaw nectar moves the knob of nectar's channel filter instead of octaves. */
export function cutoffFor(spec, note, velocity, envelope, rate) {
  const s = { ...DEFAULT_FILTER, ...spec }, nectar = s.envelopeLaw === 'nectar', M = mathsOf(s);
  const octaves = (note - 60) / 12 * clamp(s.keyTracking, 0, 100) / 100 + clamp(velocity, 0, 127) / 127 * 4 * clamp(s.velocity, 0, 100) / 100
    + (nectar ? 0 : envelope * 4 * clamp(s.envelopeAmount, -100, 100) / 100);
  const cutoff = nectar ? nectarKnobToHz(clamp(hzToNectarKnob(s.cutoff, rate, M) + 2 * 128 * envelope * clamp(s.envelopeAmount, -100, 100) / 100, 0, 256), rate, M) : s.cutoff;
  return clamp(cutoff * M.exp2(octaves), 10, 0.45 * rate);
}

// the level of a resonant low-pass or high-pass of the clean model is lowered by (k / 2) ** p as the resonance rises (owner decision 2026-12-01): 1 at
// resonance 0, and a loud full sweep at 100 % peaks near -2 dBFS; p per number of stages, because the stages before the last one already take part of the peak
const RESONANCE_LEVEL = [1, 0.57, 0.5, 0.44, 0.39];
const stagesOf = (slope) => (slope <= 6 ? 0 : slope <= 18 ? 1 : slope <= 24 ? 2 : slope <= 36 ? 3 : 4);

let lastTanFc = NaN, lastTanRate = NaN, lastTanMaths = null, lastTan = 0;
const tanOf = (fc, rate, M) => {
  if (fc !== lastTanFc || rate !== lastTanRate || M !== lastTanMaths) { lastTanFc = fc; lastTanRate = rate; lastTanMaths = M; lastTan = M.tan(Math.PI * fc / rate); }
  return lastTan;
};

/** A filter with its own state (twin of new Filters(spec, rate)): process(x, cutoff) gives one sample. */
export function createFilter(spec, rate) {
  const s = { ...DEFAULT_FILTER, ...spec }, M = mathsOf(s);
  if (!takes(s.model, s.type)) throw new Error(`The ${s.model} model has no ${s.type} filter.`);
  const ic1 = new Float64Array(4), ic2 = new Float64Array(4), pole = new Float64Array(5), f1 = new Float64Array(3), f2 = new Float64Array(3);
  const comb = s.type === 'comb+' || s.type === 'comb-' ? new Float64Array(Math.max(2, Math.trunc(rate / 10)) + 2) : new Float64Array(0);
  let combAt = 0;
  const onePole = (i, x, g) => { const v = (x - pole[i]) * g / (1 + g), y = v + pole[i]; pole[i] = y + v; return y; };
  // the last values of two powers that are constant while the resonance and the gain are: one call per change, the same numbers
  let tanFor = NaN, tanValue = 0;
  let levelK = NaN, levelStages = -1, levelValue = 1, gainFor = NaN, gainValue = 1;
  const type = s.type, sloped = type === 'lowpass' || type === 'highpass' || type === 'bandpass';
  let cleanStages = sloped ? stagesOf(s.slope) : 1, cleanExtraPole = sloped && (s.slope === 6 || s.slope === 18);
  if (type === 'bandpass' && cleanStages === 0) { cleanStages = 1; cleanExtraPole = false; }
  const clean = (x, fc, res) => {
    if (fc !== tanFor) { tanFor = fc; tanValue = tanOf(fc, rate, M); }
    const g = tanValue, stages = cleanStages, extraPole = cleanExtraPole;
    if (stages === 0) { const lp = onePole(0, x, g); return type === 'highpass' ? x - lp : type === 'allpass' ? 2 * lp - x : lp; }
    let y = x;
    for (let st = 0; st < stages; st++) {
      const k = st === stages - 1 ? 2 - 1.98 * res : 1.41421356237;
      const a1 = 1 / (1 + g * (g + k)), a2 = g * a1, a3 = g * a2;
      const v3 = y - ic2[st], v1 = a1 * ic1[st] + a2 * v3, v2 = ic2[st] + a2 * ic1[st] + a3 * v3;
      ic1[st] = 2 * v1 - ic1[st];
      ic2[st] = 2 * v2 - ic2[st];
      if (s.gainDb !== gainFor) { gainFor = s.gainDb; gainValue = M.exp10(s.gainDb / 40); }
      const low = v2, band = v1, high = y - k * v1 - v2, gain = gainValue;
      let comp = 1;
      if (st === stages - 1 && (type === 'lowpass' || type === 'highpass')) {
        if (k !== levelK || stages !== levelStages) { levelK = k; levelStages = stages; levelValue = M.pow(k / 2, RESONANCE_LEVEL[stages]); }
        comp = levelValue;
      }
      y = comp * (type === 'highpass' ? high : type === 'bandpass' ? band * k : type === 'notch' ? low + high : type === 'peak' ? y + k * band * (gain * gain - 1)
        : type === 'allpass' ? low + high - k * band : type === 'lowshelf' ? y + low * (gain * gain - 1) : type === 'highshelf' ? y + high * (gain * gain - 1) : low);
    }
    if (extraPole) { const lp = onePole(0, y, g); y = type === 'highpass' ? y - lp : type === 'lowpass' ? lp : y; }
    return y;
  };
  // nectar's SVF LP (Chamberlin): low += f band; band += f (x - low - q band); f = 2 sin(pi fc / rate), q = 1 - 0.8 res (twin of Filters.NectarSvf);
  // f is at most 1 (the top of the nectar knob), where the recurrence stays stable also when the cutoff moves every sample
  const nectarSvf = (x, fc, res) => {
    const f = Math.min(1, 2 * M.sin(Math.PI * fc / rate)), q = 1 - 0.8 * res;
    ic1[0] += f * ic2[0];
    ic2[0] += f * (x - ic1[0] - q * ic2[0]);
    return ic1[0];
  };
  // nectar's Fast LP: y = g x + (1 - g + m) y1 - m y2, g = 1 - e^(-2 pi fc / rate), m from the measured table by r = 256 res (twin of Filters.NectarFast)
  const nectarFast = (x, fc, res) => {
    const { g, a1, a2 } = nectarFastCoefficients(fc, res, rate, M);
    const y = g * x + a1 * pole[0] + a2 * pole[1];
    pole[1] = pole[0];
    pole[0] = y;
    return y;
  };
  const ladder = (x, fc, res) => {
    const g = M.tan(Math.PI * fc / rate), k = 4 * res, input = M.tanh(x - k * pole[4]);
    const s1 = onePole(0, input, g), s2 = onePole(1, s1, g), s3 = onePole(2, s2, g), s4 = onePole(3, s3, g);
    pole[4] = s4;
    const low = s.slope <= 6 ? s1 : s.slope <= 12 ? s2 : s.slope <= 18 ? s3 : s4;
    return s.type === 'highpass' ? input - low : s.type === 'bandpass' ? (s2 - s4) * 2 : low * (1 + k / 8);
  };
  const diode = (x, fc, res) => {
    const g = M.tan(Math.PI * Math.min(fc, 0.3 * rate) / rate), k = 17 * res, input = M.tanh(x - k * pole[4]);   // the stages loading each other are unstable above about 0.31 of the rate
    const s1 = onePole(0, input - 0.5 * pole[1], 2 * g), s2 = onePole(1, s1 - 0.5 * pole[2], g), s3 = onePole(2, s2 - 0.5 * pole[3], g), s4 = onePole(3, s3, g);
    pole[4] = s4 * 0.25;
    // the loaded stages pass 1/2.75 at DC, given back; not raised with the resonance, so full resonance and drive do not clip (as Filters.Diode)
    return s.type === 'bandpass' ? (s2 - s4) * 2 : s4 * 2.75;
  };
  const combFilter = (x, fc, res) => {
    const delay = clamp(rate / fc, 1, comb.length - 2);
    let read = combAt - delay;
    while (read < 0) read += comb.length;
    const i = Math.trunc(read), frac = read - i, delayed = comb[i % comb.length] + (comb[(i + 1) % comb.length] - comb[i % comb.length]) * frac;
    const feedback = 0.98 * res * (s.type === 'comb-' ? -1 : 1), y = x + feedback * delayed;
    comb[combAt] = y;
    combAt = (combAt + 1) % comb.length;
    return y * (1 - Math.abs(feedback) / 2);
  };
  const formant = (x, res) => {
    const v = clamp(s.vowel, 0, 4), a = Math.min(Math.floor(v), 3), t = v - a;
    let sum = 0;
    for (let i = 0; i < 3; i++) {
      const hz = VOWEL_FORMANTS[a][i] + (VOWEL_FORMANTS[a + 1][i] - VOWEL_FORMANTS[a][i]) * t, gain = VOWEL_GAINS[a][i] + (VOWEL_GAINS[a + 1][i] - VOWEL_GAINS[a][i]) * t;
      const g = M.tan(Math.PI * Math.min(hz, 0.45 * rate) / rate), k = 0.1 + 0.4 * (1 - res);
      const a1 = 1 / (1 + g * (g + k)), a2 = g * a1, a3 = g * a2, v3 = x - f2[i], v1 = a1 * f1[i] + a2 * v3, v2 = f2[i] + a2 * f1[i] + a3 * v3;
      f1[i] = 2 * v1 - f1[i];
      f2[i] = 2 * v2 - f2[i];
      sum += v1 * k * gain;
    }
    return sum;
  };
  const run = type === 'comb+' || type === 'comb-' ? combFilter : type === 'formant' ? (x, fc, res) => formant(x, res)
    : s.model === 'ladder' ? ladder : s.model === 'diode' ? diode : s.model === 'nectar-svf' ? nectarSvf : s.model === 'nectar-fast' ? nectarFast : clean;
  return {
    /** Sets the drive, the gain and the vowel from here on (curves step 5, twin of Filters.Set): a curve of the filter block reads them per block of samples. */
    set(drive, gainDb, vowel) { s.drive = drive; s.gainDb = gainDb; s.vowel = vowel; },
    /** One sample; resonance (0..100 %) is the resonance of this sample, the spec's when left out. */
    process(x, cutoff, resonance = s.resonance) {
      const fc = clamp(cutoff, 10, 0.45 * rate), res = clamp(resonance, 0, 100) / 100;
      if (s.drive > 0) { const d = 1 + clamp(s.drive, 0, 100) / 10; x = M.tanh(x * d) / M.tanh(d); }
      return run(x, fc, res);
    },
  };
}

export const ROUTINGS = ['serial', 'parallel', 'split'];

/** The filters of one voice (twin of FilterBank): process(a, b, cutoffs) gives one sample. */
export function createFilterBank(specs, routing, mix, rate) {
  if (specs.length < 1 || specs.length > 3) throw new Error('A voice has 1 to 3 filters.');
  if (!ROUTINGS.includes(routing)) throw new Error(`Unknown filter routing ${routing}.`);
  const filters = specs.map((s) => createFilter(s, rate));
  let wetPart = clamp(mix, 0, 100) / 100;
  return {
    /** The wet part from here on, 0..100 % (the modulation matrix). */
    setMix(percent) { wetPart = clamp(percent, 0, 100) / 100; },
    /** The drive, gain and vowel of filter i from here on (twin of Filters.Set). */
    set(i, drive, gainDb, vowel) { filters[i].set(drive, gainDb, vowel); },
    /** One sample; resonances (optional, one per filter) replace the written resonances for this sample. */
    process(a, b, cutoffs, resonances = null) {
      const dry = a + b, r = resonances ?? undefined;
      let wet;
      if (routing === 'parallel') { wet = 0; for (let i = 0; i < filters.length; i++) wet += filters[i].process(dry, cutoffs[i], r?.[i]); wet /= filters.length; }
      else if (routing === 'split' && filters.length > 1) {
        wet = filters[0].process(a, cutoffs[0], r?.[0]) + filters[1].process(b, cutoffs[1], r?.[1]);
        if (filters.length > 2) wet = filters[2].process(wet, cutoffs[2], r?.[2]);
      } else { wet = dry; for (let i = 0; i < filters.length; i++) wet = filters[i].process(wet, cutoffs[i], r?.[i]); }
      return dry + (wet - dry) * wetPart;
    },
  };
}
