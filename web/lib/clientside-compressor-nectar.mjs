// The compressor of mode nectar in the browser (twin of CompressorNectar): the law measured in kit 38 (plan/flp-import/compressor-nectar.md).
// Deterministic. @ample:compressor-nectar
import { exp, exp10, log } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)

/** The constants of mode nectar (twin of CompressorNectar). */
export const NECTAR = { detectorSeconds: 0.0004, thresholdOffsetDb: 1.25, kneeDb: 5.5, attackShape: 1.95, releaseShape: 2.302585092994046 };

/** The reduction in dB (zero or more) of the nectar curve for a power level in dB (twin of CompressorNectar.ReductionDb). */
export function nectarReductionDb(levelDb, thresholdDb, ratio, kneeDb) {
  const d = levelDb - (thresholdDb - NECTAR.thresholdOffsetDb), slope = 1 - 1 / ratio;
  if (2 * d <= -kneeDb) return 0;
  if (kneeDb > 0 && 2 * d < kneeDb) { const inside = d + kneeDb / 2; return slope * inside * inside / (2 * kneeDb); }
  return slope * d;
}

/**
 * The linear gain per frame of mode nectar (twin of CompressorNectar.Gains): a 0.4 ms power detector over the mean of the channels, the curve, and the
 * gain smoothed towards less with the attack and back with the release (90 % at the written time). detect: functions i -> sample in full scale 32768.
 */
export function nectarGains(detect, length, threshold, ratio, attack, release, kneeDb, rate) {
  const gains = new Float64Array(length), detector = 1 - exp(-1 / (NECTAR.detectorSeconds * rate));
  let power = 0, gain = 1, lastAttack = NaN, lastRelease = NaN, down = 1, up = 1;
  for (let i = 0; i < length; i++) {
    let p = 0;
    for (const channel of detect) { const x = channel(i) / 32768; p += x * x; }
    power += (p / detect.length - power) * detector;
    let target = 1;
    if (power > 1e-30) {
      const reduction = nectarReductionDb(10 * log(power) / log(10), threshold(i), ratio(i), typeof kneeDb === 'function' ? kneeDb(i) : kneeDb);
      if (reduction > 0) target = exp10(-reduction / 20);
    }
    const a = attack(i), r = release(i);
    if (a !== lastAttack) { lastAttack = a; down = a <= 0 ? 1 : 1 - exp(-NECTAR.attackShape / (a * rate / 1000)); }
    if (r !== lastRelease) { lastRelease = r; up = r <= 0 ? 1 : 1 - exp(-NECTAR.releaseShape / (r * rate / 1000)); }
    gain += (target - gain) * (target < gain ? down : up);
    gains[i] = gain;
  }
  return gains;
}
