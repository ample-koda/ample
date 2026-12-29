// A picture of one bit per pixel, of any size, and the shapes to draw in it (M25). What falls outside is left out.
// The twin of PixelCanvas (src/Ample.Serendipity/Screens/PixelCanvas.cs); both are held to spec-tests/twins/device-screens.json.
const BAYER = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
// sin of 0 to 90 degrees, times 1024: whole numbers, so that every machine draws the same circle
const SINES = [
  0, 18, 36, 54, 71, 89, 107, 125, 143, 160, 178, 195, 213, 230, 248, 265, 282, 299, 316, 333, 350, 367, 384, 400, 416, 433, 449, 465, 481, 496, 512, 527, 543,
  558, 573, 587, 602, 616, 630, 644, 658, 672, 685, 698, 711, 724, 737, 749, 761, 773, 784, 796, 807, 818, 828, 839, 849, 859, 868, 878, 887, 896, 904, 912, 920,
  928, 935, 943, 949, 956, 962, 968, 974, 979, 984, 989, 994, 998, 1002, 1005, 1008, 1011, 1014, 1016, 1018, 1020, 1022, 1023, 1023, 1024, 1024,
];
export const MOST_SIDE = 1024;

/** The sine of a whole degree times a length, rounded to whole pixels. */
export function around(degree, length) {
  const turn = ((degree % 360) + 360) % 360, half = turn % 180, sine = SINES[half <= 90 ? half : 180 - half];
  const size = (sine * length + 512) >> 10;
  return turn >= 180 ? -size : size;
}

/** The sine of a degree, on a straight line between two whole ones: the same number on every machine. */
export function sine(degree) {
  const turn = ((degree % 360) + 360) % 360, half = turn % 180, place = half <= 90 ? half : 180 - half, low = Math.floor(place);
  const size = (SINES[low] + (SINES[Math.min(90, low + 1)] - SINES[low]) * (place - low)) / 1024;
  return turn >= 180 ? -size : size;
}

export class PixelCanvas {
  /** All dark. */
  constructor(width, height) {
    if (!(width >= 1 && height >= 1 && width <= MOST_SIDE && height <= MOST_SIDE)) throw new RangeError('The canvas has no such size.');
    this.width = width; this.height = height;
    this.cells = new Uint8Array(width * height);   // row by row: 1 is lit
  }
  clear() { this.cells.fill(0); }
  copyFrom(other) { this.cells.set(other.cells); }
  same(other) {
    if (!other || other.width !== this.width || other.height !== this.height) return false;
    for (let i = 0; i < this.cells.length; i++) if (this.cells[i] !== other.cells[i]) return false;
    return true;
  }
  at(x, y) { return x >= 0 && y >= 0 && x < this.width && y < this.height && this.cells[y * this.width + x] !== 0; }
  set(x, y, on = true) { if (x >= 0 && y >= 0 && x < this.width && y < this.height) this.cells[y * this.width + x] = on ? 1 : 0; }
  fill(x, y, width, height, on = true) {
    const left = Math.max(0, x), right = Math.min(this.width, x + width);
    if (right <= left) return;
    for (let row = Math.max(0, y); row < Math.min(this.height, y + height); row++) this.cells.fill(on ? 1 : 0, row * this.width + left, row * this.width + right);
  }
  /** The outline of a rectangle. */
  frame(x, y, width, height) {
    this.fill(x, y, width, 1); this.fill(x, y + height - 1, width, 1); this.fill(x, y, 1, height); this.fill(x + width - 1, y, 1, height);
  }
  /** Turns lit into dark and dark into lit. */
  invert(x, y, width, height) {
    for (let row = Math.max(0, y); row < Math.min(this.height, y + height); row++) {
      for (let column = Math.max(0, x); column < Math.min(this.width, x + width); column++) this.cells[row * this.width + column] ^= 1;
    }
  }
  /** A grey rectangle: of every sixteen pixels, `level` (0 to 16) are lit. */
  dither(x, y, width, height, level) {
    for (let row = Math.max(0, y); row < Math.min(this.height, y + height); row++) {
      for (let column = Math.max(0, x); column < Math.min(this.width, x + width); column++) {
        if (BAYER[(row & 3) * 4 + (column & 3)] < level) this.cells[row * this.width + column] = 1;
      }
    }
  }
  /** A round spot: 1 is a pixel, 2 is two by two, 3 is a cross, more is a disc of an odd width. */
  spot(x, y, size, on = true) {
    if (size <= 2) { this.fill(x, y, size, size, on); return; }
    const half = Math.trunc(size / 2), far = size * size - 1;   // in half pixels: (2dx)^2 + (2dy)^2 < size^2 - 1
    for (let dy = -half; dy <= half; dy++) for (let dx = -half; dx <= half; dx++) if (4 * (dx * dx + dy * dy) < far) this.set(x + dx, y + dy, on);
  }
  /** A line of round spots. */
  line(x0, y0, x1, y1, size = 1, on = true) {
    const dx = Math.abs(x1 - x0), dy = -Math.abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
    let error = dx + dy;
    for (let left = dx - dy; left >= 0; left--) {
      this.spot(x0, y0, size, on);
      if (x0 === x1 && y0 === y1) return;
      const twice = 2 * error;
      if (twice >= dy) { error += dy; x0 += sx; }
      if (twice <= dx) { error += dx; y0 += sy; }
    }
  }
  /** A part of a circle, clockwise; 0 degrees is up. */
  arc(x, y, radius, size, from, to) {
    for (let degree = from; degree <= to; degree++) this.spot(x + around(degree, radius), y - around(degree + 90, radius), size);
  }
  /** A number for the whole picture (FNV-1a over the pixels, row by row). */
  hash() {
    let hash = 2166136261;
    for (const cell of this.cells) hash = Math.imul(hash ^ cell, 16777619) >>> 0;
    return hash >>> 0;
  }
  /** The picture as text: a line per row, # for lit and . for dark. */
  rows() { return Array.from({ length: this.height }, (_, y) => Array.from({ length: this.width }, (__, x) => (this.at(x, y) ? '#' : '.')).join('')); }
}
