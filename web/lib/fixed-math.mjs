// Small integer rules of the engine that several twins share, in a module without imports (the AudioWorklet of the live synth loads it). @ample:fixed-math
const unquote = (text) => String(text ?? '').trim().replace(/^"+|"+$/g, '').trim();
// FixedAudio's tables are summed in System.Decimal, 28 digits; these are summed in whole numbers of 10^-40 (BigInt), which give the same whole results:
// every one of the 10,801 gains of gainFromCentiDb and the 237 table entries is checked against the build, and the nearest exact value lies 1.4e-5 from a
// rounding edge, far above what either sum can be off. No platform function, so no machine can give other numbers (#2515).
const ONE = 10n ** 40n;
const decimalOf = (text) => { const [whole, fraction = ''] = text.split('.'); return BigInt(whole + fraction.padEnd(40, '0').slice(0, 40)); };
const nearest = (scaled) => Number((scaled + ONE / 2n) / ONE);   // Math.Round(.., AwayFromZero) of a value at or above 0
const STEP = decimalOf('1.1220184543019634355910389464');             // one decibel
const SEMITONE = decimalOf('1.0594630943592952645618252949');
// FixedAudio.ExactGain: the gain of every whole decibel -60..+48, the source of GAINS and of gainFromCentiDb
const EXACT_GAINS = (() => {
  const gains = new Array(109);
  gains[60] = ONE;
  for (let db = 1; db <= 48; db++) gains[60 + db] = gains[59 + db] * STEP / ONE;
  for (let db = 1; db <= 60; db++) gains[60 - db] = gains[61 - db] * ONE / STEP;
  return gains;
})();
const GAINS = EXACT_GAINS.map((g) => nearest(32768n * g));
// FixedAudio.BuildCentiFactors: 10^(i/2000), one hundredth of a decibel as the series of e^(ln 10 / 2000) to its 12th term, raised step by step
const CENTI_FACTORS = (() => {
  const x = decimalOf('2.3025850929940456840179914547') / 2000n;
  let step = ONE, term = ONE;
  for (let n = 1n; n <= 12n; n++) { term = term * x / ONE / n; step += term; }
  const factors = [ONE];
  for (let i = 1; i < 100; i++) factors.push(factors[i - 1] * step / ONE);
  return factors;
})();
// FixedAudio.BuildIncrements(44100): the frequency of every MIDI note from 440 Hz by semitones, as a 32-bit phase step
const INCREMENTS_44100 = (() => {
  const freqs = new Array(128);
  freqs[69] = 440n * ONE;
  for (let n = 70; n < 128; n++) freqs[n] = freqs[n - 1] * SEMITONE / ONE;
  for (let n = 68; n >= 0; n--) freqs[n] = freqs[n + 1] * ONE / SEMITONE;
  return freqs.map((f) => nearest(f * 4294967296n / 44100n));
})();

/** Math.Round of .NET: half to even (Math.round of JS rounds a half up). */
export const roundEven = (x) => { const lower = Math.floor(x), fraction = x - lower; return fraction < 0.5 ? lower : fraction > 0.5 ? lower + 1 : lower % 2 === 0 ? lower : lower + 1; };

/** FixedAudio.Increment: the 32-bit phase step of a MIDI note at a rate. */
export const phaseIncrement = (midi, rate) => Math.floor(INCREMENTS_44100[Math.max(0, Math.min(127, midi))] * 44100 / rate) % 4294967296;

/** Decibels.Hundredths: the leading number of a text in hundredths, rounded half away from zero; the fallback when there is none. */
export function hundredths(text, fallback) {
  const t = unquote(text), m = /^[+-]?(\d+(\.\d*)?|\.\d+)/.exec(t);
  if (!m) return fallback;
  const v = Number(m[0]);
  if (!Number.isFinite(v) || Math.abs(v) >= 1000000) return fallback;
  const x = Math.abs(v) * 100, r = Math.floor(x + 0.5 + 1e-9);
  return v < 0 ? -r : r;
}

// the hundredths of each whole decibel, made the first time a gain of that decibel is asked for (a per-sample curve then reads a table)
const CENTI_GAINS = new Array(109);

/** FixedAudio.GainFromCentiDb: the Q15 gain of hundredths of a decibel, -60..+48 dB (its decimal formula, in whole numbers). */
export function gainFromCentiDb(centiDb) {
  if (!Number.isInteger(centiDb)) throw new TypeError(`gainFromCentiDb takes whole hundredths of a decibel (an int, as FixedAudio), not ${centiDb}`);
  const c = Math.max(-6000, Math.min(4800, centiDb)), part = ((c % 100) + 100) % 100, whole = (c - part) / 100;
  if (part === 0) return GAINS[whole + 60];
  let gains = CENTI_GAINS[whole + 60];
  if (!gains) gains = CENTI_GAINS[whole + 60] = new Int32Array(100).map((_, i) => nearest(32768n * EXACT_GAINS[whole + 60] * CENTI_FACTORS[i] / ONE));
  return gains[part];
}

/** The pitch offset in cents of a note on a slide path [[start, end, pitch]] at a frame (twin of NoteGlide.Cents, integer arithmetic). */
export function glideCents(pitch, frame, path) {
  let previous = pitch;
  for (const [start, end, target] of path) {
    if (frame < start) break;
    if (frame < end) return (previous - pitch) * 100 + Math.trunc((target - previous) * 100 * (frame - start) / Math.max(1, end - start));
    previous = target;
  }
  return (previous - pitch) * 100;
}
