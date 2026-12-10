// pow with a small whole exponent, correctly rounded (ties to even), for the ports of the Airwindows plugins: the product is kept as a pair of
// doubles (Dekker's split, no fused multiply-add, so every engine gives the same bits) and rounded once. Twin of AirwindowsMath.PowInt, where the
// one-bit difference from glibc's pow on some knob values is written down.
const SPLIT = 134217729;   // 2^27 + 1

function twoProduct(a, b) {
  const p = a * b;
  let c = SPLIT * a; const ah = c - (c - a), al = a - ah;
  c = SPLIT * b; const bh = c - (c - b), bl = b - bh;
  return [p, ((ah * bh - p) + ah * bl + al * bh) + al * bl];
}

/** x to the power n (n a whole number 0 to 16), rounded once. */
export function powInt(x, n) {
  if (n === 0) return 1;
  let hi = x, lo = 0;
  for (let k = 1; k < n; k++) {
    const [p, e] = twoProduct(hi, x);
    const rest = e + lo * x;
    hi = p + rest;
    lo = rest - (hi - p);
  }
  return hi + lo;
}
