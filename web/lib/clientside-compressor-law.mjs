// The compressor 1.x with the options mode nectar, reduction db and knee in the browser (twin of Effects.CompressLaw): a one-pole follower of the peak,
// the reduction in amplitude or in dB with a soft knee. Mode nectar is the measured law of nectarGains (twin of CompressorNectar). Deterministic. @ample:compressor-law
import { pause } from './yield-slice.mjs';
import { exp, exp10, log } from './engine-math.mjs';   // EngineMath of the build in every song version (no math word)
import { serverDb } from './server-int.mjs';
import { compressorCurve } from './clientside-compressor-two.mjs';
import { roundHalfEven } from './effect-sections.mjs';
import { floatAll, step16 } from './float-all.mjs';
import { NECTAR, nectarGains } from './clientside-compressor-nectar.mjs';

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
/** Whether a block asks for the law path: mode nectar, reduction db or a knee (as the server's Compress). */
export function usesCompressorLaw(params, kneeCurve = null) {
  const word = (v) => String(v ?? '').replace(/"/g, '').trim();
  return word(params.mode) === 'nectar' || word(params.reduction) === 'db' || kneeRises(kneeCurve)
    || (!kneeCurve && Math.round(serverDb(params.knee, 0) * 100) > 0);
}

/** Whether a knee curve leaves 0 dB anywhere (twin of KneeRises in Effects.cs): a curve that stays at 0 is the plain compressor. */
export function kneeRises(kneeCurve) {
  if (!kneeCurve) return false;
  for (const v of kneeCurve) if (Math.round(v * 100) > 0) return true;
  return false;
}

/** The step of a one-pole follower with a time constant in ms (twin of AudioEffects.FollowCoefficient). */
export const followCoefficient = (ms, rate) => 1 - exp(-1000 / (ms * rate));

/**
 * The reduction in dB for a level over the threshold, a ratio and a soft knee: the compressor 2.0 curve (twin of AudioEffects.ReductionDb).
 * @param {number} over The level minus the threshold in dB.
 */
export const reductionDb = (over, ratio, knee) => -compressorCurve(over, 0, ratio, knee, false, 0);

/** The one-pole coefficient in Q15 of a cutoff in hundredths of a hertz (twin of AudioEffects.CutoffCoefficientCenti). */
function cutoffCoefficientCenti(centiHz, rate) {
  const x = 105414357n * BigInt(Math.min(Math.max(centiHz, 100), (Math.trunc(rate / 2) - 1) * 100)) / BigInt(rate * 100);
  let sum = 1n << 24n, term = 1n << 24n;
  for (let k = 1n; k < 40n && term > 0n; k++) {
    term = (term * x / k) >> 24n;
    sum += term;
  }
  return 32768 - Number((32768n << 24n) / sum);
}

/**
 * The level of the key per frame in whole samples, as the server's keyed compressor: each channel high-passed above keyFilter
 * (the input minus a Q15 one-pole low pass, AudioEffects.LowPassAtCenti), then the louder channel; 0 past the end of the key.
 */
export function keyLevels(keyAudio, keyFilter, length) {
  const centi = Math.round(serverDb(keyFilter, 0) * 100), a = centi > 0 ? cutoffCoefficientCenti(centi, keyAudio.sampleRate) : 0;
  const level = new Int32Array(length);
  for (const channel of keyAudio.channels) {
    let state = 0;
    for (let i = 0; i < length && i < channel.length; i++) {
      let v = step16(channel[i] * 32768);
      if (a > 0) { state += floatAll() ? a * (v - state) / 32768 : Math.floor(a * (v - state) / 32768); v -= state; }
      level[i] = Math.max(level[i], Math.abs(v));
    }
  }
  return level;
}

/**
 * limits: the threshold of every sample as a whole 1/32767 limit (an automated threshold, see thresholdLimits), or null.
 * keyAudio: the sidechain (the level is read from it) or null.
 */
export async function compressorLawAudio(audio, params, keyAudio, signal, limits = null, kneeCurve = null, curves = null) {
  const word = (v) => String(v ?? '').replace(/"/g, '').trim();
  const nectar = word(params.mode) === 'nectar', db = word(params.reduction) === 'db';
  const rate = audio.sampleRate, channels = audio.channels, length = channels[0].length;
  const hundredth = (text, fallback, lo, hi) => clamp(Math.round(serverDb(text, fallback / 100) * 100), lo, hi);
  const knee = kneeCurve ? 0 : hundredth(params.knee, 0, 0, 2400) / 100;
  // a knee curve (dB) per sample, in the hundredths of the fixed value (twin of KneeAt in Effects.CompressLaw)
  const kneeAt = (i) => (kneeCurve ? clamp(Math.round(kneeCurve[Math.min(i, kneeCurve.length - 1)] * 100), 0, 2400) / 100 : knee);
  const thresholdDb = hundredth(params.threshold, -1800, -6000, 0) / 100;
  const ratio = hundredth(params.ratio, 400, 100, 2000) / 100;
  const attackMs = hundredth(params.attack, 1000, 100, 50000) / 100, releaseMs = hundredth(params.release, 12000, 500, 200000) / 100;
  const makeup = exp10(hundredth(params.makeup, 0, 0, 1200) / 2000);
  // curves on ratio, attack and release (ms) and makeup (dB): per sample, in the hundredths and clamps of the plain compressor (twin of Effects.CompressLaw)
  const at = (curve, i, lo, hi) => clamp(Math.round(curve[Math.min(i, curve.length - 1)] * 100), lo, hi);
  const ratioAt = curves?.ratio ? (i) => at(curves.ratio, i, 100, 2000) / 100 : () => ratio;
  const attackAt = curves?.attack ? (i) => at(curves.attack, i, 100, 50000) / 100 : () => attackMs;
  const releaseAt = curves?.release ? (i) => at(curves.release, i, 500, 200000) / 100 : () => releaseMs;
  const makeupAt = curves?.makeup ? (i) => exp10(at(curves.makeup, i, 0, 1200) / 2000) : () => makeup;
  const output = channels.map(() => new Float32Array(length));
  if (nectar) {
    // the law of kit 38 (nectarGains); the knee is 5.5 dB unless the block writes one
    signal?.throwIfAborted();
    const whole = (x) => step16(x * 32768);
    const key = keyAudio ? keyLevels(keyAudio, params.keyFilter, length) : null;
    const detect = key
      ? [(i) => key[i]]
      : channels.map((channel) => (i) => whole(channel[i]));
    const limitDb = (i) => 20 * log(Math.max(1, limits[i]) / 32768) / log(10);
    const kneeDb = kneeCurve ? kneeAt : word(params.knee) === '' ? NECTAR.kneeDb : knee;
    const gains = nectarGains(detect, length, limits ? limitDb : () => thresholdDb, ratioAt, attackAt, releaseAt, kneeDb, rate);
    for (let i = 0; i < length; i++) {
      if ((i & 0xffff) === 0) { signal?.throwIfAborted(); await pause(); }
      const m = makeupAt(i);
      for (let c = 0; c < channels.length; c++) output[c][i] = (floatAll() ? whole(channels[c][i]) * gains[i] * m : roundHalfEven(whole(channels[c][i]) * gains[i] * m)) / 32768;
    }
    return { sampleRate: rate, channels: output };
  }
  let up = followCoefficient(attackMs, rate), down = followCoefficient(releaseMs, rate), lastAttack = attackMs, lastRelease = releaseMs;
  const key = keyAudio ? keyLevels(keyAudio, params.keyFilter, length) : null;
  let follow = 0;
  for (let i = 0; i < length; i++) {
    const a = attackAt(i), r = releaseAt(i);
    if (a !== lastAttack) { lastAttack = a; up = followCoefficient(a, rate); }
    if (r !== lastRelease) { lastRelease = r; down = followCoefficient(r, rate); }
    if ((i & 0xffff) === 0) { signal?.throwIfAborted(); await pause(); }
    let level = 0;
    if (key) level = key[i] / 32768;
    else {
      for (const channel of channels) {
        const x = channel[i];
        level = Math.max(level, Math.abs(x));
      }
    }
    follow += (level - follow) * (level > follow ? up : down);
    let gain = 1;
    const limitDb = limits ? 20 * log(Math.max(1, limits[i]) / 32768) / log(10) : thresholdDb;
    if (follow > 1e-12) {
      const levelDb = 20 * log(follow) / log(10);
      const ratioNow = ratioAt(i);
      if (db) gain = exp10(-reductionDb(levelDb - limitDb, ratioNow, kneeAt(i)) / 20);
      else if (levelDb > limitDb) {
        const env = follow, limit = exp10(limitDb / 20);
        gain = (limit + (env - limit) / ratioNow) / env;
      }
    }
    const m = makeupAt(i);
    for (let c = 0; c < channels.length; c++) output[c][i] = (floatAll() ? channels[c][i] * 32768 * gain * m : roundHalfEven(channels[c][i] * 32768 * gain * m)) / 32768;
  }
  return { sampleRate: rate, channels: output };
}
