// The data behind "Migrate to ample 3" (twin of FloatMigrationReport.cs).
import { TAKE_TABLE, makesFloat } from './take-precision.mjs';

/** One row per block type of the song: { type, count, float, reason }. */
export function migrationTable(blockTypes) {
  const counts = new Map();
  for (const type of blockTypes) counts.set(type, (counts.get(type) || 0) + 1);
  return [...counts.keys()].sort().map((type) => {
    const float = makesFloat(type, true, 'all');
    return { type, count: counts.get(type), float, reason: float ? '' : TAKE_TABLE[type] ? 'integer core (16-bit output)' : 'no entry in the precision table' };
  });
}

// sample-math-ok: a level in the migration report, never a sample
const db = (x) => (x <= 0 ? -Infinity : 20 * Math.log10(x));

/** Peak and RMS (dBFS) of the difference of two stereo renders over their common length. */
export function compareRenders(oldL, oldR, newL, newR) {
  const frames = Math.min(oldL.length, oldR.length, newL.length, newR.length);
  let peak = 0, sum = 0;
  for (let i = 0; i < frames; i++) {
    const a = newL[i] - oldL[i], b = newR[i] - oldR[i];
    peak = Math.max(peak, Math.abs(a), Math.abs(b)); sum += a * a + b * b;
  }
  return { peakDb: db(peak), rmsDb: db(frames ? Math.sqrt(sum / (2 * frames)) : 0), frames };
}
