// Swing (plan note-tools NT3): the one rule for the swing of a drums grid and the swing(amount, grid) step of a note pipeline. JavaScript twin of
// Ample.Language.Swing (src/Ample.Language/Swing.cs); a shared table test runs both. @ample:swing

/** The largest amount, in hundredths of a percent (60 %). */
export const SWING_MAX_HUNDREDTHS = 6000;

/**
 * How much later a step comes, in the unit of stepLength (frames for drums, micro-beats for notes), rounded down: steps are counted from 0 and every
 * odd step moves by the amount (hundredths of a percent, 3000 is 30 %, clamped to 0..6000) as a part of a step; even steps stay.
 */
export function swingOffset(stepLength, stepIndex, hundredths) { return swingOffsetOf(stepLength, 1, stepIndex, hundredths); }

/** The same rule for a step of stepNum/stepDen (twin of Swing.OffsetOf): exact, rounded down once. */
export function swingOffsetOf(stepNum, stepDen, stepIndex, hundredths) {
  if (Math.abs(Number(BigInt(stepIndex) % 2n)) !== 1) return 0;
  const amount = Math.max(0, Math.min(SWING_MAX_HUNDREDTHS, Math.trunc(hundredths)));
  return Number((BigInt(stepNum) * BigInt(amount)) / (BigInt(stepDen) * 10000n));
}

/**
 * A note value as a small fraction (twin of Swing.NoteValue): 1/12 may arrive as a binary fraction of a double, so the nearest fraction with a denominator up to 1024
 * within 1e-9 is taken; null when there is none. n and d are BigInt.
 */
export function noteValue(n, d) {
  if (n <= 0n || d <= 0n) return null;
  if (d <= 1024n && n <= 1000000n) return [n, d];
  let p0 = 0n, q0 = 1n, p1 = 1n, q1 = 0n, a = n, b = d, best = null;
  while (b !== 0n) {
    const t = a / b;
    [p0, p1] = [p1, t * p1 + p0];
    [q0, q1] = [q1, t * q1 + q0];
    [a, b] = [b, a - t * b];
    if (q1 > 1024n) break;
    const diff = p1 * d - n * q1;
    if ((diff < 0n ? -diff : diff) * 1000000000n <= q1 * d) best = [p1, q1];
  }
  return best;
}

/**
 * The swing of a note at `at` (micro-beats) on a grid of stepNum/stepDen (twin of Swing.NoteOffset): the note belongs to the grid point it is nearest to when it
 * is within a quarter of a step of it, and moves by the swing of that step; a note further away stays.
 */
export function noteSwing(at, stepNum, stepDen, hundredths) {
  const scaled = BigInt(at) * BigInt(stepDen), num = BigInt(stepNum), top = 2n * scaled + num;
  let k = top / (2n * num);
  if (top < 0n && top % (2n * num) !== 0n) k -= 1n;
  const deviation = scaled - k * num;
  return 4n * (deviation < 0n ? -deviation : deviation) > num ? 0 : swingOffsetOf(stepNum, stepDen, k, hundredths);
}
