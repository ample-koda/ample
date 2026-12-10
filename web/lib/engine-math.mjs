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

const PIO2_HI = 1.57079632679489655800e+00, PIO2_LO = 6.12323399573676603587e-17, PIO4_HI = 7.85398163397448278999e-01;
const PS0 = 1.66666666666666657415e-01, PS1 = -3.25565818622400915405e-01, PS2 = 2.01212532134862925881e-01;
const PS3 = -4.00555345006794114027e-02, PS4 = 7.91534994289814532176e-04, PS5 = 3.47933107596021167570e-05;
const QS1 = -2.40339491173441421878e+00, QS2 = 2.02094576023350569471e+00, QS3 = -6.88283971605453293030e-01, QS4 = 7.70381505559019352791e-02;
const asinView = new DataView(new ArrayBuffer(8));

/** The arc sine of x (radians) for -1 to 1 (NaN outside it); the fdlibm algorithm, as EngineMath.Asin does it. */
export function asin(x) {
  if (Number.isNaN(x) || x > 1 || x < -1) return NaN;
  const ax = Math.abs(x);
  let r;
  if (ax === 1) {
    r = PIO2_HI + PIO2_LO;
  } else if (ax < 0.5) {
    if (ax < 1 / 134217728) return x;
    const t = x * x;
    const p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
    const q = 1 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
    return x + (x * (p / q));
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
  return x < 0 ? -r : r;
}
