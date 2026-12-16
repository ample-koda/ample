// The one-pole low pass of the effects, shared by the browser previews: its coefficient puts the -3 dB point where it is asked
// (the server's AudioEffects.CutoffCoefficient). The older guess x / (1 + x) landed too low at high frequencies (6 kHz asked gave about 4.3 kHz).
// Its exp is engine-math's, as EngineMath.Exp of the build in every song version (a block without a math word plays exact maths).
import { exp } from './engine-math.mjs';

/** The coefficient (0 to 1) of a one-pole low pass with its -3 dB point near `hz`: 1 - e^(-2 pi hz / rate). */
export function cutoffAlpha(hz, rate) {
  return 1 - exp(-2 * Math.PI * Math.max(1, Math.min(hz, rate / 2 - 1)) / rate);
}

/** The same coefficient in Q15 exactly as the server computes it (an integer series), for the previews that match the server sample for sample. */
export function cutoffCoefficient(hz, rate) {
  const clamped = Math.max(1, Math.min(Math.trunc(hz), Math.trunc(rate / 2) - 1));
  const x = BigInt(Math.trunc(105414357 * clamped / rate));
  let sum = 1n << 24n, term = 1n << 24n;
  for (let k = 1n; k < 40n && term > 0n; k++) {
    term = (term * x / k) >> 24n;
    sum += term;
  }
  return 32768 - Number((32768n << 24n) / sum);
}

/** CutoffCoefficientCenti of the build: the Q15 coefficient of a cutoff in hundredths of a hertz (whole numbers, as the build). */
export function cutoffCoefficientCenti(centiHz, rate) {
  const clamped = Math.max(100, Math.min(Math.trunc(centiHz), (Math.trunc(rate / 2) - 1) * 100));
  const x = (105414357n * BigInt(clamped)) / BigInt(rate * 100);
  let sum = 1n << 24n, term = 1n << 24n;
  for (let k = 1n; k < 40n && term > 0n; k++) {
    term = (term * x / k) >> 24n;
    sum += term;
  }
  return 32768 - Number((32768n << 24n) / sum);
}

/** AudioEffects.PairCenti: the cutoff of each of two low-pass stages so the pair is -3 dB at centiHz. */
export function pairCenti(centiHz, rate) {
  const top = Math.trunc(rate / 2) - 1;
  return centiHz % 100 === 0 ? Math.min(top, Math.trunc(centiHz / 100 * 1554 / 1000)) * 100 : Math.min(top * 100, Math.trunc(centiHz * 1554 / 1000));
}

/** AudioEffects.HighPairCenti: the same for two high-pass stages. */
export function highPairCenti(centiHz) {
  return centiHz % 100 === 0 ? Math.max(1, Math.trunc(centiHz / 100 * 644 / 1000)) * 100 : Math.max(100, Math.trunc(centiHz * 644 / 1000));
}

/** AudioEffects.Swung: a cutoff in hundredths of a hertz lifted by a factor (whole hertz stay whole). */
export function swungCenti(centiHz, factor) {
  return centiHz % 100 === 0
    ? Math.trunc(Math.max(20, Math.min(20000, centiHz / 100 * factor))) * 100
    : Math.trunc(Math.max(2000, Math.min(2000000, centiHz * factor)));
}
