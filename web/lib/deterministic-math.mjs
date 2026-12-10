// Twin of src/Ample.Speech/DeterministicMath.cs: correctly rounded exp, exp2, exp10, sin and cos in double-double arithmetic, so the browser
// gets the same bits as the build (Math.exp and Math.sin differ per engine in the last bit). Same steps in the same order as the C# code.
import { roundEven } from './fixed-math.mjs';

const SPLIT = 134217729.0;
const LN2 = [0.6931471805599453, 2.3190468138462996e-17];
const LN10 = [2.302585092994046, -2.1707562233822494e-16];
const TWO_PI = [6.283185307179586, 2.4492935982947064e-16];

const twoSum = (a, b) => { const s = a + b, bb = s - a; return [s, (a - (s - bb)) + (b - bb)]; };
const quickTwoSum = (a, b) => { const s = a + b; return [s, b - (s - a)]; };
function twoProd(a, b) {
  const p = a * b, ta = SPLIT * a, ah = ta - (ta - a), al = a - ah, tb = SPLIT * b, bh = tb - (tb - b), bl = b - bh;
  return [p, ((ah * bh - p) + ah * bl + al * bh) + al * bl];
}
const neg = (a) => [-a[0], -a[1]];
function add(a, b) {
  let s = twoSum(a[0], b[0]);
  const t = twoSum(a[1], b[1]);
  s = quickTwoSum(s[0], s[1] + t[0]);
  return quickTwoSum(s[0], s[1] + t[1]);
}
const sub = (a, b) => add(a, neg(b));
const mul = (a, b) => { const p = twoProd(a[0], b[0]); return quickTwoSum(p[0], p[1] + (a[0] * b[1] + a[1] * b[0])); };
const mulD = (a, b) => { const p = twoProd(a[0], b); return quickTwoSum(p[0], p[1] + a[1] * b); };
function divD(a, b) {
  const q1 = a[0] / b;
  let r = sub(a, twoProd(q1, b));
  const q2 = r[0] / b;
  r = sub(r, twoProd(q2, b));
  const q3 = r[0] / b;
  return add(quickTwoSum(q1, q2), [q3, 0]);
}

// Math.ScaleB: exact while the result is a normal number (the only case the callers reach)
function scaleB(x, k) {
  if (k > 1000) return x * 2 ** 1000 * 2 ** (k - 1000);
  if (k < -1000) return x * 2 ** -1000 * 2 ** (k + 1000);
  return x * 2 ** k;
}

function checkExponent(x) {
  if (!Number.isFinite(x) || Math.abs(x) > 700) throw new RangeError('The exponent must be a number whose power fits a double (from about -700 to 700 in e).');
}

function expOf(x) {
  const k = roundEven(x[0] / LN2[0]);
  const r = sub(x, mulD(LN2, k));
  let term = [1, 0], sum = [1, 0];
  for (let n = 1; n < 60; n++) {
    term = divD(mul(term, r), n);
    sum = add(sum, term);
    if (Math.abs(term[0]) < 1e-40) break;
  }
  return scaleB(sum[0], k);
}

/** e to the power x, correctly rounded. */
export function exp(x) { checkExponent(x); return expOf([x, 0]); }

/** 2 to the power x, correctly rounded. */
export function exp2(x) { checkExponent(x * 0.6931471805599453); return expOf(mulD(LN2, x)); }

/** 10 to the power x, correctly rounded. */
export function exp10(x) { checkExponent(x * 2.302585092994046); return expOf(mulD(LN10, x)); }

/** [sin x, cos x], correctly rounded. */
export function sinCos(x) {
  if (!Number.isFinite(x) || Math.abs(x) > 1_000_000) throw new RangeError('The angle must be a number from -1,000,000 to 1,000,000 radians.');
  const turns = roundEven(x / TWO_PI[0]);
  const r = sub([x, 0], mulD(TWO_PI, turns)), r2 = mul(r, r);
  let sinTerm = r, sinSum = r, cosTerm = [1, 0], cosSum = [1, 0];
  for (let k = 1; k < 80; k++) {
    cosTerm = neg(divD(mul(cosTerm, r2), (2.0 * k - 1) * (2.0 * k)));
    cosSum = add(cosSum, cosTerm);
    sinTerm = neg(divD(mul(sinTerm, r2), (2.0 * k) * (2.0 * k + 1)));
    sinSum = add(sinSum, sinTerm);
    if (Math.abs(cosTerm[0]) < 1e-40 && Math.abs(sinTerm[0]) < 1e-40) break;
  }
  return [sinSum[0], cosSum[0]];
}

export const sin = (x) => sinCos(x)[0];
export const cos = (x) => sinCos(x)[1];
