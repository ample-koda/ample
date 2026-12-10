// An automated pan (pan auto(...), lfo(...), env(...)) for the Fuse chain, as the server renders it (Effects.cs Panner, Automation.cs ParseSamples / CurveAt, PanTable): every point is a pair
// of gains from the pan table, the gains are joined by straight lines (in the gain, not in the pan position), a stereo sound is balanced (both gains over the centre gain, at most 1),
// the time is counted from the start of the song, the take from bar `firstBar`. lfo(period, low, high) is a triangle written out as points half a period apart, starting at `low`
// (bar 1, bar 1 + period/2, ... up to bar 257). All of it is integer on the server (Q15 gains, truncating division); here the same arithmetic, so the live pan follows the render.
import { splitShape, parseShape, expandShape } from './automation-shapes.mjs';
import { hundredths, roundEven } from './fixed-math.mjs';
const RANGE = 32, isqrt = (value) => Math.floor(Math.sqrt(value));
const TABLE_LEFT = Array.from({ length: 2 * RANGE + 1 }, (_, i) => isqrt((2 * RANGE - i) * 2 ** 24)), TABLE_RIGHT = Array.from({ length: 2 * RANGE + 1 }, (_, i) => isqrt(i * 2 ** 24));   // sqrt(t / 64) * 32768
const clampPan = (v) => Math.max(-RANGE, Math.min(RANGE, v));
/** The Q15 gains of one pan position for a stereo sound (the far side quieter, the near side left alone) or a mono one (the power split). */
export function panGainsQ15(pan, stereo = true) {
  // between two positions the gain is interpolated, as PanTable.LeftGainCenti does
  const at = Math.round(clampPan(pan) * 100) + RANGE * 100, low = Math.floor(at / 100), part = at % 100;
  const between = (table) => (part ? table[low] + Math.trunc((table[low + 1] - table[low]) * part / 100) : table[low]);
  const l = between(TABLE_LEFT), r = between(TABLE_RIGHT);
  return stereo ? { left: Math.min(32768, Math.trunc(l * 32768 / TABLE_LEFT[RANGE])), right: Math.min(32768, Math.trunc(r * 32768 / TABLE_RIGHT[RANGE])) } : { left: l, right: r };
}

const wholeNumber = (text, signed) => ((signed ? /^[+-]?[0-9]+$/ : /^[0-9]+$/).test(text) ? Number(text) : null);

/** The points [{ sample, value }] of an automation text, or null when it is not one the server reads (a control binding, a fade, a malformed text, a text that is not whole numbers). */
export function panPoints(text, samplesPerBar, rate, decibels = false) {
  if (Array.isArray(text)) return text.length ? text : null;   // the points of a control (clientside-control-curves.mjs connectedPoints)
  const t = String(text ?? '').trim(), call = /^(auto|lfo|env)\((.*)\)$/s.exec(t);
  if (!call) return null;
  const parts = call[2].split(',').map((p) => p.trim()).filter((p) => p !== '');
  // a level keeps two decimals, rounded half away from zero as the engine's decimal Point (-1.005 is -1.01); a pan stays a whole number
  const level = (text) => (/^[+-]?(\d+(?:\.\d*)?|\.\d+)$/.test(text) ? hundredths(text, 0) / 100 : null);
  const value = (p) => { const text = p.replace(/dB/g, '').trim(); return decibels ? level(text) : wholeNumber(text, true); };
  if (call[1] === 'auto') {
    const points = [];
    for (const part of parts) {
      const colon = part.indexOf(':');
      if (colon <= 0) return null;
      let position = part.slice(0, colon).trim(); const seconds = /s$/i.test(position);
      if (seconds) position = position.slice(0, -1).trim();
      const { value: valueText, shape: words } = splitShape(part.slice(colon + 1));
      const at = /^[+-]?(\d+(?:\.\d*)?|\.\d+)(e[+-]?\d+)?$/i.test(position) ? Number(position) : NaN, v = value(valueText), parsed = parseShape(words);
      if (!Number.isFinite(at) || at < 0 || (!seconds && at < 1) || v === null || parsed.error) return null;
      // Math.Round of the engine: half to even (1.5 bars of an odd bar length)
      points.push({ sample: seconds ? roundEven(at * rate) : roundEven((at - 1) * samplesPerBar), value: v, shape: parsed.shape });
    }
    if (!points.length) return null;
    points.sort((a, b) => a.sample - b.sample);
    // the shape of a point is the way to the next one: extra points between them (none for a straight line, so a text without shapes is as before)
    const out = [];
    points.forEach((p, i) => {
      out.push({ sample: p.sample, value: p.value });
      if (i + 1 < points.length && p.shape.kind !== 'linear') {
        // a level keeps hundredths on the server: the shape is worked out in them and handed back as the decimal
        const k = decibels ? 100 : 1;
        out.push(...expandShape(p.sample, Math.round(p.value * k), points[i + 1].sample, Math.round(points[i + 1].value * k), p.shape).map((e) => ({ sample: e.sample, value: e.value / k })));
      }
    });
    return out;
  }
  if (call[1] === 'lfo') {
    if (parts.length !== 3) return null;
    const period = wholeNumber(parts[0], false), low = value(parts[1]), high = value(parts[2]);
    if (period === null || period < 2 || period % 2 !== 0 || low === null || high === null) return null;
    const points = [];
    for (let bar = 1, n = 0; bar <= 257; bar += period / 2, n++) points.push({ sample: (bar - 1) * samplesPerBar, value: n % 2 === 0 ? low : high });
    return points;
  }
  if (parts.length !== 6) return null;
  const n = parts.map((p, i) => (i < 4 ? wholeNumber(p.replace(/dB/g, '').trim(), false) : value(p)));
  if (n.some((x) => x === null) || n[0] < 1 || n[1] < 1 || n[3] < 1) return null;
  const rise = n[0] + n[1], hold = rise + n[2], fall = hold + n[3], bars = [[n[0], n[4]], [rise, n[5]]];
  if (hold > rise) bars.push([hold, n[5]]);
  bars.push([fall, n[4]]);
  return bars.map(([bar, v]) => ({ sample: (bar - 1) * samplesPerBar, value: v }));
}

/** The gain (0..1, Q15 / 32768) of one side at sample `i` of the take: a function that is cheap when called in order. side: 'left' or 'right'. */
export function panCurve(points, firstBar, samplesPerBar, side, stereo = true) {
  const gains = points.map((p) => panGainsQ15(p.value, stereo)[side]);
  let segment = 0;
  return (i) => {
    const absolute = (firstBar - 1) * samplesPerBar + i;
    if (segment > 0 && absolute < points[segment].sample) segment = 0;
    while (segment + 1 < points.length && absolute >= points[segment + 1].sample) segment++;
    if (absolute < points[0].sample || segment + 1 >= points.length) return (absolute < points[0].sample ? gains[0] : gains[gains.length - 1]) / 32768;
    const from = points[segment].sample, to = points[segment + 1].sample;
    return (gains[segment] + Math.trunc((gains[segment + 1] - gains[segment]) * (absolute - from) / Math.max(1, to - from))) / 32768;
  };
}
