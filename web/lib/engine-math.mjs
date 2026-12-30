// Twin of src/Ample.Math/EngineMath.cs: exp, log, pow, sin, cos and tan made of additions, multiplications and divisions only, so the browser gets the
// same bits as the build (Math.exp and the others differ per engine in the last bit). Same steps in the same order as the C# code.
import { roundEven } from './fixed-math.mjs';
const PI_OVER_2_HIGH = 1.5707963267341256, PI_OVER_2_MID = 6.077100506506192e-11, PI_OVER_2_LOW = 2.0222662487959506e-21, TWO_OVER_PI = 0.6366197723675814;
const LN2_HIGH = 0.6931471803691238, LN2_LOW = 1.9082149292705877e-10, ONE_OVER_LN2 = 1.4426950408889634, LN2 = 0.6931471805599453, LN10 = 2.302585092994046;

/** Math.Round of .NET: half to even (one function for every twin, in fixed-math.mjs). */
export { roundEven };

// x times 2^k for a whole k, exact as Math.ScaleB (in two steps, so 2^k itself never overflows)
function scaleB(x, k) {
  if (k > 1000) return x * 2 ** 1000 * 2 ** (k - 1000);   // sample-math-ok: a whole power of two is exact (Math.ScaleB)
  if (k < -1000) return x * 2 ** -1000 * 2 ** (k + 1000);   // sample-math-ok: a whole power of two is exact (Math.ScaleB)
  return x * 2 ** k;   // sample-math-ok: a whole power of two is exact (Math.ScaleB)
}

// No garbage on the audio thread (#2744). A JavaScript function that V8 does not inline returns a double in a new heap box, and takes its double
// arguments in boxes too; a live voice that calls exp or pow per block made garbage that way. So the work is done by cores that take and give their
// numbers in REGISTER and have no double argument or result; the exported functions only put the argument in and take the result out (small enough
// to be inlined where they are called). Infinity and NaN are written as 1 / 0 and 0 / 0: a global read in a branch that has not run yet keeps its
// result boxed. The steps and their order are those of before, so the bits are the same (engine-math-alloc.test.mjs).
const REGISTER = new Float64Array(2);
const INFINITE = 1 / 0;
// scaleB(x, k) for |k| <= SCALE_REACH as x * SCALE_FIRST[k + SCALE_REACH] * SCALE_SECOND[k + SCALE_REACH]: the same two multiplications (and one by 1
// for |k| <= 1000, which changes nothing), from tables instead of powers worked out per call
const SCALE_REACH = 1100;
const SCALE_FIRST = new Float64Array(2 * SCALE_REACH + 1), SCALE_SECOND = new Float64Array(2 * SCALE_REACH + 1);
for (let k = -SCALE_REACH; k <= SCALE_REACH; k++) {
  SCALE_FIRST[k + SCALE_REACH] = k > 1000 ? 2 ** 1000 : k < -1000 ? 2 ** -1000 : 2 ** k;   // sample-math-ok: a whole power of two is exact (Math.ScaleB)
  SCALE_SECOND[k + SCALE_REACH] = k > 1000 ? 2 ** (k - 1000) : k < -1000 ? 2 ** (k + 1000) : 1;   // sample-math-ok: a whole power of two is exact
}
// roundEven(y) for |y| < 2^51 by the rounding of the addition itself (to nearest, ties to even): (y + 1.5 * 2^52) - 1.5 * 2^52; 0 and -0 stay as they are
const ROUND_SHIFT = 6755399441055744, ROUND_REACH = 2251799813685248;

const view = new DataView(new ArrayBuffer(8));
// Math.ILogB of a positive finite number
function ilogb(x) {
  view.setFloat64(0, x);
  const e = (view.getUint16(0) >> 4) & 0x7ff;
  if (e !== 0) return e - 1023;
  let n = -1023, m = x * 2 ** 64;   // a subnormal
  view.setFloat64(0, m);
  n = ((view.getUint16(0) >> 4) & 0x7ff) - 1023 - 64;
  return n;
}

// the sine and the cosine of the last turn() call: sin, cos and tan make no array or number on the heap (a live voice calls them per block, and an AudioWorklet may not make garbage)
const turned = new Float64Array(2);   // sin, cos (a typed array: a mutable number of the module would be boxed on every write)
function turn() {
  const x = REGISTER[0];
  if (!Number.isFinite(x)) { turned[0] = 0 / 0; turned[1] = 0 / 0; return; }
  const y = x * TWO_OVER_PI, k = y === 0 ? y : y > -ROUND_REACH && y < ROUND_REACH ? (y + ROUND_SHIFT) - ROUND_SHIFT : roundEven(y);
  const r = ((x - k * PI_OVER_2_HIGH) - k * PI_OVER_2_MID) - k * PI_OVER_2_LOW;
  // the two polynomials stand here and are no functions: when V8 compiled one of them before its caller, it was not inlined and its numbers went through boxes (48
  // bytes per call: the galactic made 2 MB a second on a busy machine)
  const r2 = r * r;
  let p = -1 / 355687428096000;
  p = p * r2 + 1 / 1307674368000;
  p = p * r2 - 1 / 6227020800;
  p = p * r2 + 1 / 39916800;
  p = p * r2 - 1 / 362880;
  p = p * r2 + 1 / 5040;
  p = p * r2 - 1 / 120;
  p = p * r2 + 1 / 6;
  let q = -1 / 6402373705728000;
  q = q * r2 + 1 / 20922789888000;
  q = q * r2 - 1 / 87178291200;
  q = q * r2 + 1 / 479001600;
  q = q * r2 - 1 / 3628800;
  q = q * r2 + 1 / 40320;
  q = q * r2 - 1 / 720;
  q = q * r2 + 1 / 24;
  q = q * r2 - 0.5;
  const s = r - r * r2 * p, c = 1 + r2 * q, quadrant = ((k % 4) + 4) % 4;
  turned[0] = quadrant === 0 ? s : quadrant === 1 ? c : quadrant === 2 ? -s : -c;
  turned[1] = quadrant === 0 ? c : quadrant === 1 ? -s : quadrant === 2 ? -c : s;
}

/** [sin, cos] of x (radians). */
export function sinCos(x) { REGISTER[0] = x; turn(); return [turned[0], turned[1]]; }

export function sin(x) { REGISTER[0] = x; turn(); return turned[0]; }
export function cos(x) { REGISTER[0] = x; turn(); return turned[1]; }
export function tan(x) { REGISTER[0] = x; turn(); return turned[0] / turned[1]; }

// e^REGISTER[0] into REGISTER[0]
function expCore() {
  const x = REGISTER[0];
  if (Number.isNaN(x)) { REGISTER[0] = 0 / 0; return; }
  if (x < -745) { REGISTER[0] = 0; return; }
  if (x > 709) { REGISTER[0] = INFINITE; return; }
  const y = x * ONE_OVER_LN2, k = y === 0 ? y : (y + ROUND_SHIFT) - ROUND_SHIFT;   // |y| < 1076: roundEven(y)
  const r = (x - k * LN2_HIGH) - k * LN2_LOW;
  let p = 1 / 6227020800;
  p = p * r + 1 / 479001600;
  p = p * r + 1 / 39916800;
  p = p * r + 1 / 3628800;
  p = p * r + 1 / 362880;
  p = p * r + 1 / 40320;
  p = p * r + 1 / 5040;
  p = p * r + 1 / 720;
  p = p * r + 1 / 120;
  p = p * r + 1 / 24;
  p = p * r + 1 / 6;
  p = p * r + 0.5;
  p = p * r + 1;
  p = p * r + 1;
  REGISTER[0] = p * SCALE_FIRST[k + SCALE_REACH] * SCALE_SECOND[k + SCALE_REACH];   // scaleB(p, k), |k| <= 1076
}

/** e^x; 0 below -745 and infinity above 709. */
export function exp(x) { REGISTER[0] = x; expCore(); return REGISTER[0]; }

export function exp10(x) { REGISTER[0] = x * LN10; expCore(); return REGISTER[0]; }
export function exp2(x) { REGISTER[0] = x * LN2; expCore(); return REGISTER[0]; }

/** The hyperbolic tangent: (e^2x - 1) / (e^2x + 1), with the sign kept and large values at +-1 (EngineMath.Tanh). */
export function tanh(x) { REGISTER[0] = x; tanhCore(); return REGISTER[0]; }

// the hyperbolic tangent of REGISTER[0] into REGISTER[0]
function tanhCore() {
  const x = REGISTER[0];
  if (Number.isNaN(x)) { REGISTER[0] = 0 / 0; return; }
  const a = Math.abs(x);
  if (a > 20) { REGISTER[0] = Math.sign(x); return; }
  REGISTER[0] = 2 * a;
  expCore();
  const e = REGISTER[0];
  REGISTER[0] = Math.sign(x) * ((e - 1) / (e + 1));
}

// the natural logarithm of REGISTER[0] into REGISTER[0] (Newton's method on exp, a fixed number of steps)
function logCore() {
  const x = REGISTER[0];
  if (Number.isNaN(x) || x < 0) { REGISTER[0] = 0 / 0; return; }
  if (x === 0) { REGISTER[0] = -INFINITE; return; }
  if (x === INFINITE) return;
  view.setFloat64(0, x);   // ilogb(x)
  let exponent = ((view.getUint16(0) >> 4) & 0x7ff) - 1023;
  if (exponent === -1023) exponent = ilogb(x);   // a subnormal
  const m = x * SCALE_FIRST[SCALE_REACH - exponent] * SCALE_SECOND[SCALE_REACH - exponent];   // scaleB(x, -exponent), |exponent| <= 1074
  let y = (m - 1) - (m - 1) * (m - 1) / 2;
  for (let step = 0; step < 5; step++) {
    REGISTER[0] = y;
    expCore();
    y = y - 1 + m / REGISTER[0];
  }
  REGISTER[0] = y + exponent * LN2;
}

/** The natural logarithm (Newton's method on exp, a fixed number of steps). */
export function log(x) { REGISTER[0] = x; logCore(); return REGISTER[0]; }

/** a^b for a positive base. */
export function pow(a, b) { REGISTER[0] = a; REGISTER[1] = b; powCore(); return REGISTER[0]; }

// REGISTER[0] to the power REGISTER[1] into REGISTER[0]
function powCore() {
  const a = REGISTER[0], b = REGISTER[1];
  if (b === 0) { REGISTER[0] = 1; return; }
  if (a === 0) { REGISTER[0] = b > 0 ? 0 : INFINITE; return; }
  if (a < 0) { REGISTER[0] = 0 / 0; return; }
  logCore();
  REGISTER[0] = b * REGISTER[0];
  expCore();
}

/**
 * The cores for a caller that may make no garbage even where V8 does not inline these functions (the STK twin of the physical block, #2744): each
 * takes its numbers from REGISTER and leaves its result in REGISTER[0] (sinCosCore: the sine in [0], the cosine in [1]), so no number is boxed.
 */
export function sinCosCore() { turn(); REGISTER[0] = turned[0]; REGISTER[1] = turned[1]; }
/** exp2 on REGISTER[0] (the same as exp2(x)). */
export function exp2Core() { REGISTER[0] *= LN2; expCore(); }
/** exp10 on REGISTER[0] (the same as exp10(x)). */
export function exp10Core() { REGISTER[0] *= LN10; expCore(); }
export { REGISTER, expCore, logCore, tanhCore, powCore };

const PIO2_HI = 1.57079632679489655800e+00, PIO2_LO = 6.12323399573676603587e-17, PIO4_HI = 7.85398163397448278999e-01;
const PS0 = 1.66666666666666657415e-01, PS1 = -3.25565818622400915405e-01, PS2 = 2.01212532134862925881e-01;
const PS3 = -4.00555345006794114027e-02, PS4 = 7.91534994289814532176e-04, PS5 = 3.47933107596021167570e-05;
const QS1 = -2.40339491173441421878e+00, QS2 = 2.02094576023350569471e+00, QS3 = -6.88283971605453293030e-01, QS4 = 7.70381505559019352791e-02;
const asinView = new DataView(new ArrayBuffer(8));

// the arc sine of REGISTER[0] into REGISTER[0]
function asinCore() {
  const x = REGISTER[0];
  if (Number.isNaN(x) || x > 1 || x < -1) { REGISTER[0] = 0 / 0; return; }
  const ax = Math.abs(x);
  let r;
  if (ax === 1) {
    r = PIO2_HI + PIO2_LO;
  } else if (ax < 0.5) {
    if (ax < 1 / 134217728) return;   // REGISTER[0] is x
    const t = x * x;
    const p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
    const q = 1 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
    REGISTER[0] = x + (x * (p / q));
    return;
  } else {
    const t = (1 - ax) * 0.5;
    const p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
    const q = 1 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
    const s = Math.sqrt(t);
    if (ax >= 0.975) {
      r = PIO2_HI - ((2 * (s + (s * (p / q)))) - PIO2_LO);
    } else {
      asinView.setFloat64(0, s);
      asinView.setUint32(4, 0);
      const w = asinView.getFloat64(0);
      const c = (t - (w * w)) / (s + w);
      const pp = (2 * s * (p / q)) - (PIO2_LO - (2 * c));
      const qq = PIO4_HI - (2 * w);
      r = PIO4_HI - (pp - qq);
    }
  }
  REGISTER[0] = x < 0 ? -r : r;
}

/** The arc sine of x (radians) for -1 to 1 (NaN outside it); the fdlibm algorithm, as EngineMath.Asin does it. */
export function asin(x) { REGISTER[0] = x; asinCore(); return REGISTER[0]; }

const LOG_OF_2 = log(2), LOG_OF_10 = log(10);

/** The logarithm in base 2: the exponent of 2 exactly, plus log of the rest over log(2) (EngineMath.Log2). */
export function log2(x) { REGISTER[0] = x; log2Core(); return REGISTER[0]; }

/** log2 of REGISTER[0], into REGISTER[0]: a core like the others (#2767), for a caller that may not allocate (the wrapper is past V8's inline size). */
export function log2Core() {
  const x = REGISTER[0];
  if (!(Number.isNaN(x) || x <= 0 || x === INFINITE)) {
    view.setFloat64(0, x);   // ilogb(x)
    let exponent = ((view.getUint16(0) >> 4) & 0x7ff) - 1023;
    if (exponent === -1023) exponent = ilogb(x);   // a subnormal
    REGISTER[0] = x * SCALE_FIRST[SCALE_REACH - exponent] * SCALE_SECOND[SCALE_REACH - exponent];   // scaleB(x, -exponent)
    logCore();
    REGISTER[0] = exponent + REGISTER[0] / LOG_OF_2;
    return;
  }
  logCore();
}

/** The logarithm in base 10: log over log(10) (EngineMath.Log10). */
export function log10(x) { REGISTER[0] = x; logCore(); return REGISTER[0] / LOG_OF_10; }


// the angle of the point (REGISTER[1], REGISTER[0]) into REGISTER[0]
function atan2Core() {
  const y = REGISTER[0], x = REGISTER[1];
  if (Number.isNaN(x) || Number.isNaN(y)) { REGISTER[0] = 0 / 0; return; }
  if (y === 0) { REGISTER[0] = x > 0 || Object.is(x, 0) ? y : (Object.is(y, -0) ? -Math.PI : Math.PI); return; }
  if (x === 0) { REGISTER[0] = y > 0 ? Math.PI / 2 : -Math.PI / 2; return; }
  let angle;
  if (!Number.isFinite(y)) {
    angle = !Number.isFinite(x) ? (x > 0 ? Math.PI / 4 : 3 * Math.PI / 4) : Math.PI / 2;
  } else if (!Number.isFinite(x)) {
    angle = x > 0 ? 0 : Math.PI;
  } else {
    const ay = Math.abs(y), ax = Math.abs(x);
    const t = ay <= ax ? ay / ax : ax / ay;   // atan t for t from 0 to 1 is asin(t / sqrt(1 + t^2))
    REGISTER[0] = t / Math.sqrt(1 + t * t);
    asinCore();
    angle = ay <= ax ? REGISTER[0] : (Math.PI / 2) - REGISTER[0];
    if (x < 0) angle = Math.PI - angle;
  }
  REGISTER[0] = y < 0 ? -angle : angle;
}

/** The angle of the point (x, y) from -pi to pi, with the edges of Math.atan2 (EngineMath.Atan2). */
export function atan2(y, x) { REGISTER[0] = y; REGISTER[1] = x; atan2Core(); return REGISTER[0]; }

/** The cube root, with the sign of x: twelve Newton steps from a start made of the exponent (EngineMath.Cbrt). */
export function cbrt(x) { REGISTER[0] = x; cbrtCore(); return REGISTER[0]; }

/** cbrt on REGISTER[0] (#2744: no number passed or returned). */
export function cbrtCore() {
  const x = REGISTER[0];
  if (x === 0 || !Number.isFinite(x)) return;
  const a = Math.abs(x);
  // ilogb(a) and scaleB(1, k) written out: a call that is not inlined takes and gives its double in a box (|k| <= 358, so scaleB is 2 ** k)
  view.setFloat64(0, a);
  let e = (view.getUint16(0) >> 4) & 0x7ff;
  if (e !== 0) e -= 1023;
  else { view.setFloat64(0, a * 2 ** 64); e = ((view.getUint16(0) >> 4) & 0x7ff) - 1023 - 64; }   // sample-math-ok: a whole power of two is exact
  let root = 2 ** Math.trunc(e / 3);   // sample-math-ok: a whole power of two is exact (Math.ScaleB)
  for (let step = 0; step < 12; step++) root -= ((root * root * root) - a) / (3 * root * root);
  REGISTER[0] = x < 0 ? -root : root;
}

// the two words of a double, for the magnitude (high word: sign, exponent and the top of the significand)
const words = new DataView(new ArrayBuffer(16));
const SCALE_DOWN = 2 ** 600, SCALE_UP = 2 ** -600, SUBNORMAL_ONE = 2 ** -422;

/**
 * The length of (re, im): the twin of Complex.Magnitude in .NET 9, which is double.Hypot (managed code, the same steps on every machine; measured: the
 * same bits as double.Hypot in 2,000,000 pairs, other bits than large * sqrt(1 + ratio^2) in 319,554). The squares are summed with their rounding errors
 * (each operand split into a head of 26 bits and a tail) and one Math.sqrt, which is correctly rounded. Math.hypot of JavaScript is the engine's own.
 */
function magnitudeCore() {
  const re = REGISTER[0], im = REGISTER[1];
  if (!Number.isFinite(re) || !Number.isFinite(im)) { REGISTER[0] = re === INFINITE || re === -INFINITE || im === INFINITE || im === -INFINITE ? INFINITE : 0 / 0; return; }
  let ax = Math.abs(re), ay = Math.abs(im);
  if (ax === 0) { REGISTER[0] = ay; return; }
  if (ay === 0) { REGISTER[0] = ax; return; }
  words.setFloat64(0, ax);
  words.setFloat64(8, ay);
  let xHigh = words.getUint32(0), yHigh = words.getUint32(8);
  const xExp = (xHigh >>> 20) & 0x7ff, yExp = (yHigh >>> 20) & 0x7ff, expDiff = xExp - yExp;
  if (expDiff > 53 || expDiff < -53) { REGISTER[0] = ax + ay; return; }   // the smaller is insignificant next to the larger
  let fix = 1;
  if (xExp > 1023 + 500 || yExp > 1023 + 500) {
    fix = SCALE_DOWN;   // scale both down by 2^600 against an overflow
    xHigh -= 0x25800000;
    yHigh -= 0x25800000;
  } else if (xExp < 1023 - 500 || yExp < 1023 - 500) {
    fix = SCALE_UP;   // scale both up by 2^600 against an underflow
    xHigh += 0x25800000;
    yHigh += 0x25800000;
    if (xExp === 0) xHigh = normalised(0, xHigh + 0x00100000);
    if (yExp === 0) yHigh = normalised(8, yHigh + 0x00100000);
  }
  words.setUint32(0, xHigh >>> 0);
  words.setUint32(8, yHigh >>> 0);
  ax = words.getFloat64(0);
  ay = words.getFloat64(8);
  if (ax < ay) { const t = ax; ax = ay; ay = t; }
  // heads: the low 27 bits of the significand cleared
  words.setFloat64(0, ax);
  words.setUint32(4, words.getUint32(4) & 0xf8000000);
  words.setFloat64(8, ay);
  words.setUint32(12, words.getUint32(12) & 0xf8000000);
  const xHead = words.getFloat64(0), yHead = words.getFloat64(8), xTail = ax - xHead, yTail = ay - yHead;
  const xx = ax * ax, yy = ay * ay, rHead = xx + yy;
  let rTail = (xx - rHead) + yy;
  rTail += (xHead * xHead) - xx;
  rTail += xHead * 2 * xTail;
  rTail += xTail * xTail;
  if (expDiff === 0) {
    rTail += (yHead * yHead) - yy;
    rTail += yHead * 2 * yTail;
    rTail += yTail * yTail;
  }
  REGISTER[0] = Math.sqrt(rHead + rTail) * fix;
}

export function magnitude(re, im) { REGISTER[0] = re; REGISTER[1] = im; magnitudeCore(); return REGISTER[0]; }

// a subnormal raised by 2^600 with its exponent field set to 1: the value less the implicit bit (2^-422) is the subnormal times 2^600 exactly
function normalised(at, high) {
  words.setUint32(at, high >>> 0);
  words.setFloat64(at, words.getFloat64(at) - SUBNORMAL_ONE);
  return words.getUint32(at);
}
