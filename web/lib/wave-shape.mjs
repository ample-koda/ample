// The shape of a waveform for drawing (the "FL" look of every waveform in the app): the min/max pairs of a take reduced to one
// pair per pixel column, and the colour of a block. Pure functions, so the node tests can check them without a canvas.

/**
 * One min/max pair per column for `width` columns over the part `from`..`to` (fractions of the take) of `pairs`
 * (the flat [min0, max0, min1, max1, ...] list of the peaks route). A column that covers several buckets takes the lowest
 * min and the highest max of them, so a narrow canvas never drops a loud moment; a column narrower than a bucket reads
 * the bucket it lies in, and a column before the start or after the end of the take is silence.
 * @param {ArrayLike<number>} pairs
 * @param {number} width
 * @param {number} [from]
 * @param {number} [to]
 * @returns {Float32Array} [lo0, hi0, lo1, hi1, ...], values -1..1
 */
export function waveColumns(pairs, width, from = 0, to = 1) {
  const n = Math.floor((pairs?.length || 0) / 2), w = Math.max(0, Math.floor(width));
  const out = new Float32Array(w * 2);
  if (!n || !w || !(to > from)) return out;
  const start = from * n, span = (to - from) * n;   // a part before 0 or after 1 of the take is silence (a clip longer than its take)
  for (let x = 0; x < w; x++) {
    const a = start + (x / w) * span, b = start + ((x + 1) / w) * span;
    if (b <= 0 || a >= n) continue;
    let i = Math.min(n - 1, Math.max(0, Math.floor(a)));
    const end = Math.min(n, Math.max(i + 1, Math.ceil(b)));
    let lo = 1, hi = -1;
    for (; i < end; i++) {
      const l = Number(pairs[i * 2]), h = Number(pairs[i * 2 + 1]);
      if (l < lo) lo = l;
      if (h > hi) hi = h;
    }
    out[x * 2] = Math.max(-1, Math.min(lo, 0));
    out[x * 2 + 1] = Math.min(1, Math.max(hi, 0));
  }
  return out;
}

/** The hue (0-359) of a block, the same for the same name on every page and every run (FNV-1a), as FL gives each channel its colour. */
export function blockHue(name) {
  let h = 0x811c9dc5;
  for (const ch of String(name ?? '')) { h ^= ch.codePointAt(0); h = Math.imul(h, 0x01000193) >>> 0; }
  return h % 360;
}

/** The waveform colours of a block: the body, a lighter edge and a dark clip ground, as CSS colours. */
export function blockColors(name) {
  const hue = blockHue(name);
  return { body: `hsl(${hue} 70% 58%)`, edge: `hsl(${hue} 85% 78%)`, ground: `hsl(${hue} 35% 16%)` };
}

/** The same colours on a light page: a pale ground of the hue, and a wave dark enough to see on it. */
export function blockColorsOnLight(name) {
  const hue = blockHue(name);
  return { body: `hsl(${hue} 60% 42%)`, edge: `hsl(${hue} 70% 30%)`, ground: `hsl(${hue} 45% 88%)` };
}

/** The peak list out of what the peaks route or `peaksOf` gives: the flat pair list, or the object that holds it. */
export const pairsOf = (peaks) => (Array.isArray(peaks) || ArrayBuffer.isView(peaks) ? peaks : Array.isArray(peaks?.peaks) ? peaks.peaks : []);

// The waveform of a card of the board (View > Waveform style): the twin of src/Ample.Serendipity/BlockWaves.cs.

/** The loudest part of each of `count` steps over the pairs [min, max, ...], with the loudest step as 1; silence gives zeros. */
export function waveLevels(pairs, count) {
  const columns = pairs.length / 2, levels = new Array(count).fill(0);
  let most = 0;
  for (let i = 0; i < count; i++) {
    const from = Math.floor((i * columns) / count), to = Math.max(from + 1, Math.floor(((i + 1) * columns) / count));
    for (let c = from; c < to; c++) levels[i] = Math.max(levels[i], Math.abs(pairs[c * 2]), Math.abs(pairs[(c * 2) + 1]));
    most = Math.max(most, levels[i]);
  }
  return most < 0.0005 ? levels.fill(0) : levels.map((level) => level / most);
}

const STEPS = { head: 4, hills: 3, leds: 8 };

// a half goes to the even number, as Math.Round of .NET does
const rounded = (value) => (value % 1 === 0.5 ? 2 * Math.round(value / 2) : Math.round(value));

/** What to fill in an area of width x height: { polygon: [[x, y]...] } for hills, else { boxes: [[x, y, width, height]...] }. */
export function blockWaveShape(style, pairs, width, height) {
  const side = 4, foot = 3, high = height - foot - 3, wide = width - (2 * side), floor = height - foot;
  if (high <= 0 || wide <= 0 || !pairs.length) return { boxes: [] };
  const step = STEPS[style] ?? 6, count = Math.floor(wide / step), levels = waveLevels(pairs, count);
  if (style === 'hills') {
    const tops = levels.map((level, i) => [side + ((i + 0.5) * step), floor - (level * high)]);
    return { polygon: [[side, floor], ...tops, [side + (count * step), floor]] };
  }
  const boxes = [];
  levels.forEach((level, i) => {
    const x = side + (i * step);
    if (style === 'leds') {
      const lit = rounded(level * Math.floor(high / 7));
      for (let row = 0; row < lit; row++) boxes.push([x, floor - (row * 7) - 4, step - 2, 4]);
    } else if (level > 0) {
      const tall = Math.max(1, level * high);
      boxes.push([x, floor - tall, step - 2, tall]);
    }
  });
  return { boxes };
}
