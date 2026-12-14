// The ranges of the 1.x compressor, chorus, gate and limiter (a block without sections): AMPLE 0.1.32 cut a value outside them, an ample 2 song refuses it
// (AMP5351), an ample 1 song keeps the cut. Twin of src/Ample.Language/OldRanges.cs (the build reads the same table through AmpleVersions.ForBuild).
import { serverDb } from './server-int.mjs';
import { CURRENT_AMPLE } from './drum-kit-names.mjs';

export const OLD_RANGES = {
  gate: [['attack', 1, 200], ['hold', 0, 1000], ['release', 5, 2000]],
  limiter: [['release', 10, 1000], ['lookahead', 1, 20]],
  compressor: [['ratio', 1, 20], ['attack', 1, 500], ['release', 5, 2000], ['makeup', 0, 12]],
  chorus: [['depth', 1, 15]],
};

const PLAIN = /^(\s*"?)[+-]?\d+(?:\.\d+)?(\s*[A-Za-z%]*"?\s*)$/;

/** The value an ample 1 song played for a plain value outside its range: the nearest limit with the unit that was written; null when it is inside or not plain. */
export function cutOldRange(value, min, max) {
  const text = String(value ?? '');
  const m = PLAIN.exec(text);
  if (!m) return null;
  const v = serverDb(text.trim().replace(/^"|"$/g, '').trim(), min);
  if (v >= min && v <= max) return null;
  return m[1] + String(v < min ? min : max) + m[2];
}

/** The parameters of a block as the build reads them in a song of `version` (OldRanges, AmpleVersions.ForBuild): before ample 2 a 1.x value outside its range is cut. */
export function oldRangeParams(type, params, { sections = false, version = CURRENT_AMPLE } = {}) {
  const ranges = OLD_RANGES[type];
  if (!ranges || sections || version >= 2 || !params || params.enabled === 'off') return params;
  let out = params;
  for (const [name, min, max] of ranges) {
    const cut = typeof params[name] === 'string' ? cutOldRange(params[name], min, max) : null;
    if (cut !== null) out = { ...out, [name]: cut };
  }
  return out;
}
