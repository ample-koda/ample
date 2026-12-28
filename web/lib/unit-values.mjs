// A number written with a prefixed unit of the declared one, read in the declared unit (twin of Ample.Language.UnitValues.Normalize; the corpus is spec-tests/units/cases.json).
const NUMBER = /^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)$/;
const SHAPES = new Set(['linear', 'hold', 'exp', 's', 'sine', 'square', 'saw', 'pulse', 'stairs']);
const FACTOR = { 'khz>Hz': 1000, 's>ms': 1000, 'ms>s': 0.001 };

/** The value in the declared unit: "1 kHz" for Hz is "1000 Hz", "0.5 s" for ms is "500 ms"; the points of auto(...) lose their prefixed unit; anything else stays. */
export function normalizeUnit(value, unit) {
  const text = String(value ?? '');
  if (!unit) return text;
  const trimmed = text.trim().replace(/^"|"$/g, '').trim();
  if (trimmed.startsWith('auto(') && trimmed.endsWith(')')) {
    let changed = false;
    const points = trimmed.slice(5, -1).split(',').map((p) => {
      const at = p.indexOf(':');
      if (at < 0) return p.trim();
      let fixed = normalizeScalar(p.slice(at + 1), unit, true), shape = '';   // 4:0.5 s of a time is half a second, not a shape
      if (fixed === null) {
        const [written, words] = splitShape(p.slice(at + 1));
        [fixed, shape] = [normalizeScalar(written, unit, true), words];
      }
      if (fixed === null) return p.trim();
      changed = true;
      return p.slice(0, at).trim() + ':' + fixed + (shape ? ' ' + shape : '');
    });
    return changed ? 'auto(' + points.join(', ') + ')' : text;
  }
  const scalar = normalizeScalar(trimmed, unit);
  return scalar === null ? text : scalar + ' ' + unit;
}

// the value of a point and the shape words after it (5:25 % exp 40; AutomationShapeHelp.Split)
function splitShape(text) {
  const tokens = text.split(/\s+/).filter(Boolean), at = tokens.findIndex((t) => SHAPES.has(t));
  return at < 0 ? [tokens.join(' '), ''] : [tokens.slice(0, at).join(' '), tokens.slice(at).join(' ')];
}

// the number in the declared unit when the value is a number with a prefixed unit of it, else null
function normalizeScalar(value, unit, point = false) {
  const m = NUMBER.exec(String(value).trim());
  if (!m) return null;
  if (point && (unit === 'Hz' || unit === 'ms' || unit === 's' || unit === '%') && m[2].toLowerCase() === unit.toLowerCase()) return m[1];
  const factor = FACTOR[m[2].toLowerCase() + '>' + unit];
  if (factor === undefined) return null;
  const n = Number(m[1]) * factor;
  return Number.isFinite(n) ? String(Number(n.toFixed(9))) : null;
}

/** The number of a value in the declared unit (1000 for "1 kHz" and unit Hz); `fallback` when it is not a number. */
export function unitNumber(value, unit, fallback) {
  const text = normalizeUnit(value, unit).trim().replace(/^"|"$/g, '');
  const n = Number.parseFloat(text);
  return Number.isFinite(n) ? n : fallback;
}
