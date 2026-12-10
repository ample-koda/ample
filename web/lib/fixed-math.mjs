// Small integer rules of the engine that several twins share, in a module without imports (the AudioWorklet of the live synth loads it). @ample:fixed-math
const unquote = (text) => String(text ?? '').trim().replace(/^"+|"+$/g, '').trim();
const roundAway = (x) => Math.sign(x) * Math.floor(Math.abs(x) + 0.5);
const STEP = 1.1220184543019634355910389464;
const GAINS = Array.from({ length: 109 }, (_, i) => roundAway(32768 * STEP ** (i - 60)));
// FixedAudio.BuildIncrements(44100): the build sums these in decimal; the doubles give the same whole numbers (every entry checked against the build)
const INCREMENTS_44100 = Array.from({ length: 128 }, (_, n) => roundAway(440 * 2 ** ((n - 69) / 12) * 4294967296 / 44100));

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

/** FixedAudio.GainFromCentiDb: the Q15 gain of hundredths of a decibel, -60..+48 dB. */
export function gainFromCentiDb(centiDb) {
  const c = Math.max(-6000, Math.min(4800, centiDb)), part = ((c % 100) + 100) % 100, whole = (c - part) / 100;
  return part === 0 ? GAINS[whole + 60] : roundAway(32768 * STEP ** whole * 10 ** (part / 2000));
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
