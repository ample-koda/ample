// The maths a block makes its samples with (#2515, twin of SampleMath.cs): EXACT is engine-math.mjs (the same bits on every machine, ample 3), PLATFORM the
// browser's Math as ample 1 and 2 played it (math ample-legacy-v0.2.2). A twin takes one of these and calls it, so the choice is made once per block.
import * as engine from './engine-math.mjs';

export const LEGACY_MATH = 'ample-legacy-v0.2.2';
export const EXACT_MATH = 'exact';

// The functions on the register (#2744): REGISTER[0] in, the result in REGISTER[0]; a call passes and returns no number, so the audio thread boxes none.
// The same values as the plain functions of each maths (sin: sinCosCore of engine-math also leaves the cosine in REGISTER[1]).
export const REGISTER = engine.REGISTER;
const R = engine.REGISTER;
// One set of functions for both maths, each choosing by a flag of its cores object (#2774): a page plays its blocks in one worklet scope, and when a call
// site met two functions (one per maths) V8 stopped inlining it and boxed numbers on every call; with the same function and objects of the same shape the
// call stays monomorphic. The flag is a symbol, so the keys of the cores stay the six names.
const IS_EXACT = Symbol('exact cores');
const CORE_FUNCTIONS = {
  sin() { if (this[IS_EXACT]) engine.sinCosCore(); else R[0] = Math.sin(R[0]); },   // sample-math-ok: the legacy reading itself
  cos() { if (this[IS_EXACT]) { engine.sinCosCore(); R[0] = R[1]; } else R[0] = Math.cos(R[0]); },   // sample-math-ok: the legacy reading itself
  exp() { if (this[IS_EXACT]) engine.expCore(); else R[0] = Math.exp(R[0]); },   // sample-math-ok: the legacy reading itself
  exp2() { if (this[IS_EXACT]) engine.exp2Core(); else R[0] = 2 ** R[0]; },   // sample-math-ok: the legacy reading itself
  tanh() { if (this[IS_EXACT]) engine.tanhCore(); else R[0] = Math.tanh(R[0]); },   // sample-math-ok: the legacy reading itself
  cbrt() { if (this[IS_EXACT]) engine.cbrtCore(); else R[0] = Math.cbrt(R[0]); },   // sample-math-ok: the legacy reading itself
};
function coresOf(exact) {
  const cores = { ...CORE_FUNCTIONS };
  Object.defineProperty(cores, IS_EXACT, { value: exact });
  return Object.freeze(cores);
}
const EXACT_CORES = coresOf(true), PLATFORM_CORES = coresOf(false);

export const EXACT = Object.freeze({
  exact: true, cores: EXACT_CORES, sin: engine.sin, cos: engine.cos, tan: engine.tan, asin: engine.asin, atan2: engine.atan2, exp: engine.exp, tanh: engine.tanh,
  log: engine.log, log2: engine.log2, log10: engine.log10, pow: engine.pow, cbrt: engine.cbrt, hypot: engine.magnitude, exp2: engine.exp2, exp10: engine.exp10,
});

// the platform's own functions: the legacy reading, as ample 1 and 2 played it (hypot: the length of a bin; EXACT's is Complex.Magnitude's formula)
export const PLATFORM = Object.freeze({
  exact: false, cores: PLATFORM_CORES,
  sin: Math.sin, cos: Math.cos, tan: Math.tan, asin: Math.asin, atan2: Math.atan2,   // sample-math-ok: the legacy reading itself
  exp: Math.exp, tanh: Math.tanh, log: Math.log, log2: Math.log2, log10: Math.log10,   // sample-math-ok: the legacy reading itself
  pow: Math.pow, cbrt: Math.cbrt, hypot: Math.hypot,   // sample-math-ok: the legacy reading itself
  exp2: (x) => 2 ** x, exp10: (x) => 10 ** x,   // sample-math-ok: the legacy reading itself (x ** y is Math.pow)
});

const clean = (word) => String(word ?? '').replace(/\s+#.*$/, '').trim().replace(/^"|"$/g, '').trim();

/** The word a block plays (twin of MathReading.WordOf): its own math line, else exact from ample 3 on and the legacy word before. */
export const mathWordOf = (params, version) => {
  const written = clean(params?.math);
  if (written.length > 0) return written.toLowerCase() === LEGACY_MATH ? LEGACY_MATH : EXACT_MATH;
  return (version ?? 3) >= 3 ? EXACT_MATH : LEGACY_MATH;
};

/** The maths of a block: mathOf(params, version), the twin of SampleMath.Of(block, version). */
export const mathOf = (params, version) => (mathWordOf(params, version) === LEGACY_MATH ? PLATFORM : EXACT);

/**
 * The maths a caller passed, or a TypeError: every twin states its choice (#2707), so a forgotten argument fails instead of playing the platform's maths
 * (the twin of a C# SampleMath parameter without a default).
 */
export const requireMath = (m) => {
  if (m !== EXACT && m !== PLATFORM) throw new TypeError('the maths of the block is required: EXACT, PLATFORM or sampleMath(exact) (#2707)');
  return m;
};

/** 10 to the power of db / 20 in the chosen maths (twin of Dsp.DbToLinear). */
export const dbToLinear = (db, m) => requireMath(m).pow(10, db / 20);

/** The maths of an exact or a legacy reading (twin of new SampleMath(exact)). */
export const sampleMath = (exact) => (exact ? EXACT : PLATFORM);

/** The maths of a worker or worklet message: its boolean exact (a function cannot be sent), required (#2707). */
export const messageMath = (exact) => {
  if (typeof exact !== 'boolean') throw new TypeError('the message names no maths: exact true or false is required (#2707)');
  return sampleMath(exact);
};
