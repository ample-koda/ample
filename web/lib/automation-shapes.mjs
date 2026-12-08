// The segment shapes of auto(...) (plan ID13): the way from a point to the next, written after the value of the point it starts at,
//   auto(1:0 exp 40, 3:100 hold, 4:20 s, 5:80 sine 4, 7:0 pulse 4 25)
// Twin of AutomationShapes.cs: the same 16 bit fixed point arithmetic, so the browser makes the same samples as the server (web/lib/test/automation-shapes.test.mjs).
// @ample:automation-shapes

export const SHAPE_WORDS = ['linear', 'hold', 'exp', 's', 'sine', 'square', 'saw', 'pulse', 'stairs'];
export const LINEAR = { kind: 'linear', count: 1, amount: 0 };
const ONE = 65536, MAX_EXTRA = 200000;
const idiv = (a, b) => Math.trunc(a / b);

/** Splits the text after a colon into the value text and the shape words (`-6.5 dB exp 40` gives `-6.5 dB` and `exp 40`). */
export function splitShape(text) {
  const tokens = String(text ?? '').split(/\s+/).filter(Boolean);
  const at = tokens.findIndex((t) => SHAPE_WORDS.includes(t));
  return { value: (at < 0 ? tokens : tokens.slice(0, at)).join(' '), shape: at < 0 ? '' : tokens.slice(at).join(' ') };
}

const read = (t, index, fallback, min, max, what, words) => {
  if (index >= t.length) return { n: fallback };
  const text = t[index].replace(/%+$/, '');
  const n = /^[+-]?\d+$/.test(text) ? Number(text) : NaN;
  return n >= min && n <= max ? { n } : { error: `The ${what} of '${words}' must be a whole number from ${min} to ${max}.` };
};

/** Reads the shape words: `{ shape }` or `{ error }`; no words is a straight line. */
export function parseShape(words) {
  const t = String(words ?? '').split(/\s+/).filter(Boolean);
  if (!t.length) return { shape: LINEAR };
  const num = (index, fallback, min, max, what) => read(t, index, fallback, min, max, what, words);
  switch (t[0]) {
    case 'linear': case 'hold':
      return t.length > 1 ? { error: `'${t[0]}' takes nothing after it ('${words}').` } : { shape: t[0] === 'hold' ? { kind: 'hold', count: 1, amount: 0 } : LINEAR };
    case 'exp': case 's': {
      if (t.length > 2) return { error: `'${t[0]}' takes one tension at most ('${words}').` };
      const r = num(1, t[0] === 'exp' ? 50 : 0, -100, 100, 'tension');
      return r.error ? r : { shape: { kind: t[0], count: 1, amount: r.n } };
    }
    case 'sine': case 'saw': case 'square': {
      if (t.length > 2) return { error: `'${t[0]}' takes a count only ('${words}').` };
      const r = num(1, 1, 1, 256, 'count');
      return r.error ? r : { shape: { kind: t[0], count: r.n, amount: 0 } };
    }
    case 'pulse': {
      if (t.length > 3) return { error: `'pulse' takes a count and a width ('${words}').` };
      const c = num(1, 1, 1, 256, 'count');
      if (c.error) return c;
      const w = num(2, 25, 1, 99, 'width');
      return w.error ? w : { shape: { kind: 'pulse', count: c.n, amount: w.n } };
    }
    case 'stairs': {
      if (t.length > 2) return { error: `'stairs' takes a number of steps only ('${words}').` };
      const r = num(1, 4, 2, 256, 'steps');
      return r.error ? r : { shape: { kind: 'stairs', count: r.n, amount: 0 } };
    }
    default:
      return { error: `'${t[0]}' is not a segment shape (${SHAPE_WORDS.join(', ')}).` };
  }
}

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
// Schlick's bias: x / ((1 / b - 2) * (1 - x) + 1); b = 0.5 is the straight line
const bias = (x, b) => {
  const k = idiv(ONE * ONE, b) - 2 * ONE, denominator = idiv(k * (ONE - x), ONE) + ONE;
  return clamp(idiv(x * ONE, denominator), 0, ONE);
};

/** The share (0..65536) of an exponential segment at a position (0..65536): a positive tension starts slowly, a negative one quickly, 0 is straight. */
export const expShare = (x, tension) => bias(x, clamp(idiv((100 - tension) * ONE, 200), 655, 64881));

/** The share of an S-curve: slow at both ends, fast in the middle; a positive tension steepens the middle, a negative one flattens it towards a straight line. */
export function sShare(x, tension) {
  const permille = tension <= 0 ? 350 + idiv(-tension * 150, 100) : 350 - idiv(tension * 330, 100);
  const b = idiv(permille * ONE, 1000);
  return x < ONE / 2 ? idiv(bias(2 * x, b), 2) : ONE - idiv(bias(2 * (ONE - x), b), 2);
}

const sineShare = (phase) => {
  const u = phase < ONE / 2 ? 2 * phase : 2 * (ONE - phase);
  return clamp(idiv(idiv(u * u, ONE) * (3 * ONE - 2 * u), ONE), 0, ONE);
};

/** The points that go between the two points of a segment (strictly between the samples) so that straight lines through all of them follow the shape. */
export function expandShape(from, fromValue, to, toValue, shape) {
  const list = [], span = to - from;
  if (!shape || shape.kind === 'linear' || span < 2 || fromValue === toValue) return list;
  const at = (share) => fromValue + idiv((toValue - fromValue) * share, ONE);
  const time = (numerator, denominator) => from + idiv(span * numerator, denominator);
  const add = (sample, value) => {
    if (sample <= from || sample >= to) return;
    if (list.length && sample <= list[list.length - 1].sample) return;
    list.push({ sample, value });
  };
  const step = (sample, value) => {
    if (sample - 1 > from) add(sample - 1, list.length ? list[list.length - 1].value : fromValue);
    add(sample, value);
  };
  switch (shape.kind) {
    case 'hold': add(to - 1, fromValue); break;
    case 'exp': case 's':
      for (let k = 1; k < 64; k++) add(time(k, 64), at(shape.kind === 'exp' ? expShare(idiv(k * ONE, 64), shape.amount) : sShare(idiv(k * ONE, 64), shape.amount)));
      break;
    case 'sine': {
      const per = 32, total = shape.count * per;
      for (let k = 1; k < total; k++) add(time(k, total), at(sineShare(idiv((k % per) * ONE, per))));
      add(to - 1, fromValue);
      break;
    }
    case 'saw':
      for (let c = 0; c < shape.count; c++) {
        if (c > 0) step(time(c, shape.count), fromValue);
        add(time(c + 1, shape.count) - 1, toValue);
      }
      break;
    case 'square': case 'pulse': {
      const low = shape.kind === 'square' ? 50 : 100 - shape.amount;
      for (let c = 0; c < shape.count; c++) {
        if (c > 0) step(time(c, shape.count), fromValue);
        step(time(c * 100 + low, shape.count * 100), toValue);
      }
      add(to - 1, toValue);
      break;
    }
    case 'stairs':
      for (let k = 1; k < shape.count; k++) step(time(k, shape.count), at(idiv(k * ONE, shape.count - 1)));
      add(to - 1, toValue);
      break;
    default: break;
  }
  if (list.length > MAX_EXTRA) throw new Error('A segment shape makes too many points.');
  return list;
}
