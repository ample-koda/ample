// Twin of src/Ample.Math/DeterministicMath.cs: correctly rounded exp, exp2, exp10, sin and cos in double-double arithmetic, so the browser
// gets the same bits as the build (Math.exp and Math.sin differ per engine in the last bit). Same steps in the same order as the C# code.
//
// No garbage on the audio thread (#2744): a double-double was a new array of two at every step, and a live voice (physical, modal, the mda twins)
// asks these functions per block. Every number now lives in the slots of one Float64Array (a double-double in two slots: high, low), and the steps take
// slot numbers (small integers, never boxed) instead of arrays. The steps and their order are those of before, so the bits are the same
// (deterministic-math-alloc.test.mjs pins them).
const SPLIT = 134217729.0;
const S = new Float64Array(32);
// the slots: constants, then the working double-doubles of expOf and sinCos
const LN2 = 0, LN10 = 2, TWO_PI = 4, X = 6, R = 8, TERM = 10, SUM = 12, PART = 14, Q = 16, R2 = 18, SIN_TERM = 20, SIN_SUM = 22, COS_TERM = 24,
  COS_SUM = 26, DIVISOR = 28, OUT = 29, OUT_COS = 30;
S[LN2] = 0.6931471805599453; S[LN2 + 1] = 2.3190468138462996e-17;
S[LN10] = 2.302585092994046; S[LN10 + 1] = -2.1707562233822494e-16;
S[TWO_PI] = 6.283185307179586; S[TWO_PI + 1] = 2.4492935982947064e-16;

// S[d..] = S[a..] + sign * S[b..] (add, and sub as the add of the negated b): twoSum of the highs, twoSum of the lows, two quickTwoSums
function addTo(d, a, b, sign) {
  const a0 = S[a], a1 = S[a + 1], b0 = sign > 0 ? S[b] : -S[b], b1 = sign > 0 ? S[b + 1] : -S[b + 1];
  let s = a0 + b0, bb = s - a0;
  let s1 = (a0 - (s - bb)) + (b0 - bb);
  const t = a1 + b1, tb = t - a1, t1 = (a1 - (t - tb)) + (b1 - tb);
  let y = s1 + t;
  const u = s + y;
  s1 = y - (u - s);
  y = s1 + t1;
  s = u + y;
  S[d] = s; S[d + 1] = y - (s - u);
}

// S[d..] = twoProd(S[x], S[y]): the exact product as high and low
function twoProdTo(d, x, y) {
  const a = S[x], b = S[y], p = a * b, ta = SPLIT * a, ah = ta - (ta - a), al = a - ah, tb = SPLIT * b, bh = tb - (tb - b), bl = b - bh;
  S[d] = p; S[d + 1] = ((ah * bh - p) + ah * bl + al * bh) + al * bl;
}

// S[d..] = S[a..] * S[b..] (mul)
function mulTo(d, a, b) {
  const a0 = S[a], a1 = S[a + 1], b0 = S[b], b1 = S[b + 1];
  twoProdTo(PART, a, b);
  const high = S[PART], low = S[PART + 1] + (a0 * b1 + a1 * b0), s = high + low;   // quickTwoSum
  S[d] = s; S[d + 1] = low - (s - high);
}

// S[d..] = S[a..] * S[x] (mulD: a double-double times a double)
function mulDTo(d, a, x) {
  const a1 = S[a + 1], b = S[x];
  twoProdTo(PART, a, x);
  const high = S[PART], low = S[PART + 1] + a1 * b, s = high + low;   // quickTwoSum
  S[d] = s; S[d + 1] = low - (s - high);
}

// S[d..] = S[a..] / S[x] (divD: three quotients, each remainder taken off exactly); d may be a
function divDTo(d, a, x) {
  const b = S[x];
  S[OUT] = S[a] / b;
  const q1 = S[OUT];
  twoProdTo(PART, OUT, x);
  addTo(Q, a, PART, -1);
  S[OUT] = S[Q] / b;
  const q2 = S[OUT];
  twoProdTo(PART, OUT, x);
  addTo(Q, Q, PART, -1);
  const q3 = S[Q] / b;
  const s = q1 + q2;   // quickTwoSum(q1, q2)
  S[PART] = s; S[PART + 1] = q2 - (s - q1);
  S[Q] = q3; S[Q + 1] = 0;
  addTo(d, PART, Q, 1);
}

// roundEven(y) for |y| < 2^51 by the rounding of the addition itself (ties to even), written where it is used; 0 and -0 stay as they are
const ROUND_SHIFT = 6755399441055744;

// Math.ScaleB: exact while the result is a normal number (the only case the callers reach); the powers from tables, the same two multiplications
const SCALE_REACH = 1100;
const SCALE_FIRST = new Float64Array(2 * SCALE_REACH + 1), SCALE_SECOND = new Float64Array(2 * SCALE_REACH + 1);
for (let k = -SCALE_REACH; k <= SCALE_REACH; k++) {
  SCALE_FIRST[k + SCALE_REACH] = k > 1000 ? 2 ** 1000 : k < -1000 ? 2 ** -1000 : 2 ** k;   // sample-math-ok: a whole power of two is exact (Math.ScaleB)
  SCALE_SECOND[k + SCALE_REACH] = k > 1000 ? 2 ** (k - 1000) : k < -1000 ? 2 ** (k + 1000) : 1;   // sample-math-ok: a whole power of two is exact
}

function exponentError() { throw new RangeError('The exponent must be a number whose power fits a double (from about -700 to 700 in e).'); }

// e to the power of the double-double S[X..] into S[OUT]
function expOf() {
  const y = S[X] / S[LN2], k = y === 0 ? y : (y + ROUND_SHIFT) - ROUND_SHIFT;   // roundEven(y): |y| <= 1011, the exponent was checked
  S[DIVISOR] = k;
  mulDTo(R, LN2, DIVISOR);
  addTo(R, X, R, -1);
  S[TERM] = 1; S[TERM + 1] = 0; S[SUM] = 1; S[SUM + 1] = 0;
  for (let n = 1; n < 60; n++) {
    mulTo(TERM, TERM, R);
    S[DIVISOR] = n;
    divDTo(TERM, TERM, DIVISOR);
    addTo(SUM, SUM, TERM, 1);
    if (Math.abs(S[TERM]) < 1e-40) break;
  }
  S[OUT] = S[SUM] * SCALE_FIRST[k + SCALE_REACH] * SCALE_SECOND[k + SCALE_REACH];
}

/** e to the power x, correctly rounded. */
export function exp(x) {
  if (!Number.isFinite(x) || Math.abs(x) > 700) exponentError();
  S[X] = x; S[X + 1] = 0;
  expOf();
  return S[OUT];
}

/** 2 to the power x, correctly rounded. */
export function exp2(x) {
  if (!Number.isFinite(x * 0.6931471805599453) || Math.abs(x * 0.6931471805599453) > 700) exponentError();
  S[OUT] = x;
  mulDTo(X, LN2, OUT);
  expOf();
  return S[OUT];
}

/** 10 to the power x, correctly rounded. */
export function exp10(x) {
  if (!Number.isFinite(x * 2.302585092994046) || Math.abs(x * 2.302585092994046) > 700) exponentError();
  S[OUT] = x;
  mulDTo(X, LN10, OUT);
  expOf();
  return S[OUT];
}

function angleError() { throw new RangeError('The angle must be a number from -1,000,000 to 1,000,000 radians.'); }

// sin and cos of S[X] into S[OUT] and S[OUT_COS]
function sinCosOf() {
  const x = S[X];
  const turns = x / S[TWO_PI];   // roundEven: |turns| < 160,000, the angle was checked
  S[DIVISOR] = turns === 0 ? turns : (turns + ROUND_SHIFT) - ROUND_SHIFT;
  mulDTo(R, TWO_PI, DIVISOR);
  S[Q] = x; S[Q + 1] = 0;
  addTo(R, Q, R, -1);
  mulTo(R2, R, R);
  S[SIN_TERM] = S[R]; S[SIN_TERM + 1] = S[R + 1]; S[SIN_SUM] = S[R]; S[SIN_SUM + 1] = S[R + 1];
  S[COS_TERM] = 1; S[COS_TERM + 1] = 0; S[COS_SUM] = 1; S[COS_SUM + 1] = 0;
  for (let k = 1; k < 80; k++) {
    mulTo(COS_TERM, COS_TERM, R2);
    S[DIVISOR] = (2.0 * k - 1) * (2.0 * k);
    divDTo(COS_TERM, COS_TERM, DIVISOR);
    S[COS_TERM] = -S[COS_TERM]; S[COS_TERM + 1] = -S[COS_TERM + 1];
    addTo(COS_SUM, COS_SUM, COS_TERM, 1);
    mulTo(SIN_TERM, SIN_TERM, R2);
    S[DIVISOR] = (2.0 * k) * (2.0 * k + 1);
    divDTo(SIN_TERM, SIN_TERM, DIVISOR);
    S[SIN_TERM] = -S[SIN_TERM]; S[SIN_TERM + 1] = -S[SIN_TERM + 1];
    addTo(SIN_SUM, SIN_SUM, SIN_TERM, 1);
    if (Math.abs(S[COS_TERM]) < 1e-40 && Math.abs(S[SIN_TERM]) < 1e-40) break;
  }
  S[OUT] = S[SIN_SUM]; S[OUT_COS] = S[COS_SUM];
}

const checkAngle = (x) => { if (!Number.isFinite(x) || Math.abs(x) > 1_000_000) angleError(); };

/** [sin x, cos x], correctly rounded. */
export function sinCos(x) { checkAngle(x); S[X] = x; sinCosOf(); return [S[OUT], S[OUT_COS]]; }

/**
 * sinCos for the audio thread: the angle in ANGLE[0], [sin, cos] into ANGLE[1] and ANGLE[2]. No number is passed, returned or boxed and no array is
 * made (#2744); the same values as sinCos.
 */
export const ANGLE = new Float64Array(3);
export function sinCosAngle() {
  const x = ANGLE[0];
  if (!Number.isFinite(x) || Math.abs(x) > 1_000_000) angleError();
  S[X] = x; sinCosOf(); ANGLE[1] = S[OUT]; ANGLE[2] = S[OUT_COS];
}

export function sin(x) { checkAngle(x); S[X] = x; sinCosOf(); return S[OUT]; }
export function cos(x) { checkAngle(x); S[X] = x; sinCosOf(); return S[OUT_COS]; }
