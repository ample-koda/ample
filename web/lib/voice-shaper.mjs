// The waveshaper of a synth or sampler 2.0 voice (plan instrument-depth M8): the JavaScript twin of Ample.Audio.Voice.Waveshaper.
// The curves are cubic pieces with exact antiderivatives, so the first-order antiderivative anti-aliasing needs no logarithm. @ample:voice-shaper
import { forKind, one, AmpleError } from './voice-synth-patch.mjs';
import { requireMath } from './sample-math.mjs';

const CURVES = ['soft', 'hard', 'fold', 'tube', 'asym'];
export const soft = (x) => { const u = Math.min(1, Math.max(-1, x)); return 1.5 * u - 0.5 * u * u * u; };
export const softIntegral = (x) => { const a = Math.abs(x); return a <= 1 ? 0.75 * a * a - 0.125 * a * a * a * a : a - 0.375; };
const wrap = (x) => x - 4 * Math.floor((x + 1) / 4);

export function curve(type, x) {
  switch (type) {
    case 'hard': return Math.min(1, Math.max(-1, x));
    case 'fold': { const w = wrap(x); return w <= 1 ? w : 2 - w; }
    case 'tube': return x >= 0 ? soft(x) : 0.8 * soft(x / 0.8);
    case 'asym': return x >= 0 ? Math.min(1, Math.max(0, x)) : soft(x);
    default: return soft(x);
  }
}

export function integral(type, x) {
  switch (type) {
    case 'hard': return Math.abs(x) <= 1 ? x * x / 2 : Math.abs(x) - 0.5;
    case 'fold': { const w = wrap(x); return w <= 1 ? w * w / 2 : 2 * w - w * w / 2 - 1; }
    case 'tube': return x >= 0 ? softIntegral(x) : 0.64 * softIntegral(x / 0.8);
    case 'asym': return x >= 0 ? (Math.abs(x) <= 1 ? x * x / 2 : x - 0.5) : softIntegral(x);
    default: return softIntegral(x);
  }
}

/** Reads the shaper section (twin of ReadShaper); null when there is none. */
export function readShaper(block, sections, specs) {
  if (sections.filter((s) => s.kind === 'shaper').length > 1) throw new AmpleError(`${block}: there is more than one shaper section`);
  const node = one(sections, 'shaper');
  if (!node) return null;
  const r = forKind(block, specs, 'shaper', node);
  const type = r.choice('type');
  const bits = r.num('bits'), down = r.num('downsample'), steps = r.num('steps');
  return { type, driveDb: r.num('drive'), bias: r.num('bias'), mix: r.num('mix'), after: r.choice('place') === 'after',
    bits: Math.trunc(bits), downsample: Math.trunc(down), steps: Math.trunc(steps), quality: r.choice('quality') };
}

export const shaperActive = (s) => !!s && s.mix > 0;

/**
 * One channel through a shaper, a sample at a time: f(x), or f(x, driveDb, bias, mix) with the values the matrix moves (twin of Waveshaper.Process).
 * With the three values given, mix 0 lets the input through and the curve still runs.
 */
// M: the block's maths (sample-math.mjs, #2515; EngineMath.Exp10 under exact), required (#2707)
export function createShaper(spec, M) {
  requireMath(M);
  const isCurve = CURVES.includes(spec.type);
  let gain = M.exp10(spec.driveDb / 20), bias = spec.bias / 100, rest = isCurve ? curve(spec.type, bias) : 0, lastDrive = spec.driveDb, lastBias = spec.bias;
  let prevIn = 0, prevInt = 0, held = 0, count = 0, started = false;
  return (x, driveDb, biasPercent, mixPercent) => {
    if (driveDb === undefined) {
      if (spec.mix <= 0) return x;
      driveDb = spec.driveDb; biasPercent = spec.bias; mixPercent = spec.mix;
    }
    if (driveDb !== lastDrive) { gain = M.exp10(driveDb / 20); lastDrive = driveDb; }
    if (biasPercent !== lastBias) { bias = biasPercent / 100; rest = isCurve ? curve(spec.type, bias) : 0; lastBias = biasPercent; }
    const wet = Math.min(1, Math.max(0, mixPercent / 100));
    const u = x * gain + bias;
    let y;
    if (isCurve) {
      if (spec.quality === 'draft') y = curve(spec.type, u);
      else {
        const ig = integral(spec.type, u), d = u - prevIn;
        y = !started ? curve(spec.type, u) : Math.abs(d) > 1e-9 ? (ig - prevInt) / d : curve(spec.type, 0.5 * (u + prevIn));
        prevIn = u; prevInt = ig; started = true;
      }
      y -= rest;
    } else if (spec.type === 'rate') {
      if (count === 0) held = u - bias;
      count = (count + 1) % Math.max(1, spec.downsample);
      y = Math.min(1, Math.max(-1, held));
    } else {
      const levels = spec.type === 'bits' ? 2 ** (Math.min(16, Math.max(1, spec.bits)) - 1) : spec.steps / 2;   // sample-math-ok: a whole power of two is exact
      y = Math.floor(Math.min(1, Math.max(-1, u - bias)) * levels + 0.5) / levels;
    }
    return x * (1 - wet) + y * wet;
  };
}
