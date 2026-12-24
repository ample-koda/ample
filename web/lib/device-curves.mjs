// The picture of a filter, an equalizer or an envelope, from the values a block has (M25): a sketch that moves the right way, not a measurement of the sound.
// The twin of ScreenCurve (src/Ample.Serendipity/Screens/ScreenCurve.cs); both are held to spec-tests/twins/device-screens.json.

/** From the left edge (20 Hz) to the right edge (20 kHz). */
export const OCTAVES = 10;
const MOST = 24, clamp = (value, low, high) => Math.max(low, Math.min(high, value));

/** Two to a power, close enough for a picture and the same on every machine: whole steps exactly, a parabola between them. */
export function pow2(power) {
  const held = clamp(power, -30, 30), whole = Math.floor(held), part = held - whole;
  let value = 1 + part * (0.6565 + 0.3435 * part);
  for (let i = whole; i > 0; i--) value *= 2;
  for (let i = whole; i < 0; i++) value /= 2;
  return value;
}
/** The logarithm of base two, the way back of pow2; -30 at the least. */
export function log2(value) {
  if (!(value > 0.000000001)) return -30;
  let whole = 0, part = value;
  for (; part >= 2 && whole < 60; whole++) part /= 2;
  for (; part < 1; whole--) part *= 2;
  return whole + (-0.6565 + Math.sqrt(0.6565 * 0.6565 + 4 * 0.3435 * (part - 1))) / (2 * 0.3435);
}
/** The number at the start of a text, or `without`. */
export function leading(text, without) {
  const found = /^[-+]?[0-9.]*/.exec(String(text ?? '').trim())[0].slice(0, 24);
  return /^[-+]?(?:\d+\.?\d*|\.\d+)$/.test(found) ? Number(found) : without;
}

const octave = (hz) => clamp(log2(Math.max(1, hz) / 20), -4, 12);
const TYPES = { lowshelf: 1, highshelf: 2, notch: 3, lowcut: 4, highcut: 5 }, FILTERS = { lowpass: 0, highpass: 1, bandpass: 2, notch: 3 };

/**
 * The curve that the parameter `moving` belongs to: { kind: 'none' | 'filter' | 'eq' | 'envelope', values, mark } with mark 0 to 1 from the left or -1.
 * all: the values of the block, [{ name, norm, text }]. filter: type (0 low, 1 high, 2 band, 3 notch), octaves above 20 Hz, Q. eq: type (0 peak, 1 low shelf, 2 high shelf, 3 notch,
 * 4 low cut, 5 high cut), octaves, dB, Q for each band. envelope: attack, decay, sustain, release, each 0 to 1.
 */
export function findCurve(all, moving) {
  const none = { kind: 'none', values: [], mark: -1 }, of = (name) => all.find((value) => value.name === name), number = (name, without) => leading(of(name)?.text, without);
  if (['attack', 'decay', 'sustain', 'release'].includes(moving)) {
    const parts = ['attack', 'decay', 'sustain', 'release'].map(of);
    if (parts.some((part) => !part)) return none;
    const [attack, decay, , release] = parts.map((part) => part.norm), rise = attack * 0.3, fall = rise + decay * 0.3;
    const mark = moving === 'attack' ? rise : moving === 'decay' ? fall : moving === 'sustain' ? fall + 0.05 : fall + 0.1 + release * 0.3;
    return { kind: 'envelope', values: parts.map((part) => part.norm), mark };
  }
  if (moving.startsWith('band')) {
    const values = [];
    let mark = -1;
    for (let band = 1; band <= MOST / 4; band++) {
      const name = `band${band}_`, hz = of(`${name}hz`);
      if (!hz || of(`${name}enabled`)?.text === 'off') continue;
      const at = octave(leading(hz.text, 1000));
      values.push(TYPES[of(`${name}type`)?.text] ?? 0, at, number(`${name}gain`, 0), Math.max(0.1, number(`${name}q`, 1)));
      if (moving.startsWith(name)) mark = at / OCTAVES;
    }
    return values.length ? { kind: 'eq', values, mark } : none;
  }
  if (['low', 'mid', 'high', 'low_hz', 'high_hz'].includes(moving)) {
    if (!of('low') || !of('mid') || !of('high')) return none;
    const low = octave(number('low_hz', 250)), high = octave(number('high_hz', 3000)), middle = (low + high) / 2;
    const values = [1, low, number('low', 0), 1, 0, middle, number('mid', 0), 1, 2, high, number('high', 0), 1];
    return { kind: 'eq', values, mark: (moving.startsWith('low') ? low : moving === 'mid' ? middle : high) / OCTAVES };
  }
  if (['cutoff', 'resonance', 'type'].includes(moving)) {
    const cutoff = of('cutoff'), type = FILTERS[of('type')?.text ?? 'lowpass'];
    if (!cutoff || type === undefined) return none;   // a type there is no sketch of
    const at = octave(leading(cutoff.text, 1000));
    return { kind: 'filter', values: [type, at, 0.7 + clamp(number('resonance', 0), 0, 100) * 0.09], mark: at / OCTAVES };
  }
  return none;
}

function filterDb([type, middle, q], at) {
  const far = at - middle, square = pow2(2 * far), gap = 1 - square, below = -3.0103 * log2(gap * gap + square / (q * q));
  if (type === 0) return below;
  if (type === 1) return below + 12.0412 * far;
  return type === 2 ? below + 6.0206 * (far - log2(q)) : below + 3.0103 * log2(gap * gap);
}
function eqDb(values, at) {
  let sum = 0;
  for (let i = 0; i + 3 < values.length; i += 4) {
    const type = values[i], far = at - values[i + 1], gain = values[i + 2], broad = far * values[i + 3];
    if (type === 0) sum += gain / (1 + broad * broad);
    else if (type === 1) sum += gain / (1 + pow2(4 * far));
    else if (type === 2) sum += gain / (1 + pow2(-4 * far));
    else if (type === 3) sum += -24 / (1 + 16 * broad * broad);
    else sum += -3.0103 * log2(1 + pow2((type === 4 ? -4 : 4) * far));
  }
  return sum;
}
function envelopeAt([attack, decay, sustain, last], place) {
  const rise = attack * 0.3, fall = decay * 0.3, release = last * 0.3;
  let at = place;
  if (at < rise) return at / rise;
  at -= rise;
  if (at < fall) return 1 - ((1 - sustain) * at) / fall;
  at -= fall;
  if (at < 0.1) return sustain;
  at -= 0.1;
  return at < release ? sustain * (1 - at / release) : 0;
}
/** The height of a curve at a place (0 to 1 from the left): 0 for the bottom to 1 for the top. */
export function curveAt({ kind, values }, place) {
  const height = kind === 'filter' ? (filterDb(values, place * OCTAVES) + 24) / 44 : kind === 'eq' ? (eqDb(values, place * OCTAVES) + 26) / 52
    : kind === 'envelope' ? envelopeAt(values, place) : 0;
  return clamp(height, 0, 1);
}
