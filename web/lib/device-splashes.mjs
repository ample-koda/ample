// The splash screens of a device screen besides the logo: nine to choose from and nine easter eggs. Each is a function of the time: the same moment is the same picture.
// Only additions, multiplications, divisions and the sines of the canvas are used, so every machine draws the same pixels.
// The twin of ScreenPainter.Splashes.cs (src/Ample.Serendipity/Screens); both are held to spec-tests/twins/device-screens.json.
import { PixelCanvas, around, sine } from './pixel-canvas.mjs';
import { SIZE, drawText, shape, textWidth } from './pixel-font.mjs';

/** When the picture of each stops moving, in milliseconds. */
export const SPLASH_MOVES_OF = {
  cables: 2100, steps: 2100, falling: 1500, line: 2150, cassette: 1550, fill: 1750, voltage: 1400, grains: 1950, hop: 2200,
  night: 2350, birthday: 2350, hundredth: 1500, dance: 2450, run: 1550, serendipity: 2350,
  always: 2350, hatch: 2350, balloons: 2350,
};
const { small, medium, large } = SIZE;

// the logo as lines, in its own units (560 wide): the letters, one group each
export const LETTERS = [
  [[26, 138, 64, 36, 102, 138]],
  [[136, 138, 136, 36, 178, 102, 220, 36, 220, 138]],
  [[254, 138, 254, 36, 286, 36, 304, 44, 312, 62, 304, 80, 286, 88, 254, 88]],
  [[342, 36, 342, 138, 398, 138]],
  [[478, 36, 436, 36, 436, 138, 478, 138], [436, 87, 468, 87]],
];
export const WAVE = [38, 106, 46, 90, 52, 104, 58, 118, 64, 104, 70, 90, 76, 104, 82, 118, 90, 102], FLAG = [519, 42, 519, 12, 529, 18, 534, 28];
const LEFT = [26, 136, 254, 342, 436], RIGHT = [102, 220, 312, 398, 478], WORD = 'AMPLE', DIGITS = '0123456789', REEL = 'KODA59173';
const BLACK = [1, 1, 0, 1, 1, 1, 0];   // whether a white key has a black one on its right, from C on
const FLICKER = [2, 0, 1, 2, 0, 2];    // a letter that takes light: 2 on, 1 a thin line, 0 off, 50 ms each
// the word as one line for the scope: x, y and 1 where the line only goes to the next letter
const ONE = [
  26, 138, 0, 64, 36, 0, 102, 138, 0, 136, 138, 1, 136, 36, 0, 178, 102, 0, 220, 36, 0, 220, 138, 0, 254, 138, 1, 254, 36, 0, 286, 36, 0, 304, 44, 0, 312, 62, 0, 304, 80, 0, 286, 88, 0,
  254, 88, 0, 254, 138, 0, 342, 138, 1, 342, 36, 0, 342, 138, 0, 398, 138, 0, 436, 138, 1, 436, 36, 0, 478, 36, 0, 436, 36, 0, 436, 87, 0, 468, 87, 0, 436, 87, 0, 436, 138, 0, 478, 138, 0,
  519, 138, 1,
];
const GECKO = [   // a gecko that sits: # lit, o dark
  '............#####.........', '..........#########.......', '.........###########......', '.........####ooo#####.....',
  '........####ooooo#####....', '........####o##oo######...', '........####o##oo####o##..', '........#####ooo########..',
  '........#################.', '.........#####o#######oo..', '.........######ooooooo#...', '..........###########.....',
  '.........#########........', '........########..........', '.......###o#####...#.#....', '......#########.#.###.#...',
  '.###..#####o#######.......', '##.##.##o########.........', '#..##.#########...........', '#.##..####ooo###..........',
  '##...####o###o###.........', '.##########o######........', '..#######.####o#####......', '....####..#.#.#.#.#.#.....',
];
const CURL = [5, 14, 2, 18, 2, 21, 4, 23, 6, 21, 5, 19];   // the end of its tail above the shell: x, and how far above the ground
const TRACE = trace();

const whole = (value) => Math.floor(value + 0.5), floor = Math.floor, half = (value) => Math.trunc(value / 2);
const clamp = (value, low, high) => Math.max(low, Math.min(high, value));
const part = (t, from, ms) => clamp((t - from) / ms, 0, 1), mix = (a, b, p) => a + (b - a) * p;
const slows = (p) => { const q = 1 - p; return 1 - q * q * q; };
const swings = (p) => { const q = 2 - 2 * p; return p < 0.5 ? 4 * p * p * p : 1 - q * q * q / 2; };
const jumps = (p) => { const q = p - 1; return 1 + 2.7 * q * q * q + 1.7 * q * q; };   // goes a little too far and comes back
const lift = (degrees) => Math.abs(sine(degrees));
/** A number from 0 to 1 that belongs to n: the same in both runtimes. */
function chance(n) {
  let h = Math.imul(n + 1, 0x9e3779b1);
  h = Math.imul(h ^ (h >>> 15), 0x85ebca6b);
  return ((h ^ (h >>> 13)) >>> 0) / 4294967296;
}
function trace() {
  const made = [0, 138, 1];
  for (let i = 0; i < ONE.length; i += 3) {
    const ax = made.at(-3), ay = made.at(-2), dx = ONE[i] - ax, dy = ONE[i + 1] - ay, n = Math.max(1, Math.floor(Math.sqrt(dx * dx + dy * dy) / 9 + 0.5));
    for (let s = 1; s <= n; s++) made.push(ax + dx * s / n, ay + dy * s / n, i === 0 ? 1 : ONE[i + 2]);
  }
  return made;
}

/** Draws a splash. lines: { title, name, value } (one that is empty is left out); count: which start it is, for 'hundredth'. */
export function drawSplash(canvas, look, t, lines, count) {
  const { width: W, height: H } = canvas, gap = Math.max(0, half(half(H - 64))), wide = W - 16;
  const mask = new PixelCanvas(W, H), row = new PixelCanvas(W, H), home = { x: 8, y: 0, wide };
  const widthOf = (text, size) => textWidth(shape(text), size), at = (place, units) => whole(units * place.wide / 560);
  const put = (on, x, y, text, size, most = Infinity, lit = true) => drawText(on, x, y, shape(text), size, most, lit);
  const top = H - 32 - 2 * gap, ground = top - 5;   // the first row of the version; the row Koda and the letters stand on

  function stroke(on, points, place, size, lit = true) {
    for (let i = 0; i + 3 < points.length; i += 2) {
      on.line(place.x + at(place, points[i]), place.y + at(place, points[i + 1]), place.x + at(place, points[i + 2]), place.y + at(place, points[i + 3]), size, lit);
    }
  }
  const thick = (place) => Math.max(3, at(place, 15));
  function letter(on, i, place, size = thick(place), lit = true) { for (const points of LETTERS[i]) stroke(on, points, place, size, lit); }
  function crossbar(on, place) {
    if (place.wide < 100) return;   // smaller, the wave is only a spot
    stroke(on, WAVE, place, thick(place) + 3, false); stroke(on, WAVE, place, 2);
  }
  function note(on, place) { on.spot(place.x + at(place, 512), place.y + at(place, 44), Math.max(4, at(place, 18))); stroke(on, FLAG, place, 1); }
  function word(on, place) { for (let i = 0; i < 5; i++) letter(on, i, place); crossbar(on, place); note(on, place); }

  // the three lines at the bottom, on the rows the logo has them; how they come: at once, a column at a time, from below or as dust
  function lineOf(i) {
    const text = i === 0 ? lines.title : i === 1 ? lines.name : lines.value, size = i === 1 ? medium : small;
    const y = i === 0 ? top : i === 1 ? H - (lines.title ? 22 + gap : 27) : H - 10;
    return { text, size, y, wide: Math.min(W - 4, widthOf(text, size)) };
  }
  function say(on, from, every, how, now = t) {
    for (let i = 0; i < 3; i++) {
      const since = from + i * every, { text, size, y, wide: room } = lineOf(i), x = Math.max(2, half(W - room));
      if (now < since || !text) continue;
      if (how === 'cut') { put(on, x, y, text, size, W - 4); continue; }
      if (how === 'rise') { put(on, x, y + whole((1 - slows(part(now, since, 200))) * 14), text, size, W - 4); continue; }
      row.clear();
      put(row, x, y, text, size, W - 4);
      const shown = how === 'type' ? x + whole(part(now, since, 220) * room) : 0, dust = part(now, since, 260);
      for (let py = Math.max(0, y - 4); py < Math.min(H, y + 14); py++) for (let px = 0; px < W; px++) {
        if (row.at(px, py) && (how === 'type' ? px < shown : chance(py * W + px) <= dust)) on.set(px, py);
      }
    }
  }
  const middle = (y, text, size, most) => { if (text) put(canvas, half(W - Math.min(most, widthOf(text, size))), y, text, size, most); };
  function ellipse(on, x, y, rx, ry, slope, lit = true) {   // slope: how much it leans, as the sine of its angle
    const across = Math.sqrt(1 - slope * slope), most = Math.ceil(Math.max(rx, ry));
    for (let dy = -most; dy <= most; dy++) for (let dx = -most; dx <= most; dx++) {
      const u = (dx * across + dy * slope) / rx, v = (dy * across - dx * slope) / ry;
      if (u * u + v * v <= 1) on.set(x + dx, y + dy, lit);
    }
  }
  /** Koda, an eighth note of 24 by 27; x: the middle of the head, y: the row under it; squash 0 to 1; side 1 or -1 (the stem on the left). */
  function koda(on, x, y, eyes, squash = 0, side = 1, lean = 0) {
    const high = 7 - squash * 2, broad = 9 + squash * 1.5, cy = whole(y - high - 1), tip = whole(y - high - 20 + squash * 3), stem = x + 8 * side, off = whole(lean * side);
    on.line(stem, cy - 2, stem + off, tip, 2);
    on.line(stem + off, tip, stem + off + 6 * side, tip + 6, 2);
    on.line(stem + off + 6 * side, tip + 6, stem + off + 5 * side, tip + 11, 1);
    ellipse(on, x, cy, broad, high, -0.2955 * side);
    eye(on, x - 4, cy - 1, eyes === 'wink' ? 'happy' : eyes === 'peek' ? 'shut' : eyes, side);
    eye(on, x + 3, cy - 2, eyes === 'wink' || eyes === 'peek' ? 'open' : eyes, side);
    if (squash >= 0.8) return;
    on.fill(x - 1, cy + 4, 3, 1, false);
    if (eyes !== 'shut') { on.set(x - 2, cy + 3, false); on.set(x + 2, cy + 3, false); }
  }
  function eye(on, x, y, look, side) {
    if (look === 'shut') { on.fill(x - 1, y + 1, 4, 1, false); return; }
    if (look === 'happy') { on.set(x - 1, y + 1, false); on.fill(x, y, 2, 1, false); on.set(x + 2, y + 1, false); return; }
    on.fill(x - 1, y - 1, 3, 4, false); on.set(x + side, y - 1);
  }
  // what is on the mask gets a dark edge on the canvas, above a row, so that it stands apart
  function edge(size, below) {
    for (let y = 0; y < below; y++) for (let x = 0; x < W; x++) if (mask.at(x, y)) canvas.fill(x - size, y - size, 2 * size + 1, Math.min(2 * size + 1, below - y + size), false);
  }
  function lay(below) { for (let y = 0; y < below; y++) for (let x = 0; x < W; x++) if (mask.at(x, y)) canvas.set(x, y); }

  function cable(ax, ay, bx, by, sag) {
    let px = ax, py = ay;
    for (let s = 1; s <= 12; s++) {
      const p = s / 12, x = whole(mix(ax, bx, p)), y = whole(mix(ay, by, p) + sag * 4 * p * (1 - p));
      canvas.line(px, py, x, y, 2);
      px = x; py = y;
    }
  }
  function cables() {
    const box = floor((W - 28) / 5), x0 = half(W - 5 * box - 24), foot = 2 + box, step = box + 6, out = whole(box * 0.7), into = whole(box * 0.3);
    for (let i = 0; i < 4; i++) {
      const since = 100 + i * 230, p = part(t, since, 230), bend = swings(p), from = x0 + i * step + out, to = x0 + (i + 1) * step + into;
      if (t < since - 60) continue;
      const x = whole(mix(to + 26, to, bend) + sine(t * 0.52 + i * 57) * 5 * (1 - p)), y = whole(mix(H + 4, foot, bend));
      cable(from, foot, x, y, mix(26, 5, bend));
      if (p < 1) canvas.fill(x - 2, y - 2, 5, 7);
    }
    const signal = t >= 1150 && t < 2050 ? floor((t - 1150) / 90) % 5 : -1;   // goes through the chain two times
    for (let i = 0; i < 5; i++) {
      const since = 100 + i * 230, x = x0 + i * step, lit = t >= since && i !== signal, age = t - since;
      if (lit) { canvas.fill(x + 1, 2, box - 2, box); canvas.fill(x, 3, box, box - 2); } else { canvas.fill(x, 2, box, box, false); canvas.frame(x, 2, box, box); }
      if (age >= 0) put(canvas, x + half(box - widthOf(WORD[i], large)), 2 + half(box - 14), WORD[i], large, Infinity, !lit);
      if (i === 0 || age < 0 || age >= 160) continue;
      for (let turn = 0; turn < 360; turn += 45) {
        canvas.fill(x0 + (i - 1) * step + step + into + around(turn, 4 + floor(age / 25)), foot + 3 - around(turn + 90, 4 + floor(age / 25)), 2, 2);
      }
    }
    say(canvas, 1080, 90, 'type');
  }

  function steps() {
    const cell = Math.max(1, floor(W / 30)), x0 = half(W - 29 * cell), high = 7 * cell, first = part(t, 80, 1000);
    const now = floor(t < 1250 ? first * 30 : (t - 1250) / 25);
    put(mask, 0, 0, WORD, small);
    for (let x = 0; x < 29; x++) for (let y = 0; y < 7; y++) {
      const px = x0 + x * cell, py = 2 + y * cell, since = now - x, big = since >= 0 && since < 3 ? 1 : 0;
      if (mask.at(x, y) && (t >= 1080 || since >= 0)) canvas.fill(px - big, py - big, cell - 1 + 2 * big, cell - 1 + 2 * big);
      else if (t < 2000) canvas.set(px + 1, py + 1);
    }
    if (now >= 0 && now < 29) canvas.fill(x0 + now * cell, 2, 2, high + 2);
    if (t < 1080) {   // the sixteen lights of the steps
      const broad = floor(W / 16), y = H - 14, on = floor(first * 16);
      for (let i = 0; i < 16; i++) {
        const x = half(W - 16 * broad) + i * broad;
        if (i === on) { canvas.fill(x, y - 2, broad - 1, 11); continue; }
        canvas.frame(x, y, broad - 1, 7);
        if (i % 4 === 0) canvas.dither(x, y, broad - 1, 7, 6);
      }
    }
    say(canvas, 1100, 120, 'cut');
  }

  function falling() {
    const HIGH = 18, key = floor(W / 16), y0 = H - HIGH + whole(part(t, 1080, 200) * part(t, 1080, 200) * (HIGH + 2));
    let n = 0, hit = 0;
    for (let i = 0; i < 5; i++) letter(mask, i, home);
    for (let i = 0; i < 5; i++) {
      const right = 10 + at(home, RIGHT[i]);
      for (let x = 6 + at(home, LEFT[i]); x <= right; x += 4, n++) {
        const end = Math.min(x + 4, right + 1), since = 40 + n * 21 + chance(n) * 130, p = part(t, since, 300), age = t - since - 300;
        let from = H, to = -1;
        for (let y = 0; y < H; y++) for (let px = x; px < end; px++) if (mask.at(px, y)) { from = Math.min(from, y); to = y; }
        if (to < 0 || t < since) continue;
        if (p < 1) { canvas.fill(x, from + whole((p * p - 1) * (to + 4)), 3, to - from + 1); continue; }
        if (age < 130) hit |= 1 << clamp(floor(x / key), 0, 15);
        for (let y = from; y <= to; y++) for (let px = x; px < end; px++) if (mask.at(px, y)) canvas.set(px, y - (age < 60 ? 2 : 0));
      }
    }
    if (t < 1290) for (let i = 0; i < 16; i++) {
      const x = i * key;
      canvas.fill(x, y0, key - 1, HIGH);
      if (hit & (1 << i)) { canvas.fill(x + 1, y0 + 1, key - 3, HIGH - 2, false); canvas.dither(x + 1, y0 + 8, key - 3, HIGH - 9, 8); }
      if (BLACK[i % 7] && i < 15) canvas.fill(x + key - 3, y0, 5, 10, false);
    }
    if (t >= 1100) { crossbar(canvas, home); note(canvas, { x: 8, y: t < 1200 ? -2 : 0, wide }); }
    say(canvas, 1150, 70, 'rise');
  }

  function line() {
    const n = TRACE.length / 3, mid = half(H), grow = slows(part(t, 80, 400)), beam = part(t, 0, 250) * W;
    if (t < 1150) {
      for (let x = 0; x < W; x += 4) canvas.set(x, mid);
      for (let x = 0; x < W; x += 16) for (let y = 0; y < H; y += 4) canvas.set(x, y);
    }
    let px = 0, py = 0;
    for (let i = 0; i < n; i++) {
      const f = i / (n - 1), p = swings(part(t, 480 + f * 330, 330)), link = TRACE[i * 3 + 2] === 1, wx = f * (W - 1), swell = sine(f * 286 + t * 0.22);
      const wy = mid - sine(f * 1260 - t * 0.76) * grow * H * 0.4 * (0.45 + 0.55 * swell * swell);
      const x = whole(mix(wx, 8 + TRACE[i * 3] * wide / 560, p)), y = whole(mix(wy, TRACE[i * 3 + 1] * wide / 560, p));
      if (i > 0 && wx <= beam && !(link && t >= 1180)) canvas.line(px, py, x, y, link && p > 0.5 ? 1 : p < 0.9 ? 2 : Math.max(3, at(home, 15)));
      px = x; py = y;
    }
    if (t < 250) canvas.spot(whole(beam), mid, 7);
    if (t >= 1180) {
      crossbar(canvas, home); note(canvas, home);
      const left = 1 - part(t, 1180, 900);   // the rest of the wave dies out along the bottom
      if (left > 0) for (let x = 0; x < W; x++) canvas.set(x, whole(H - 1 - (1 + sine(x * 9.5 - t * 0.72)) * 1.4 * left));
    }
    say(canvas, 1100, 60, 'dust');
  }

  function reel(x, y, turn, full) {
    ellipse(canvas, x, y, 11, 11, 0); ellipse(canvas, x, y, 10, 10, 0, false);
    for (let d = 0; d < full; d++) for (let a = d % 2; a < 72; a += 2) canvas.set(x + around(a * 5, 9 - d), y - around(a * 5 + 90, 9 - d));
    canvas.spot(x, y, 9); canvas.spot(x, y, 5, false);
    for (let i = 0; i < 3; i++) {
      const a = whole(i * 120 - turn);
      canvas.fill(x + around(a, 4) - 1, y - around(a + 90, 4) - 1, 2, 2, false);
      canvas.line(x + around(a, 6), y - around(a + 90, 6), x + around(a, 9), y - around(a + 90, 9), 1);
    }
  }
  function cassette() {
    const room = whole(wide * 0.8), place = { x: 0, y: -2, wide: room }, far = room + 24, p = part(t, 0, 1500), run = slows(p) * far * 4, x0 = half(W - at(place, 545));
    for (let i = 0; i < 6; i++) { place.x = whole(x0 + (i * far) - run); if (place.x > -far && place.x < W) word(canvas, place); }
    canvas.fill(0, 0, 5, H, false); canvas.fill(W - 5, 0, 5, H, false);
    canvas.fill(2, 0, W - 4, 1); canvas.fill(2, H - 1, W - 4, 1); canvas.fill(0, 2, 1, H - 4); canvas.fill(W - 1, 2, 1, H - 4);
    for (const x of [1, W - 2]) { canvas.set(x, 1); canvas.set(x, H - 2); }
    const base = at(place, 138) + 1, more = half(half(H - 64)), y = base + 5 + Math.trunc(half(H - 64) / 3);
    canvas.fill(4, base + 1, W - 8, 1);
    reel(17, base + 14 + more, run * 2.4, 4 - whole(p * 3)); reel(W - 18, base + 14 + more, run * 2.4, 1 + whole(p * 3));
    if (t < 950) {   // the level of the two sides
      const most = W - 66, level = clamp(0.55 + 0.4 * sine(t * 0.95) * sine(t * 1.55 + 90), 0, 1);
      canvas.frame(31, y - 2, W - 62, 14);
      canvas.fill(33, y, whole(level * most), 4);
      canvas.fill(33, y + 6, whole(level * (0.7 + 0.3 * sine(t * 1.27)) * most), 4);
      return;
    }
    middle(y, lines.name, medium, W - 60);
    if (t >= 1100) middle(H - 22 - more, lines.title, small, W - 60);
    if (t >= 1250) middle(H - 11, lines.value, small, W - 8);
  }

  function fill() {
    const split = top - 2, down = part(t, 900, 800), slosh = t < 850 ? 5 : 6 * (1 - down) * (1 - down);
    const level = t < 900 ? mix(H + 6, -8, swings(part(t, 0, 850))) : mix(-8, split, slows(down));
    word(mask, home);
    say(mask, 0, 0, 'cut', 1);   // the words are in it from the start
    for (let x = 0; x < W; x++) {
      const y0 = level + sine(x * 4.4 + t * 0.6) * slosh + sine(x * 9.5 - t * 0.82) * slosh * 0.35;
      for (let y = 0; y < H; y++) canvas.set(x, y, y >= y0 ? !mask.at(x, y) : t >= 850 && mask.at(x, y));
    }
    if (t < 1000) for (let i = 0; i < 9; i++) {   // air in it
      const life = t / 700 + chance(i), y = whole(H - (life - floor(life)) * H);
      if (y > level + 8) canvas.spot(whole(chance(i + 40) * W + sine(t * 0.48 + i * 57) * 2), y, 3 + floor(chance(i + 80) * 2), false);
    }
  }

  function bolt(x0, y0, x1, y1, seed, size) {
    let px = x0, py = y0;
    for (let i = 1; i <= 7; i++) {
      const p = i / 7, wild = i === 7 ? 0 : 9;
      const x = whole(mix(x0, x1, p) + (chance(seed * 31 + i) - 0.5) * 2 * wild), y = whole(mix(y0, y1, p) + (chance(seed * 57 + i) - 0.5) * wild);
      canvas.line(px, py, x, y, size);
      if (i < 7 && chance(seed * 13 + i) > 0.6) canvas.line(x, y, x + whole((chance(seed + i * 7) - 0.5) * 22), y + 3 + whole(chance(seed * 3 + i) * 9), 1);
      px = x; py = y;
    }
  }
  function voltage() {
    const size = thick(home), all = t >= 1100, seed = floor(t / 50);
    const lit = (i) => { const age = t - 120 - i * 190; return age < 0 ? 0 : age < 260 ? FLICKER[floor(age / 50)] : 2; };
    for (let i = 0; i < 5; i++) if (lit(i) === 2) letter(mask, i, home, size + (all ? 5 : 7));
    for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) if (mask.at(x, y) && ((x + y * 2) & 3) === 0) canvas.set(x, y);
    for (let i = 0; i < 5; i++) if (lit(i) > 0) { letter(canvas, i, home, size + 2, false); letter(canvas, i, home, lit(i) === 1 ? 1 : size); }
    for (let i = 0; i < 5; i++) {
      const age = t - 120 - i * 190;
      if (age >= -100 && age < 150) bolt(i % 2 ? W - 7 : 6, H - 6, 8 + at(home, (LEFT[i] + RIGHT[i]) / 2), at(home, 140) + 3, seed + i * 9, age >= 0 ? 2 : 1);
    }
    if (t < 1070) for (const x of [6, W - 7]) { canvas.fill(x - 4, H - 6, 9, 6); canvas.spot(x, H - 8, 7); }
    if (all) { crossbar(canvas, home); if (t < 1150 || t >= 1200) note(canvas, home); }
    if (t >= 880 && t < 930) canvas.invert(0, 0, W, H);   // one flash in the whole splash
    say(canvas, 1120, 100, 'cut');
  }

  function grains() {
    word(mask, home);
    let n = 0;
    for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
      if (!mask.at(x, y)) continue;
      const i = n++, p = swings(part(t, 330 + x / W * 330 + chance(i) * 120, 520));
      if (chance(i + 5000) > t / 260) continue;   // the cloud gets thicker
      const r = 8 + Math.sqrt(chance(i + 9000)) * W * 0.46, turn = chance(i + 3000) * 360 + t * 0.22 + 3438 / r + r * 3.2;
      canvas.set(whole(mix(W / 2 + sine(turn + 90) * r, x, p)), whole(mix(H / 2 + sine(turn) * r * 0.42, y, p)));
    }
    if (t >= 1330 && t < 1930) {   // a glint
      const from = whole(mix(-10, W + 20 + H, part(t, 1330, 600)));
      for (let y = 0; y < top - 2; y++) for (let x = from - y; x < from - y + 6; x++) if (mask.at(x, y)) canvas.set(x, y, false);
    }
    say(canvas, 1060, 80, 'dust');
  }

  function hop() {
    const ONE_HOP = 190, small82 = whole(wide * 0.82), place = { x: 0, y: 0, wide: small82 }, stand = ground - 1 - at(place, 138), last = W - 18;
    const spot = (i) => (i < 0 ? -14 : i > 4 ? last : at(place, (LEFT[i] + RIGHT[i]) / 2)), q = clamp((t - 80) / ONE_HOP, 0, 6), i = floor(q), f = q - i;
    for (let l = 0; l < 5; l++) {
      const p = part(t, 80 + ONE_HOP * (l + 1), 220);
      if (p <= 0) continue;
      place.y = stand + whole((1 - jumps(p)) * 20);
      letter(mask, l, place);
    }
    lay(ground + 1);
    mask.clear();
    const age = t - 80 - ONE_HOP * 6;
    if (i < 6) koda(mask, whole(mix(spot(i - 1), spot(i), f)), whole(ground - lift(f * 180) * (i === 5 ? 6 : 9)), 'open', f < 0.15 && i > 0 ? 1 : 0);
    else koda(mask, last, ground - (age > 500 && age < 700 ? 3 : 0), age > 450 && age < 900 ? 'wink' : 'open', age < 80 ? 1 : 0);
    edge(2, ground + 1);   // Koda jumps in front of the word
    lay(ground + 1);
    canvas.fill(0, ground + 1, W, 1);
    say(canvas, 1130, 80, 'rise');
  }

  function night() {
    const now = Math.min(t, 2300), place = { x: 0, y: 0, wide: whole(wide * 0.72) }, breath = t < 2300 ? (1 - sine(t * 0.174 + 90)) / 2 : 0, awake = t > 1350 && t < 1750;
    place.x = 41 - at(place, 26); place.y = ground - at(place, 138);
    for (let i = 0; i < 16; i++) {
      const x = 30 + whole(chance(i) * (W - 60)), y = whole(chance(i + 50) * 9);
      if ((floor(now / 200) + i) % 5) canvas.set(x, y); else if (i % 3 === 0) { canvas.fill(x - 1, y, 3, 1); canvas.fill(x, y - 1, 1, 3); }
    }
    for (let i = 0; i < 5; i++) if (t >= 250 + i * 110) letter(canvas, i, place);
    const moon = whole(mix(20, 7, slows(part(t, 0, 800))));
    ellipse(canvas, W - 9, moon, 6, 6, 0); ellipse(canvas, W - 12, moon - 2, 5, 5, 0, false);
    canvas.fill(0, ground + 2, W, 1);
    koda(canvas, 14, ground + 1, awake ? 'peek' : 'shut', breath * 0.7);
    if (!awake) for (let i = 0; i < (t < 2300 ? 2 : 1); i++) {
      const up = t < 2300 ? t / 1100 + i / 2 : 0.55, p = up - floor(up);
      put(canvas, 31 + whole(p * 8), ground - 11 - whole(p * 12), 'z', small);
    }
    say(canvas, 850, 120, 'dust');
  }

  function birthday() {
    const place = { x: 0, y: 0, wide: whole(wide * 0.74) }, x0 = W - 5 - at(place, 478), y0 = ground - at(place, 138), y = ground + whole((1 - jumps(part(t, 0, 380))) * 40), cx = 19;
    place.x = x0;
    for (let i = 0; i < 5; i++) {
      const p = part(t, 250 + i * 110, 260);
      place.y = y0 - whole((1 - jumps(p)) * 24);
      if (p > 0) letter(canvas, i, place);
    }
    canvas.fill(cx - 17, y + 1, 35, 1); canvas.fill(cx - 14, y - 8, 29, 9);
    for (let i = 0; i < 29; i += 4) canvas.fill(cx - 14 + i, y - 5, 2, 2, false);
    canvas.fill(cx - 9, y - 15, 19, 6); canvas.dither(cx - 9, y - 9, 19, 1, 8);
    canvas.fill(cx - 1, y - 21, 2, 6);
    if (t < 1500 || t >= 1950) {   // the candle goes out and comes back
      const f = t < 2300 ? floor(t / 100) % 2 : 0;
      canvas.spot(cx - 1 + f, y - 25, 3); canvas.fill(cx - 1 + f, y - 28, 1, 2); canvas.set(cx - 1, y - 23);
    } else for (let i = 0; i < 6; i++) canvas.set(cx + whole(sine(i * 57 + (t - 1500) * 0.76) * 2), y - 23 - i);
    if (t < 2300) for (let i = 0; i < 34; i++) {   // notes and paper
      const age = t - chance(i) * 900;
      if (age < 0) continue;
      const fy = whole(age / 26 * (0.6 + chance(i + 9) * 0.6)), fx = whole(chance(i + 70) * W + sine(age * 0.41 + i * 57) * 4);
      canvas.fill(fx, fy, 2, i % 3 && (floor(t / 100) + i) % 2 ? 1 : 2);
      if (i % 3 === 0) canvas.fill(fx + 1, fy - 3, 1, 3);
    }
    say(canvas, 950, 120, 'cut');
  }

  function hundredth() {
    const box = floor((W - 18) / 5), x0 = half(W - 5 * box - 8), high = 27 + floor(Math.max(0, H - 64) / 3), start = clamp(count, 0, 99999);
    let power = 10000;
    for (let i = 0; i < 5; i++, power = floor(power / 10)) {
      const a = 7 + i, z = a + 5 + i, x = x0 + i * (box + 2);   // the places of the digit and of the letter on this drum
      const place = mix(slows(part(t, 0, 420 + i * 60)) * a, z, swings(part(t, 860, 320 + i * 60)));
      for (let j = Math.max(0, floor(place) - 1); j <= Math.min(z, floor(place) + 2); j++) {
        const sign = j === z ? WORD[i] : j === a ? DIGITS[floor(start / power) % 10] : j < a ? DIGITS[(j * 3 + i) % 10] : REEL[(j - a - 1 + i) % 9];
        put(canvas, x + half(box - widthOf(sign, large)), whole(1 + (high - 14) / 2 + (j - place) * 24), sign, large);
      }
    }
    canvas.fill(0, high + 1, W, H, false);
    const blink = t >= 660 && t < 860 && floor(t / 80) % 2 === 1;
    for (let i = 0; i < 5; i++) {
      const x = x0 + i * (box + 2);
      canvas.frame(x, 0, box, high + 1);
      if (blink) canvas.invert(x + 2, 2, box - 4, high - 3);
      if (t >= 1450) canvas.invert(x + 1, 1, box - 2, high - 1);
    }
    if (t < 960) { if (t >= 380) put(canvas, half(W - widthOf('starts', large)), H - 24 - gap, 'starts', large); } else say(canvas, 1080, 80, 'type');
  }

  function dance() {
    const place = { x: 0, y: 0, wide: whole(wide * 0.72) }, still = t >= 2400, mid = half(W), drop = whole(mix(-14, 4, slows(part(t, 0, 300)))), beat = t * 0.48;   // 180 degrees a beat
    place.x = half(W - at(place, 504));
    const stand = ground - at(place, 138);
    if (!still) for (let i = 0; i < 6; i++) {   // the rays of the ball
      const across = sine(t * 0.136 + i * 60 + 90), down = lift(t * 0.136 + i * 60);
      for (let r = 9; r < W * 0.6; r += 2) {
        const x = whole(mid + across * r * 1.3), y = whole(drop + 3 + down * r * 0.6);
        if (y >= ground) continue;
        canvas.set(x, y);
        if (r > 30) canvas.set(x + 2, y + 1);
      }
    }
    for (let i = 0; i < 5; i++) {
      if (t < 100 + i * 60) continue;
      place.y = stand - (still ? 0 : whole(lift(beat - i * 36) * 5));
      letter(canvas, i, place, thick(place) + 3, false); letter(canvas, i, place);
    }
    canvas.fill(mid, 0, 1, Math.max(0, drop - 5)); canvas.spot(mid, drop, 11);
    const turn = still ? 0 : floor(t / 90);
    for (let y = -4; y <= 4; y += 2) for (let x = -4; x <= 4; x++) if ((x + y + turn + 40) % 3 === 0) canvas.set(mid + x, drop + y, false);
    const sway = still ? 0 : sine(beat * 2), jump = still ? 0 : lift(beat) * 4, down = !still && jump < 0.8 ? 0.8 : 0;
    mask.clear();
    koda(mask, 11 + whole(sway * 2), ground + 1 - whole(jump), 'happy', down, -1, sway * 3);
    koda(mask, W - 12 + whole(sway * 2), ground + 1 - whole(jump), 'happy', down, 1, sway * 3);
    edge(1, ground + 2);
    lay(ground + 2);
    canvas.fill(0, ground + 2, W, 1);
    say(canvas, 700, 120, 'cut');
  }

  function run() {
    const SPEED = 0.19, floorAt = H - 5, sink = whole(part(t, 1180, 200) * part(t, 1180, 200) * 40), get = (i) => 220 + i * 190;
    let y = floorAt;
    for (let i = 0; i < 5; i++) { const p = (t - get(i) + 105) / 210; if (p >= 0 && p < 1) y = floorAt - whole(lift(p * 180) * 13); }
    if (t < 1430) {
      const gone = floor(t * SPEED);
      for (let x = 0; x < W; x++) { canvas.set(x, floorAt + 1 + sink); if ((x + gone) % 9 < 3) canvas.set(x, floorAt + 3 + sink); }
      for (let i = 0; i < 5; i++) {   // the peaks of a wave
        const x = whole(20 + (get(i) - t) * SPEED);
        for (let d = -5; d <= 5; d++) { const up = whole((6 - Math.abs(d)) * (d % 2 ? 0.7 : 1.5)); canvas.fill(x + d, floorAt + 1 - up + sink, 1, up); }
      }
    }
    for (let i = 0; i < 5; i++) {
      const age = t - get(i), p = swings(part(age, 0, 210)), high = floorAt - 33;
      if (p >= 1) { letter(canvas, i, home); continue; }
      const x = whole(age < 0 ? 26 - age * SPEED : mix(26, 8 + at(home, LEFT[i]), p)), ly = whole(age < 0 ? high + sine(t * 0.64 + i * 57) * 1.5 : mix(high, at(home, 36), p));
      if (x >= W) continue;
      canvas.fill(x - 1, ly - 1, widthOf(WORD[i], large) + 2, 16, false);
      put(canvas, x, ly, WORD[i], large);
    }
    if (t >= 1210) { crossbar(canvas, home); note(canvas, home); }
    if (t < 1430) {
      const q = part(t, 1120, 300);
      koda(mask, whole(mix(20, W + 24, q * q)), y - (y === floorAt ? floor(t / 70) % 2 : 0), 'open', 0, 1, -2);
      edge(2, floorAt + 1);
      lay(floorAt + 1);
    }
    say(canvas, 1210, 45, 'rise');
  }

  // the days: the words of the day stand above the three lines, beside or under the picture
  function words(text, size, x, y, since, how) {   // how they come: a column at a time or as dust
    if (t < since) return;
    row.clear();
    put(row, x, y, text, size, W - 1 - x);
    const shown = x + whole(part(t, since, 300) * widthOf(text, size)), dust = part(t, since, 300);
    for (let py = Math.max(0, y - 6); py < Math.min(H, y + 20); py++) for (let px = 0; px < W; px++) {
      if (row.at(px, py) && (how === 'type' ? px < shown : chance(py * W + px) <= dust)) canvas.set(px, py);
    }
  }
  /** The outline of an ellipse; lean: how many rows its right side is lower. */
  function ring(x, y, rx, ry, lean) {
    let px = whole(x + rx), py = whole(y + lean);
    for (let a = 15; a <= 360; a += 15) {
      const nx = whole(x + sine(a + 90) * rx), ny = whole(y + sine(a) * ry + sine(a + 90) * lean);
      canvas.line(px, py, nx, ny, 1);
      px = nx; py = ny;
    }
  }
  /** A gecko that sits and looks to the right. x: its left side, y: its first row; rows: how many of its rows. */
  function gecko(on, x, y, shut, rows) {
    for (let j = 0; j < rows; j++) for (let i = 0; i < GECKO[j].length; i++) if (GECKO[j][i] !== '.') on.set(x + i, y + j, GECKO[j][i] === '#');
    if (shut) { on.fill(x + 12, y + 3, 5, 5); on.fill(x + 12, y + 6, 5, 1, false); }
  }

  // Koda with a hat throws a lasso around the word; a cactus before the sun
  function serendipity() {
    const down = whole((1 - swings(part(t, 700, 300))) * 20), foot = top - 2 + down, ty = top - 14, mid = half(W + 6), jump = t >= 1650 && t < 2150, pull = t >= 800 && t < 900;
    const sx = W - 14, sy = whole(mix(-4, 11, slows(part(t, 0, 900)))) + down, cx = W - 9;
    ellipse(canvas, sx, sy, 11.3, 11.3, 0);
    for (let i = 0; i < 4; i++) canvas.fill(sx - 12, sy + 1 + i * 3, 25, 1, false);
    mask.fill(cx - 2, foot - 19, 5, 19); mask.fill(cx - 1, foot - 20, 3, 1);
    mask.fill(cx - 7, foot - 9, 5, 3); mask.fill(cx - 7, foot - 14, 3, 6);
    mask.fill(cx + 3, foot - 12, 4, 3); mask.fill(cx + 4, foot - 17, 3, 6);
    edge(1, H); lay(H);
    for (let i = 0; i < 5; i++) canvas.set(cx, foot - 17 + i * 3, false);
    canvas.fill(0, foot, 29, 1); canvas.fill(W - 24, foot, 24, 1);

    const size = ty >= 24 ? large : medium, high = size === large ? 14 : 10, broad = widthOf(WORD, size), my = whole((ty - 4) / 2);
    let lx = mid - half(broad);
    for (let i = 0; i < 5; i++) {   // the letters fall, and shake when the rope is pulled
      const p = part(t, 250 + i * 80, 260), shakes = t >= 1150 && t < 1400 ? whole(sine((t - 1150) * 1.4 + i * 60)) : 0;
      if (p > 0) put(canvas, lx, my - half(high) + down - whole((1 - jumps(p)) * 30) + shakes, WORD[i], size);
      lx += widthOf(WORD[i], size) + (size === large ? 2 : 1);
    }

    if (t >= 300) {   // the rope turns above the hat and then flies
      const q = part(t, 800, 300), fly = swings(q), arc = lift(fly * 180), turn = t * 0.9, hand = foot - 11;
      const rx = mix(13 + sine(turn * 0.7) * 2, half(broad) + 7, fly), ry = mix(4, half(high) + 3, fly);
      const x = mix(27 + sine(turn) * 4, mid, fly), y = mix(foot - 33 + sine(turn + 90) * 2, my + down, fly) - lift(q * 180) * 4;
      ring(x, y, rx, ry, sine(turn) * 3 * (1 - fly));
      const to = whole(x - rx * fly), end = whole(y + ry * (1 - fly));
      let px = 28, py = hand;
      for (let s = 1; s <= 8; s++) {
        const p = s / 8, nx = whole(mix(28, to, p)), ny = whole(mix(hand, end, p) + 20 * p * (1 - p) * arc);
        canvas.line(px, py, nx, ny, 1);
        px = nx; py = ny;
      }
    }

    const kx = whole(mix(-20, 17, slows(part(t, 0, 300)))), hat = foot - 13 + (pull ? 1 : 0) - (jump ? 2 : 0);
    mask.clear();
    koda(mask, kx, foot + 1, jump ? 'wink' : 'open', pull ? 0.6 : 0, -1);
    mask.fill(kx - 8, hat - 1, 18, 2); mask.fill(kx - 10, hat - 2, 3, 2); mask.fill(kx + 9, hat - 2, 3, 2);
    mask.fill(kx - 4, hat - 7, 10, 6); mask.fill(kx, hat - 7, 2, 1, false); mask.fill(kx - 4, hat - 3, 10, 1, false);
    edge(1, H); lay(H);
    words('Serendipity', medium, half(W + 6 - widthOf('Serendipity', medium)), ty, 1000, 'type');
    say(canvas, 1050, 80, 'rise');
  }

  // a record whose grooves become a line without an end
  function always() {
    const broad = widthOf('Always', large), tx = W - 2 - broad, ty = half(top) - 4, p = swings(part(t, 600, 500)), grow = slows(part(t, 0, 300)), turn = t * 0.36;
    const r = half(Math.min(W, H)) - 3, a = (tx - 9) / 2, b = Math.min(top / 2 - 3, a * 0.5), cx = mix(half(W), 3 + a, p), cy = mix(half(H), half(top) - 1, p);
    for (let i = 0; i < 4; i++) {
      let px = 0, py = 0;
      for (let d = 0; d <= 360; d += 6) {
        const x = whole(cx + sine(d + 90) * mix((r - i * 3) * grow, a - i * 0.6, p)), y = whole(cy + mix(sine(d) * (r - i * 3) * grow, sine(2 * d) * (b - i * 0.6), p));
        const gap = p < 1 && ((d - turn - i * 14) % 180 + 180) % 180 < 40;   // the light on it turns
        if (d > 0 && !gap) canvas.line(px, py, x, y, p < 0.8 ? 1 : 2);
        px = x; py = y;
      }
    }
    if (p >= 1 && t < 2300) {   // a bead that goes round and round
      const x = whole(cx + sine(turn + 90) * (a - 1)), y = whole(cy + sine(2 * turn) * (b - 1));
      canvas.spot(x, y, 9, false); canvas.spot(x, y, 5);
    }
    const label = widthOf(WORD, small), q = swings(part(t, 650, 400));   // the label of the record goes above the words
    const lx = whole(mix(half(W - label), tx + half(broad - label), q)), ly = whole(mix(half(H) - 3, ty - 10, q));
    if (q <= 0) ring(half(W), half(H), 17 * grow, 17 * grow, 0);
    if (t >= 200) { canvas.fill(lx - 1, ly - 1, label + 2, 9, false); put(canvas, lx, ly, WORD, small); }
    words('Always', large, tx, ty, 900, 'dust');
    say(canvas, 1050, 80, 'dust');
  }

  /** A half of the egg of 23 by 29, with teeth on its edge. */
  function shell(on, x, y, upper) {
    for (let dy = -15; dy <= 15; dy++) for (let dx = -12; dx <= 12; dx++) {
      const tooth = 2 - Math.abs((dx + 40) % 8 - 4);
      if (dx * dx * 225 + dy * dy * 144 < 32400 && (upper ? dy < tooth : dy >= tooth)) on.set(x + dx, y + dy);
    }
    for (let i = 0; i < 5; i++) {
      const dx = whole((chance(i + 20) - 0.5) * 15.6), dy = whole((i - 2) * 5.7);
      if (upper ? dy < -3 : dy > 3) on.fill(x + dx, y + dy, 2, 2, false);
    }
  }
  function butterfly(on, x, y, open) {   // open: how wide its wings are, 0 to 1
    const far = whole(2 + open * 3);
    for (let side = -1; side <= 1; side += 2) {
      ellipse(on, x + side * far, y - 2, 1 + open * 2.4, 3.4, 0); ellipse(on, x + side * (far - 1), y + 3, 1 + open * 1.4, 2.4, 0);
      if (open > 0.6) on.fill(x + side * far, y - 3, 1, 2, false);
      on.line(x, y - 4, x + 2 * side, y - 7, 1);
    }
    on.fill(x - 1, y - 4, 3, 10, false); on.fill(x, y - 4, 1, 9);
  }
  // a gecko out of an egg, and the letters and a butterfly with it
  function hatch() {
    const opens = 560;
    const base = top - 2 + whole((1 - swings(part(t, 700, 300))) * 16), egg = base - 15 + whole((1 - jumps(part(t, 0, 260))) * 50);
    const place = { x: 0, y: 0, wide: whole((W - 54) * 1.22) }, x0 = 32 - at(place, 26), y0 = base - half(top + at(place, 102)) - at(place, 36);
    for (let i = 0; i < 5; i++) {   // the letters jump out of it
      const p = part(t, opens + i * 80, 330);
      if (p <= 0.3) continue;
      place.x = whole(mix(14 - at(place, (LEFT[i] + RIGHT[i]) / 2), x0, slows(p)));
      place.y = y0 - whole(lift(p * 180) * 12) + whole((1 - p) * 10);
      letter(canvas, i, place);
    }
    if (t < opens) {
      const x = 14 + whole(sine(t * 1.8) * part(t, 200, 200) * 2), torn = whole(part(t, 300, 220) * 24) - 12;
      shell(canvas, x, egg, true); shell(canvas, x, egg, false);
      if (t >= 300) for (let dx = -12; dx <= torn; dx++) canvas.fill(x + dx, egg + 1 - Math.abs((dx + 40) % 8 - 4), 1, 2, false);
    } else {
      const q = part(t, opens, 400);
      gecko(canvas, 1, base - 28 + whole((1 - jumps(part(t, opens, 350))) * 22), t >= 1700 && t < 1850, 16);
      for (let i = 0; i + 3 < CURL.length; i += 2) canvas.line(CURL[i], base - CURL[i + 1], CURL[i + 2], base - CURL[i + 3], 1);
      shell(mask, 14, base - 15, false);
      edge(1, H); lay(H);
      for (let x = 9; x < 20; x += 10) { canvas.fill(x, base - 17, 5, 4, false); canvas.fill(x + 1, base - 17, 3, 3); }   // its hands on the edge
      if (q < 1) shell(canvas, 14, egg - whole(q * 70), true);   // the other half flies off
      if (t < opens + 300) for (let a = 0; a < 360; a += 30) {
        const r = 14 + (t - opens) / 14;
        canvas.fill(whole(14 + sine(a + 90) * r), whole(egg + sine(a) * r), 2, 2);
      }
    }
    const f = part(t, opens + 250, 650), flies = t < 2300;
    if (f > 0) {
      const x = whole(mix(14, W - 11, slows(f))), y = whole(mix(base - 20, 9, f) + lift(f * 180) * 26) + (flies ? whole(sine(t * 0.3)) : 0);
      mask.clear();
      butterfly(mask, x, y, flies ? 0.15 + 0.85 * lift(t * 0.55) : 1);
      edge(1, H); lay(H);
    }
    say(canvas, 1050, 80, 'rise');
  }

  // the gecko with a paper hat and a balloon for every letter
  function balloons() {
    const down = whole((1 - swings(part(t, 750, 300))) * 26), sway = t < 2300 ? 1 - part(t, 1000, 800) * 0.6 : 0, pitch = floor((W - 32) / 5), rest = 6 + half(top - 18) + down;
    const y = top - 25 + down + whole((1 - slows(part(t, 0, 400))) * 60) - whole(lift(part(t, 400, 300) * 180) * 6);
    let px = 24, py = y + 13;   // the cord goes from its hand up and along the balloons
    for (let i = 0; i < 5; i++) {
      const since = 250 + i * 100, bx = 32 + half(pitch) + i * pitch + whole(sine(t * 0.25 + i * 70) * sway);
      if (t < since) break;
      const by = whole(mix(H + 10, rest - i * down * 0.1 + sine(t * 0.2 + i * 90) * sway, slows(part(t, since, 500))));
      if (i === 0) { canvas.line(px, py, 27, by + 9, 1); px = 27; py = by + 9; }
      canvas.line(px, py, bx, by + 8, 1);
      px = bx; py = by + 8;
      ellipse(canvas, bx, by, 6.3, 6.4, 0); canvas.fill(bx - 1, by + 7, 3, 1);
      put(canvas, bx - half(widthOf(WORD[i], small)), by - 3, WORD[i], small, Infinity, false);
    }
    gecko(mask, 0, y, t >= 1700 && t < 1850, GECKO.length);
    edge(1, H); lay(H);
    if (t >= 480) {   // the hat falls on its head
      const fall = part(t, 480, 220), hat = y + 1 - whole((1 - fall * fall) * 40);
      mask.clear();
      for (let i = 0; i < 6; i++) mask.fill(14 - half(i + 1), hat - 5 + i, 2 * half(i + 1) + 1, 1);
      mask.fill(13, hat - 8, 3, 3);
      edge(1, H); lay(H);
      canvas.line(13, hat, 16, hat - 3, 1, false);
    }
    say(canvas, 1050, 80, 'rise');
  }

  ({ cables, steps, falling, line, cassette, fill, voltage, grains, hop, night, birthday, hundredth, dance, run, serendipity, always, hatch, balloons })[look]();
}
