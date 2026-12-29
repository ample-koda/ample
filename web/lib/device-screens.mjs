// Draws what a device screen shows on a canvas of any size (M25); every place follows from the size.
// The twin of ScreenPainter (src/Ample.Serendipity/Screens/ScreenPainter.cs); both are held to spec-tests/twins/device-screens.json.
import { around } from './pixel-canvas.mjs';
import { SIZE, capital, drawText, drawTextPart, shape, textWidth } from './pixel-font.mjs';
import { marqueeAt } from './marquee.mjs';
import { curveAt, log2 } from './device-curves.mjs';
import { FLAG, LETTERS, SPLASH_MOVES_OF, WAVE, drawSplash } from './device-splashes.mjs';

/** How long the logo moves, in milliseconds. */
export const SPLASH_MOVES = 700;
export const MOST_BARS = 8, MOST_CELLS = 16;
/**
 * Everything a screen can show: kind ('blank', 'splash', 'rest', 'knob', 'bars', 'count', 'record', 'transport', 'drums', 'perform', 'place', 'choice' or 'message'), since (ms), title, name, value,
 * norm, tempo, beat (from the start of the song), beatsPerBar, left and right (levels, 1 is full), playing, count, length (beats), bars (0 to 1), marked, lit (a bit per cell), cells, curve.
 * titleSince, nameSince, valueSince: when that text came on the screen (ms), for one that is too wide; scrolls: whether it moves, else it ends in three dots.
 * look: which splash it is, 'logo' or one of SPLASH_MOVES_OF (device-splashes.mjs); count is which start it is for 'hundredth'.
 * place: the place of a chosen sound in its list; stage: how far the sound of the keys is ('none', 'preparing', 'playable', 'noEffects', 'ready' or 'failed').
 */
export const screenModel = (values = {}) => ({
  kind: 'blank', since: 0, title: '', name: '', value: '', norm: 0, tempo: 120, beat: 0, beatsPerBar: 4, left: 0, right: 0, playing: false, count: 0, length: 0,
  bars: [], marked: -1, lit: 0, cells: [], curve: { kind: 'none', values: [], mark: -1 }, fresh: 0, over: 0,
  titleSince: 0, nameSince: 0, valueSince: 0, scrolls: false, place: '', stage: 'none', look: 'logo', ...values,
});

const { small, medium, large, huge } = SIZE, HEADER = 17, FOOT = 12, EDGE = 2, TOP = 4, MOST_KEPT = 256;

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
/** How many pixels the name of a chosen sound is too wide for a display of 128; 0 or less when it fits. */
export const choiceOver = (name) => textWidth(shape(name), large) - (128 - 2 * EDGE);
const STAGES = { preparing: 'PREPARING', playable: 'PLAYABLE', noEffects: 'PLAYABLE', ready: 'READY', failed: 'FAILED' };

function painter(canvas, scrolls = false, clock = 0) {
  const { width, height } = canvas;
  let next = -1;   // after how many milliseconds the picture changes by itself: 0 for at once (the logo), -1 for never
  const changesIn = (ms) => { if (ms >= 0) next = next < 0 ? ms : Math.min(next, ms); };
  function line(x, y, text, size, room, since) {   // a text in its own window: one that is too wide moves in it from the moment it came, or ends in three dots
    if (room <= 0) return;
    const letters = shapeOf(text), over = textWidth(letters, size) - room;
    if (!scrolls || over <= 0) { drawText(canvas, x, y, letters, size, room); return; }
    const [offset, change] = marqueeAt(over, clock - since);
    changesIn(change);
    drawTextPart(canvas, x, y, letters, size, room, offset);
  }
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
  function head({ name, value, nameSince }) {
    const taken = Math.min(widthOf(value, medium), Math.trunc((width * 2) / 3));
    if (value) put(width - taken - EDGE, TOP, value, medium, taken);
    line(EDGE, TOP, name, medium, width - taken - 2 * EDGE - (value ? 6 : 0), nameSince);
  }
  function meter(level, y, rows) {   // -60 dB to 0 dB
    const db = 6.0206 * log2(Number.isFinite(level) ? Math.max(0, level) : 0), most = width - 2 * EDGE;
    canvas.dither(EDGE, y, most, rows, 3);
    canvas.fill(EDGE, y, whole(clamp((db + 60) / 60, 0, 1) * most), rows);
  }
  const meters = (model) => { meter(model.left, height - 10, 4); meter(model.right, height - 5, 4); };

  function rest(model) {
    const room = height - HEADER - FOOT, centre = HEADER + half(room), place = placeOf(model);
    line(EDGE, TOP, model.name, medium, width - 2 * EDGE, model.nameSince);
    const most = width - 2 * EDGE - Math.max(tempoOf(0, 0, model.tempo, false), widthOf('BPM', small)) - 8;
    const size = room >= 28 && placeWidth(place, huge) <= most ? huge : placeWidth(place, large) <= most ? large : medium;
    putPlace(EDGE, centre - half(capital(size)), place, size);
    tempoOf(width - EDGE, centre - 11, model.tempo, true);
    put(width - EDGE - widthOf('BPM', small), centre + 4, 'BPM', small);
    if (model.playing) { meters(model); return; }
    if (model.title) { line(EDGE, height - 9, model.title, small, width - 2 * EDGE, model.titleSince); return; }   // the song, below the own sound of the keys
    if (['preparing', 'playable', 'noEffects', 'failed'].includes(model.stage)) { stageOf(model.stage, height - 9); return; }
    for (let x = EDGE; x < width - EDGE; x++) canvas.fill(x, height - 6 - around(x * 9, 3), 1, 2);   // the wave of the logo
  }
  // the sound that was chosen: its name in the largest letters a name has room for, with where it is from below it and how far it is at the bottom
  function choice(model) {
    const room = width - 2 * EDGE, gap = Math.max(0, Math.trunc((height - 64) / 4));   // a higher screen has room between the lines
    put(EDGE, TOP, model.place, small, room);
    line(EDGE, 20 + gap, model.name, large, room, model.nameSince);
    line(EDGE, 42 + 2 * gap, model.value, small, room, model.valueSince);
    stageOf(model.stage, height - 9);
  }
  // "can be played" on the left and what is still missing on the right; no bar, because nobody knows how much is left
  function stageOf(stage, y) {
    const DOTS = 14, DOT_MS = 300, missing = stage === 'playable' ? 'FX INIT' : stage === 'noEffects' ? 'FX FAILED' : '';
    const busy = stage === 'preparing' || stage === 'playable', right = width - EDGE - (busy ? DOTS : 0);
    put(EDGE, y, STAGES[stage] ?? '', small);
    if (missing) put(right - widthOf(missing, small), y, missing, small);
    if (!busy) return;
    const lit = Math.trunc(clock / DOT_MS) % 4;
    for (let i = 0; i < lit; i++) canvas.fill(right + 4 + i * 4, y + 5, 2, 2);
    changesIn(DOT_MS - (Math.trunc(clock) % DOT_MS));
  }
  function curve(model) {
    head(model);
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
    line(EDGE, TOP, model.title, small, width - 2 * EDGE, model.titleSince);
    line(EDGE, 16, model.name, medium, width - 2 * EDGE, model.nameSince);
    const radius = Math.max(4, Math.min(Math.trunc(((height - top - 5) * 10) / 17), Math.trunc(width / 6))), x = radius + 4, y = top + 2 + radius;
    const to = -135 + whole(clamp(model.norm, 0, 1) * 270);
    canvas.arc(x, y, radius, 1, -135, 135);
    canvas.arc(x, y, radius, 3, -135, to);
    canvas.line(x, y, x + around(to, radius - 5), y - around(to + 90, radius - 5), 3);
    const left = 2 * radius + 12, most = width - left - EDGE, size = widthOf(model.value, large) <= most ? large : medium;   // a long word is not made too small to read
    line(left, y - half(capital(size)), model.value, size, most, model.valueSince);
  }
  function bars(model) {
    head(model);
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
    line(EDGE, TOP, model.name || 'Drums', medium, width - 2 * EDGE, model.nameSince);
    const wide = Math.trunc(width / 8), high = half(height - HEADER);
    for (let i = 0; i < MOST_CELLS; i++) {
      const x = (i % 8) * wide, y = HEADER + Math.trunc(i / 8) * high, lit = (model.lit & (1 << i)) !== 0, name = model.cells[i] ?? '';
      if (lit) canvas.fill(x, y, wide - 1, high - 1); else canvas.frame(x, y, wide - 1, high - 1);
      put(x + half(wide - 1 - widthOf(name, small)), y + half(high - 8), name, small, wide, !lit);
    }
  }
  function panel(left, leftSince, right, text, since) {   // a line of small letters above one large text
    const top = 16, row = 16, room = height - top, taken = right ? Math.min(widthOf(right, small), half(width)) : 0;
    if (taken > 0) put(width - taken - EDGE, TOP, right, small, taken);
    line(EDGE, TOP, left, small, width - taken - 2 * EDGE - (taken > 0 ? 4 : 0), leftSince);
    canvas.fill(0, 14, width, 1);
    if (widthOf(text, large) <= width - 2 * EDGE) { middle(top + half(room - 14) + 1, text, large); return; }
    const lines = wrap(text, width - 2 * EDGE), most = Math.min(lines.length, Math.trunc(room / row)), y = top + half(room - most * row) + 3;
    if (scrolls && (most < lines.length || lines.some((one) => widthOf(one, medium) > width - 2 * EDGE))) {
      line(EDGE, top + half(room - 14) + 1, text, large, width - 2 * EDGE, since);   // more than fits: one large line that moves
      return;
    }
    for (let i = 0; i < most; i++) middle(y + i * row, lines[i], medium);
    if (most < lines.length) canvas.fill(width - 9, height - 2, 8, 1);   // there is more
  }
  const scale = (units) => whole((units * (width - 16)) / 560);
  function stroke(points, size, on, up) {
    for (let i = 0; i + 3 < points.length; i += 2) {
      canvas.line(8 + scale(points[i]), scale(points[i + 1]) + up, 8 + scale(points[i + 2]), scale(points[i + 3]) + up, size, on);
    }
  }
  function splash(model, age) {
    if (model.look !== 'logo') {
      if (age < SPLASH_MOVES_OF[model.look]) changesIn(0);
      drawSplash(canvas, model.look, age, model, model.count);
      return;
    }
    if (age < SPLASH_MOVES) changesIn(0);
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
  const perform = (model) => panel(model.playing ? 'Playing' : 'Waiting', model.nameSince, model.title, model.name, model.nameSince);
  const place = (model) => panel(model.name, model.nameSince, '', model.value, model.valueSince);
  const message = (model) => panel(model.name, model.nameSince, '!', model.value, model.valueSince);
  return { blank() {}, splash, rest, knob, bars, count, record, transport, drums, perform, place, choice, message, middle, next: () => next };
}

/**
 * Draws a screen; what was on the canvas is gone. `age`: how long it is shown already, in milliseconds.
 * Returns after how many milliseconds the picture changes by itself: 0 for at once (the logo), -1 for never.
 */
export function drawScreen(canvas, model, age = 0) {
  canvas.clear();
  const made = painter(canvas, model.scrolls, model.since + age);
  made[model.kind](model, age);
  return made.next();
}
/** Draws three lines, about as a device shows its own text: its real letters are not known. */
export function drawTextScreen(canvas, title, name, value) {
  canvas.clear();
  const { middle } = painter(canvas), row = Math.trunc(canvas.height / 3);
  middle(Math.max(3, half(row - 7)), title, small);
  middle(row + half(row - 10), name, medium);
  middle(2 * row + half(row - 10), value, medium);
}
