// The random curves of the curve block (twin of src/Ample.Audio/Engine/RandomCurves.cs): random(rate, low, high, seed=N) is sample and hold, walk(rate, low, high, step, seed=N)
// wanders. Every value is one addressed draw of the seed model (note-random.mjs), so the same text gives the same curve as the engine.
import { explicitKey, seededStep } from './note-random.mjs';

/** The most values (draws) of a curve; random(...) writes two points per value. */
export const MAX_RANDOM_POINTS = 8192;
const whole = (text) => (/^[+-]?[0-9]+$/.test(text) ? Number(text) : null);

/** Whether the text is random(...) or walk(...). */
export const isRandomCurve = (text) => /^\s*(random|walk)\(.*\)\s*$/s.test(String(text ?? ''));

/** The points [{ sample, value }] of a random curve, or null when the text is malformed (the server then reports AMP5371). */
export function randomCurvePoints(text, samplesPerBar, rate) {
  const t = String(text ?? '').trim(), walk = t.startsWith('walk(');
  if (!isRandomCurve(t)) return null;
  const parts = t.slice(walk ? 5 : 7, -1).split(',').map((p) => p.trim()), numbers = walk ? 4 : 3;
  if (parts.length !== numbers + 1 || !parts[numbers].startsWith('seed=')) return null;
  const seconds = /s$/i.test(parts[0]), rateText = seconds ? parts[0].slice(0, -1).trim() : parts[0];
  const per = /^[+-]?(\d+(?:\.\d*)?|\.\d+)(e[+-]?\d+)?$/i.test(rateText) ? Number(rateText) : NaN;
  if (!(per > 0)) return null;
  const n = parts.slice(1, numbers).map(whole);
  if (n.some((x) => x === null || x < -2147483648 || x > 2147483647)) return null;   // the range of a C# int, as the engine reads them
  const low = n[0], high = n[1], step = walk ? n[2] : 0, seedText = parts[numbers].slice(5);
  if (low > high || step < 0 || !/^[0-9]+$/.test(seedText) || BigInt(seedText) > 9007199254740991n) return null;
  const every = Math.round(seconds ? per * rate : per * samplesPerBar), end = 256 * samplesPerBar;
  if (every < 1 || Math.floor(end / every) + 1 > MAX_RANDOM_POINTS) return null;
  const key = explicitKey(BigInt(seedText)), points = [];
  let value = low + Math.trunc((high - low) / 2);
  for (let k = 0; k * every <= end; k++) {
    if (walk) {
      if (k > 0) value = Math.max(low, Math.min(high, value + seededStep(key, 'curve.walk', k, 2 * step + 1) - step));
      points.push({ sample: k * every, value });
    } else {
      value = low + seededStep(key, 'curve.random', k, high - low + 1);
      points.push({ sample: k * every, value });
      if (every > 1) points.push({ sample: (k + 1) * every - 1, value });
    }
  }
  return points;
}
