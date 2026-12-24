// Draws what a device screen shows on a canvas of any size (M25); every place follows from the size.
// The twin of ScreenPainter (src/Ample.Serendipity/Screens/ScreenPainter.cs); both are held to spec-tests/twins/device-screens.json.
import { around } from './pixel-canvas.mjs';
import { SIZE, capital, drawText, shape, textWidth } from './pixel-font.mjs';
import { curveAt, log2 } from './device-curves.mjs';

/** How long the logo moves, in milliseconds. */
export const SPLASH_MOVES = 700;
export const MOST_BARS = 8, MOST_CELLS = 16;
/**
 * Everything a screen can show: kind ('blank', 'splash', 'rest', 'knob', 'bars', 'count', 'record', 'transport', 'drums', 'perform', 'place' or 'message'), since (ms), title, name, value,
 * norm, tempo, beat (from the start of the song), beatsPerBar, left and right (levels, 1 is full), playing, count, length (beats), bars (0 to 1), marked, lit (a bit per cell), cells, curve.
 */
export const screenModel = (values = {}) => ({
  kind: 'blank', since: 0, title: '', name: '', value: '', norm: 0, tempo: 120, beat: 0, beatsPerBar: 4, left: 0, right: 0, playing: false, count: 0, length: 0,
  bars: [], marked: -1, lit: 0, cells: [], curve: { kind: 'none', values: [], mark: -1 }, fresh: 0, over: 0, ...values,
});

const { small, medium, large, huge } = SIZE, HEADER = 17, FOOT = 12, EDGE = 2, TOP = 4, MOST_KEPT = 256;
// the logo of web/assets/logo/ample-logo.svg as lines, in its own units (560 wide): the letters, one group each
const LETTERS = [
  [[26, 138, 64, 36, 102, 138]],
  [[136, 138, 136, 36, 178, 102, 220, 36, 220, 138]],
  [[254, 138, 254, 36, 286, 36, 304, 44, 312, 62, 304, 80, 286, 88, 254, 88]],
  [[342, 36, 342, 138, 398, 138]],
  [[478, 36, 436, 36, 436, 138, 478, 138], [436, 87, 468, 87]],
];
const WAVE = [38, 106, 46, 90, 52, 104, 58, 118, 64, 104, 70, 90, 76, 104, 82, 118, 90, 102], FLAG = [519, 42, 519, 12, 529, 18, 534, 28];

const clamp = (value, low, high) => Math.max(low, Math.min(high, value));
const whole = (value) => Math.floor(value + 0.5), half = (value) => Math.trunc(value / 2);
const number = (value) => String(clamp(Math.trunc(value), 0, 9999));
const gapOf = (size) => (size === huge ? 4 : size === large ? 2 : 1);

const shaped = new Map(), wrapped = new Map();
function keep(map, key, make) {
  let made = map.get(key);
  if (made === undefined) { if (map.size >= MOST_KEPT) map.clear(); made = make(); map.set(key, made); }
  return made;
}
const shapeOf = (text) => keep(shaped, text, () => shape(text));
const widthOf = (text, size) => textWidth(shapeOf(text), size);

function wrap(text, most) {
  return keep(wrapped, `${most}\n${text}`, () => {
    const lines = [];
    for (const word of text.slice(0, 200).split(' ').filter(Boolean)) {
      if (lines.length && textWidth(shape(`${lines.at(-1)} ${word}`), medium) <= most) lines[lines.length - 1] += ` ${word}`;
      else lines.push(word);
    }
    return lines;
  });
}

// EDGE: the pixels beside a text; TOP: the first line of capitals, so an accent on it is whole and off the edge
/** Whether the picture changes by itself: while the logo moves. */
export const moves = (model, age) => model.kind === 'splash' && age < SPLASH_MOVES;

function painter(canvas) {
  const { width, height } = canvas;
  const put = (x, y, text, size, most = Infinity, on = true) => drawText(canvas, x, y, shapeOf(text), size, most, on);
  const middle = (y, text, size) => put(Math.max(EDGE, half(width - widthOf(text, size))), y, text, size, width - 2 * EDGE);

  const placeOf = (model) => {
    const perBar = Math.max(1, model.beatsPerBar), beats = clamp(model.beat, 0, 1e7), bar = Math.floor(beats / perBar);
    return [Math.min(bar, 9998) + 1, Math.floor(beats - bar * perBar) + 1];
  };
  const placeWidth = ([bar, beat], size) => widthOf(number(bar), size) + widthOf('.', size) + widthOf(number(beat), size) + 2 * gapOf(size);
  function putPlace(x, y, [bar, beat], size) {   // "12.3" for bar 12, beat 3
    let at = x;
    at += put(at, y, number(bar), size) + gapOf(size);
    at += put(at, y, '.', size) + gapOf(size);
    put(at, y, number(beat), size);
  }
  function tempoOf(right, y, tempo, draw) {   // without zeros behind the point: 120, 87.5, 999.99
    const hundredths = whole(clamp(Number.isFinite(tempo) ? tempo : 0, 0, 9999) * 100), first = number(hundredths / 100), part = hundredths % 100;
    const second = number(part % 10 === 0 ? part / 10 : part), zero = part > 0 && part < 10 ? '0' : '';
    let wide = widthOf(first, medium);
    if (part > 0) wide += 1 + widthOf('.', medium) + 1 + (zero ? widthOf(zero, medium) + 1 : 0) + widthOf(second, medium);
    if (!draw) return wide;
    let at = right - wide;
    at += put(at, y, first, medium) + 1;
    if (part === 0) return wide;
    at += put(at, y, '.', medium) + 1;
    if (zero) at += put(at, y, zero, medium) + 1;
    put(at, y, second, medium);
    return wide;
  }
  function head(name, value) {
    const taken = Math.min(widthOf(value, medium), Math.trunc((width * 2) / 3));
    if (value) put(width - taken - EDGE, TOP, value, medium, taken);
    put(EDGE, TOP, name, medium, width - taken - 2 * EDGE - (value ? 6 : 0));
  }
  function meter(level, y, rows) {   // -60 dB to 0 dB
    const db = 6.0206 * log2(Number.isFinite(level) ? Math.max(0, level) : 0), most = width - 2 * EDGE;
    canvas.dither(EDGE, y, most, rows, 3);
    canvas.fill(EDGE, y, whole(clamp((db + 60) / 60, 0, 1) * most), rows);
  }
  const meters = (model) => { meter(model.left, height - 10, 4); meter(model.right, height - 5, 4); };

  function rest(model) {
    const room = height - HEADER - FOOT, centre = HEADER + half(room), place = placeOf(model);
    put(EDGE, TOP, model.name, medium, width - 2 * EDGE);
    const most = width - 2 * EDGE - Math.max(tempoOf(0, 0, model.tempo, false), widthOf('BPM', small)) - 8;
    const size = room >= 28 && placeWidth(place, huge) <= most ? huge : placeWidth(place, large) <= most ? large : medium;
    putPlace(EDGE, centre - half(capital(size)), place, size);
    tempoOf(width - EDGE, centre - 11, model.tempo, true);
    put(width - EDGE - widthOf('BPM', small), centre + 4, 'BPM', small);
    if (model.playing) { meters(model); return; }
    if (model.title) { put(EDGE, height - 9, model.title, small, width - 2 * EDGE); return; }   // the own sound of the keys
    for (let x = EDGE; x < width - EDGE; x++) canvas.fill(x, height - 6 - around(x * 9, 3), 1, 2);   // the wave of the logo
  }
  function curve(model) {
    head(model.name, model.value);
    const rows = height - HEADER - 3, bottom = height - 1;
    let before = 0;
    if (model.curve.kind === 'eq') for (let x = 0; x < width; x += 4) canvas.set(x, bottom - half(rows));
    for (let x = 0; x < width; x++) {
      const y = bottom - whole(curveAt(model.curve, x / (width - 1)) * rows);
      canvas.dither(x, y, 1, bottom - y + 1, 4);
      canvas.line(x === 0 ? 0 : x - 1, x === 0 ? y : before, x, y, 2);
      before = y;
    }
    if (model.curve.mark < 0) return;
    const mark = whole(clamp(model.curve.mark, 0, 1) * (width - 1));
    for (let y = bottom - rows; y <= bottom; y += 3) canvas.fill(mark, y, 1, 2);
  }
  function knob(model) {
    if (model.curve.kind !== 'none') { curve(model); return; }
    const top = 29;   // below two lines of text
    put(EDGE, TOP, model.title, small, width - 2 * EDGE);
    put(EDGE, 16, model.name, medium, width - 2 * EDGE);
    const radius = Math.max(4, Math.min(Math.trunc(((height - top - 5) * 10) / 17), Math.trunc(width / 6))), x = radius + 4, y = top + 2 + radius;
    const to = -135 + whole(clamp(model.norm, 0, 1) * 270);
    canvas.arc(x, y, radius, 1, -135, 135);
    canvas.arc(x, y, radius, 3, -135, to);
    canvas.line(x, y, x + around(to, radius - 5), y - around(to + 90, radius - 5), 3);
    const left = 2 * radius + 12, most = width - left - EDGE, size = widthOf(model.value, large) <= most ? large : medium;   // a long word is shortened, not made too small to read
    put(left, y - half(capital(size)), model.value, size, most);
  }
  function bars(model) {
    head(model.name, model.value);
    const step = Math.trunc(width / MOST_BARS), wide = Math.max(3, step - 4), top = HEADER + 1, rows = height - top - 4;
    for (let i = 0; i < MOST_BARS; i++) {
      const x = i * step + half(step - wide);
      if (i >= model.bars.length) { canvas.fill(x + half(wide) - 1, top + rows - 2, 2, 2); continue; }
      const lit = whole(clamp(model.bars[i], 0, 1) * (rows - 2)), from = top + rows - 1 - lit;
      canvas.frame(x, top, wide, rows);
      if (i === model.marked) { canvas.fill(x, from, wide, lit); canvas.fill(x, height - 3, wide, 2); }
      else { canvas.dither(x + 1, from, wide - 2, lit, 8); if (lit > 0) canvas.fill(x, from, wide, 1); }
    }
  }
  function count(model) {
    middle(TOP, 'Count-in', medium);
    const room = height - HEADER - 8, dots = clamp(model.count, 0, 16), x = half(width - (dots * 6 - 2)), size = room >= 28 ? huge : large;
    middle(HEADER + half(room - capital(size)), number(model.count), size);
    for (let i = 0; i < dots; i++) canvas.fill(x + i * 6, height - 6, 4, 4);
  }
  function record(model) {
    const top = 20, room = height - top - FOOT, place = placeOf(model);
    canvas.spot(9, 11, 13);
    put(20, TOP, 'REC', large);
    putPlace(width - EDGE - placeWidth(place, medium), 6, place, medium);
    const played = clamp(Math.floor(model.length / Math.max(1, model.beatsPerBar)), 0, 9998) + 1, size = room >= 28 ? huge : large;
    const y = top + half(room - capital(size)), taken = EDGE + put(EDGE, y, number(played), size) + 6;
    put(taken, y + capital(size) - 10, played === 1 ? 'bar' : 'bars', medium, width - taken - EDGE);
    meters(model);
  }
  function transport(model) {
    const side = 28, left = 6, beside = left + side + 8, top = half(height - side);
    if (model.playing) for (let i = 0; i < side; i++) canvas.fill(left, top + i, Math.min(i, side - 1 - i) * 2 + 2, 1);
    else canvas.fill(left, top + 1, side - 2, side - 2);
    put(beside, top, model.playing ? 'Play' : 'Stop', large);
    putPlace(beside, top + side - 10, placeOf(model), medium);
  }
  function drums(model) {
    put(EDGE, TOP, model.name || 'Drums', medium, width - 2 * EDGE);
    const wide = Math.trunc(width / 8), high = half(height - HEADER);
    for (let i = 0; i < MOST_CELLS; i++) {
      const x = (i % 8) * wide, y = HEADER + Math.trunc(i / 8) * high, lit = (model.lit & (1 << i)) !== 0, name = model.cells[i] ?? '';
      if (lit) canvas.fill(x, y, wide - 1, high - 1); else canvas.frame(x, y, wide - 1, high - 1);
      put(x + half(wide - 1 - widthOf(name, small)), y + half(high - 8), name, small, wide, !lit);
    }
  }
  function panel(left, right, text) {   // a line of small letters above one large text
    const top = 16, line = 16, room = height - top, taken = right ? Math.min(widthOf(right, small), half(width)) : 0;
    if (taken > 0) put(width - taken - EDGE, TOP, right, small, taken);
    put(EDGE, TOP, left, small, width - taken - 2 * EDGE - (taken > 0 ? 4 : 0));
    canvas.fill(0, 14, width, 1);
    if (widthOf(text, large) <= width - 2 * EDGE) { middle(top + half(room - 14) + 1, text, large); return; }
    const lines = wrap(text, width - 2 * EDGE), most = Math.min(lines.length, Math.trunc(room / line)), y = top + half(room - most * line) + 3;
    for (let i = 0; i < most; i++) middle(y + i * line, lines[i], medium);
    if (most < lines.length) canvas.fill(width - 9, height - 2, 8, 1);   // there is more
  }
  const scale = (units) => whole((units * (width - 16)) / 560);
  function stroke(points, size, on, up) {
    for (let i = 0; i + 3 < points.length; i += 2) {
      canvas.line(8 + scale(points[i]), scale(points[i + 1]) + up, 8 + scale(points[i + 2]), scale(points[i + 3]) + up, size, on);
    }
  }
  function splash(model, age) {
    const size = Math.max(3, scale(15)), shown = clamp(Math.trunc(age / 80), 0, LETTERS.length);
    for (let i = 0; i < shown; i++) for (const line of LETTERS[i]) stroke(line, size, true, 0);
    if (shown === LETTERS.length) { stroke(WAVE, size + 3, false, 0); stroke(WAVE, 2, true, 0); }
    if (age >= 450) {
      const up = age < 600 ? -1 : 0;
      canvas.spot(8 + scale(512), scale(44) + up, Math.max(4, scale(18)));
      stroke(FLAG, 1, true, up);
    }
    const gap = Math.max(0, Math.trunc((height - 64) / 4));   // a higher screen has room between the lines
    if (age >= 500 && model.title) middle(height - 32 - 2 * gap, model.title, small);
    if (age < 650) return;
    middle(height - (model.title ? 22 + gap : 27), model.name, medium);   // the message: the biggest of the three
    middle(height - 10, model.value, small);
  }
  const perform = (model) => panel(model.playing ? 'Playing' : 'Waiting', model.title, model.name);
  const place = (model) => panel(model.name, '', model.value), message = (model) => panel(model.name, '!', model.value);
  return { blank() {}, splash, rest, knob, bars, count, record, transport, drums, perform, place, message, middle };
}

/** Draws a screen; what was on the canvas is gone. `age`: how long it is shown already, in milliseconds. */
export function drawScreen(canvas, model, age = 0) {
  canvas.clear();
  painter(canvas)[model.kind](model, age);
}
/** Draws three lines, about as a device shows its own text: its real letters are not known. */
export function drawTextScreen(canvas, title, name, value) {
  canvas.clear();
  const { middle } = painter(canvas), row = Math.trunc(canvas.height / 3);
  middle(Math.max(3, half(row - 7)), title, small);
  middle(row + half(row - 10), name, medium);
  middle(2 * row + half(row - 10), value, medium);
}
