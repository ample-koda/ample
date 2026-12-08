// Twin of src/Ample.Audio/Engine/EngineMath.cs: exp, log, pow, sin, cos and tan made of additions, multiplications and divisions only, so the browser gets the
// same bits as the build (Math.exp and the others differ per engine in the last bit). Same steps in the same order as the C# code.
import { roundEven } from './fixed-math.mjs';
const PI_OVER_2_HIGH = 1.5707963267341256, PI_OVER_2_MID = 6.077100506506192e-11, PI_OVER_2_LOW = 2.0222662487959506e-21, TWO_OVER_PI = 0.6366197723675814;
const LN2_HIGH = 0.6931471803691238, LN2_LOW = 1.9082149292705877e-10, ONE_OVER_LN2 = 1.4426950408889634, LN2 = 0.6931471805599453, LN10 = 2.302585092994046;

/** Math.Round of .NET: half to even (one function for every twin, in fixed-math.mjs). */
export { roundEven };

// x times 2^k for a whole k, exact as Math.ScaleB (in two steps, so 2^k itself never overflows)
function scaleB(x, k) {
  if (k > 1000) return x * 2 ** 1000 * 2 ** (k - 1000);
  if (k < -1000) return x * 2 ** -1000 * 2 ** (k + 1000);
  return x * 2 ** k;
}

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

function sinPoly(r) {
  const r2 = r * r;
  let p = -1 / 355687428096000;
  p = p * r2 + 1 / 1307674368000;
  p = p * r2 - 1 / 6227020800;
  p = p * r2 + 1 / 39916800;
  p = p * r2 - 1 / 362880;
  p = p * r2 + 1 / 5040;
  p = p * r2 - 1 / 120;
  p = p * r2 + 1 / 6;
  return r - r * r2 * p;
}

function cosPoly(r) {
  const r2 = r * r;
  let p = -1 / 6402373705728000;
  p = p * r2 + 1 / 20922789888000;
  p = p * r2 - 1 / 87178291200;
  p = p * r2 + 1 / 479001600;
  p = p * r2 - 1 / 3628800;
  p = p * r2 + 1 / 40320;
  p = p * r2 - 1 / 720;
  p = p * r2 + 1 / 24;
  p = p * r2 - 0.5;
  return 1 + r2 * p;
}

/** [sin, cos] of x (radians). */
export function sinCos(x) {
  if (!Number.isFinite(x)) return [NaN, NaN];
  const k = roundEven(x * TWO_OVER_PI);
  const r = ((x - k * PI_OVER_2_HIGH) - k * PI_OVER_2_MID) - k * PI_OVER_2_LOW;
  const s = sinPoly(r), c = cosPoly(r), quadrant = ((k % 4) + 4) % 4;
  return quadrant === 0 ? [s, c] : quadrant === 1 ? [c, -s] : quadrant === 2 ? [-s, -c] : [-c, s];
}

export const sin = (x) => sinCos(x)[0];
export const cos = (x) => sinCos(x)[1];
export function tan(x) { const [s, c] = sinCos(x); return s / c; }

/** e^x; 0 below -745 and infinity above 709. */
export function exp(x) {
  if (Number.isNaN(x)) return NaN;
  if (x < -745) return 0;
  if (x > 709) return Infinity;
  const k = roundEven(x * ONE_OVER_LN2);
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
  return scaleB(p, k);
}

export const exp10 = (x) => exp(x * LN10);
export const exp2 = (x) => exp(x * LN2);

/** The natural logarithm (Newton's method on exp, a fixed number of steps). */
export function log(x) {
  if (Number.isNaN(x) || x < 0) return NaN;
  if (x === 0) return -Infinity;
  if (x === Infinity) return Infinity;
  const exponent = ilogb(x), m = scaleB(x, -exponent);
  let y = (m - 1) - (m - 1) * (m - 1) / 2;
  for (let step = 0; step < 5; step++) y = y - 1 + m / exp(y);
  return y + exponent * LN2;
}

/** a^b for a positive base. */
export function pow(a, b) {
  if (b === 0) return 1;
  if (a === 0) return b > 0 ? 0 : Infinity;
  if (a < 0) return NaN;
  return exp(b * log(a));
}
