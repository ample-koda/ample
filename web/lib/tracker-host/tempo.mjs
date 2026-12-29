// The tempo of a module next to that of a song: the twin of src/Ample.Audio/Tracker/TrackerTempo.cs, in BigInt so that both find the same fraction.
import { rational } from '../tracker/model/rational.mjs';
import { TempoMode } from '../tracker/model/profile.mjs';

/** Ten-thousandths in one bpm. */
export const TEMPO_UNIT = 10_000;
const MOST = 2147483647n;

/** The bpm of a row in ten-thousandths, as [numerator, denominator]. */
export function bpmOf(mode, tempo, speed, rowsPerBeat) {
  const rows = BigInt(Math.max(1, rowsPerBeat)) * BigInt(Math.max(1, speed));
  if (mode === TempoMode.Modern) return [BigInt(tempo), 1n];
  return [(mode === TempoMode.Alternative ? 60n : 24n) * BigInt(tempo), rows];
}

/** A bpm to show, at most two decimals. */
export function showBpm(numerator, denominator) {
  const half = denominator * 100n, hundredths = Number(((2n * numerator) + half) / (2n * half));
  const whole = String(Math.trunc(hundredths / 100)), rest = hundredths % 100;
  return rest === 0 ? whole : `${whole}.${String(rest).padStart(2, '0').replace(/0$/, '')}`;
}

const gcd = (a, b) => { while (b !== 0n) [a, b] = [b, a % b]; return a; };

/** The fraction as the core takes it: lowest terms, and when a part is over 2^31 - 1 the last step of its continued fraction that fits. */
export function fitRational(numerator, denominator) {
  const common = gcd(numerator, denominator);
  let a = numerator / common, b = denominator / common;
  if (a <= MOST && b <= MOST) return rational(Number(a), Number(b));
  let h = 1n, k = 0n, before = 0n, under = 1n;
  while (b !== 0n) {
    const part = a / b, nextH = part * h + before, nextK = part * k + under;
    if (nextH > MOST || nextK > MOST) break;
    [before, h, under, k] = [h, nextH, k, nextK];
    [a, b] = [b, a % b];
  }
  return h < 1n || k < 1n ? rational(1, 1) : rational(Number(h), Number(k));
}

/** Whether the core takes this factor: a quarter to four times. */
export const factorInRange = (numerator, denominator) => 4n * numerator >= denominator && numerator <= 4n * denominator;

/**
 * How many bars a number of frames from the start of the block needs, at least 1 (BlockClock.BarsFor). A bar is rounded down to whole frames, so music of exactly two
 * bars can be a frame longer than two of those: that is no third bar. song: the SongClock of the block when the song has later tempos or meters.
 */
export function barsFor(frames, { samplesPerBar, song = null }) {
  if (song) return frames <= 0 ? 1 : song.barAt(frames - 1);
  const bars = Math.trunc(frames / samplesPerBar), over = frames - bars * samplesPerBar;
  return Math.max(1, over === 0 || (bars > 0 && over <= bars && over <= samplesPerBar / 1000) ? bars : bars + 1);
}
