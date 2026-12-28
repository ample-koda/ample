// The letters for a one-bit screen (M25): one drawing of 5 by 7 pixels per letter and 13 accents, and three larger sizes that are made from it. Latin letters with their accents, digits and
// signs; anything else is left out. Above the capitals there is room for the accents and below them for the descenders, so nothing is cut off.
// The twin of PixelFont (src/Ample.Serendipity/Screens/PixelFont.cs); both are held to spec-tests/twins/device-screens.json.

/** The sizes, by the height of a capital: 7, 10 (strokes of two), 14 and 28 (for a number). */
export const SIZE = { small: 0, medium: 1, large: 2, huge: 3 };
export const MOST_LETTERS = 200;
const ORIGIN = 3, RING = 0x30a, DOTS = 0x2026;

// code:width:rows, two hexadecimal digits a row from the top of a capital; rows 8 and 9 are below the line. 300 to 328 are the accents (their three rows are above it).
const DRAWINGS = '41:5:0E1111111F1111 42:5:1E11111E11111E 43:5:0E11101010110E 44:5:1E11111111111E 45:5:1F10101E10101F 46:5:1F10101E101010 47:5:0E11101711110F '
  + '48:5:1111111F111111 49:3:07020202020207 4A:5:0702020202120C 4B:5:11121418141211 4C:5:1010101010101F 4D:5:111B1515111111 4E:5:11111915131111 '
  + '4F:5:0E11111111110E 50:5:1E11111E101010 51:5:0E11111115120D 52:5:1E11111E141211 53:5:0F10100E01011E 54:5:1F040404040404 55:5:1111111111110E '
  + '56:5:11111111110A04 57:5:1111111515150A 58:5:11110A040A1111 59:5:1111110A040404 5A:5:1F01020408101F 30:5:0E11111111110E 31:5:040C040404040E '
  + '32:5:0E11010204081F 33:5:1F02040201110E 34:5:02060A121F0202 35:5:1F101E0101110E 36:5:0608101E11110E 37:5:1F010204080808 38:5:0E11110E11110E '
  + '39:5:0E11110F01020C 61:5:00000E010F110F 62:5:1010161911111E 63:5:00000E1110110E 64:5:01010D1311110F 65:5:00000E111F100E 66:4:03040E04040404 '
  + '67:5:00000F1111110F010E 68:5:10101619111111 69:1:01000101010101 6A:3:010001010101010502 6B:4:0808090A0C0A09 6C:2:02020202020201 6D:5:00001A15151515 '
  + '6E:5:00001619111111 6F:5:00000E1111110E 70:5:00001E1111111E1010 71:5:00000F1111110F0101 72:4:00000B0C080808 73:5:00000F100E011E 74:4:04040E04040403 '
  + '75:5:0000111111130D 76:5:00001111110A04 77:5:0000111115150A 78:5:0000110A040A11 79:5:0000111111110F010E 7A:5:00001F0204081F 20:3: 21:1:01010101010001 '
  + '22:3:0505 23:5:0A0A1F0A1F0A0A 24:5:040F140E051E04 25:5:18190204081303 26:5:0C12140815120D 27:1:0101 28:3:01020404040201 29:3:04020101010204 '
  + '2A:5:0004150E1504 2B:5:0004041F0404 2C:2:0000000000010102 2D:4:0000000F 2E:2:00000000000303 2F:5:01010204081010 3A:2:000303000303 '
  + '3B:2:0003030000010102 3C:4:01020408040201 3E:4:08040201020408 3D:4:00000F000F 3F:5:0E110102040004 40:5:0E11010D15150E 5B:3:07040404040407 '
  + '5C:5:10100804020101 5D:3:07010101010107 5E:5:040A11 5F:5:0000000000001F 60:2:0201 7B:3:01020204020201 7C:1:010101010101010101 7D:3:04020201020204 '
  + '7E:5:0000081502 B0:3:020502 2026:5:00000000000015 266D:4:08080A0D090A0C B7:1:00000001 B1:5:04041F0404001F '
  + 'B5:5:0000111111131D1010 DF:5:0C121214121116 C6:7:3F48487E48484F E6:7:000036093F4837 D8:5:0D121515150916 F8:5:00000D12150916 152:7:3F48484E48483F '
  + '153:7:000036494F4837 142:3:02020306020202 141:5:08080A0C18080F 111:5:0207020E12120E 110:5:0E09091D09090E 20AC:5:06091C081C0906 2665:5:000A1F1F0E04 '
  + '131:1:00000101010101 237:3:000001010101010502 300:2:0201 301:2:0102 302:3:0205 303:4:050A 304:3:0007 306:3:0502 307:1:0001 308:3:0005 30A:3:020502 '
  + '30B:4:050A 30C:3:0502 327:2:000000000000000102 328:2:000000000000000201';
// the letters that would close up when their strokes are made twice as wide
const WIDE = '4D:8:C3E7FFDBC3C3C3 57:8:C3C3C3DBFFE742 6D:8:0000F6DBDBDBDB 77:8:0000C3C3DBFF66 25:8:C3C60C183063C3 23:7:24247E247E2424 40:8:3C66033B6B6B3E '
  + '4E:7:6363737B6F6763 2A:6:000C2D1E2D0C 2026:8:0000000000DBDB C6:8:3F6C6C7F6C6C6F E6:8:0000761B7FD877 152:8:7FD8D8DFD8D87F 153:8:000076DBDFD877';
// signs that look like one of the letters
const SAME = '\u2019\'\u2018\'\u201C"\u201D"\u201E"\u00AB"\u00BB"\u2013-\u2014-'
  + String.fromCharCode(0x2212) + '-\u2010-\u2011-\u2022\u00B7\u00D7x\u03BC\u00B5\u266F#\u2764\u2665\u00A0 \u2009 \u202F \u3000 ';

const read = (drawings) => drawings.split(' ').filter(Boolean).map((one) => {
  const [code, width, bits] = one.split(':'), rows = new Array(9).fill(0);
  for (let i = 0; i * 2 < bits.length; i++) rows[i] = Number.parseInt(bits.slice(i * 2, i * 2 + 2), 16);
  return { code: Number.parseInt(code, 16), width: Number(width), rows };
});
const isCapital = (code) => code !== 0x35 && ((code >= 0x30 && code <= 0x39) || (code >= 0x41 && code <= 0x5a) || [0xc6, 0xd8, 0x152, 0x141, 0x110].includes(code));

// three of the seven rows twice (rows with a bar once), and every stroke one pixel wider
function taller(letter, own) {
  const from = own?.rows ?? letter.rows, rows = new Array(12).fill(0), accent = letter.code >= 0x300 && letter.code <= 0x36f, capital = isCapital(letter.code);
  let to = 0;
  for (let row = 0; row < from.length; row++) {
    const bits = own ? from[row] : from[row] | (from[row] << 1);
    rows[to++] = bits;
    if (!accent && (row === 1 || row === 5 || row === (capital ? 2 : 3))) rows[to++] = bits;
  }
  if (letter.below) { rows[10] = rows[7]; rows[11] = rows[8]; rows[7] = 0; rows[8] = 0; }
  return { ...letter, width: own?.width ?? letter.width + 1, rows };
}
// twice as large with smooth corners (the rule of EPX, also called Scale2x)
function double(letter) {
  const { width, rows: from } = letter, rows = new Array(from.length * 2).fill(0);
  const on = (x, y) => x >= 0 && x < width && y >= 0 && y < from.length && ((from[y] >> (width - 1 - x)) & 1) !== 0;
  for (let y = 0; y < from.length; y++) {
    for (let x = 0; x < width; x++) {
      const p = on(x, y), a = on(x, y - 1), b = on(x + 1, y), c = on(x - 1, y), d = on(x, y + 1), shift = (width - 1 - x) * 2;
      const one = c === a && c !== d && a !== b ? a : p, two = a === b && a !== c && b !== d ? b : p;
      const three = d === c && d !== b && c !== a ? c : p, four = b === d && b !== a && d !== c ? d : p;
      rows[y * 2] |= ((one ? 2 : 0) | (two ? 1 : 0)) << shift;
      rows[y * 2 + 1] |= ((three ? 2 : 0) | (four ? 1 : 0)) << shift;
    }
  }
  return { ...letter, width: width * 2, rows };
}

const small = read(DRAWINGS).map((d) => ({ ...d, tall: d.rows[0] !== 0, ring: d.code === RING, below: d.code === 0x327 || d.code === 0x328 }));
const wide = new Map(read(WIDE).map((d) => [d.code, d])), large = small.map(double);
const face = (letters, origin, capital, gap, lowMark, lowRing) => ({ letters, origin, capital, gap, lowMark, lowRing, height: origin + letters[0].rows.length });
const FACES = [
  face(small, ORIGIN, 7, 1, 2, 1), face(small.map((l) => taller(l, wide.get(l.code))), ORIGIN, 10, 1, 3, 2),
  face(large, ORIGIN * 2, 14, 2, 4, 2), face(large.map(double), ORIGIN * 4, 28, 4, 8, 4),
];
const INDEX = new Map(small.map((letter, i) => [letter.code, i])), indexOf = (sign) => INDEX.get(sign.codePointAt(0));
const SPACE = indexOf(' '), ELLIPSIS = INDEX.get(DOTS);

/** The rows of a line, with room for accents and descenders; the rows above a capital; the rows of a capital. */
export const lineHeight = (size) => FACES[size].height;
export const above = (size) => FACES[size].origin;
export const capital = (size) => FACES[size].capital;

const hidden = (code) => code < 0x20 || (code >= 0x7f && code <= 0x9f) || (code >= 0x200b && code <= 0x200f) || (code >= 0x2028 && code <= 0x202e)
  || (code >= 0x2060 && code <= 0x206f) || (code >= 0xfe00 && code <= 0xfe0f) || code === 0xfeff;

/**
 * The letters of a text from outside: { letters, marks }, at most MOST_LETTERS. White space is one space. Left out are control characters, marks that turn the
 * direction, a whole escape sequence of a terminal, and signs there is no drawing of: a box in their place reads as the digit 0. A text of only such signs is empty (`isReadable`).
 */
export function shape(text) {
  const letters = [], marks = [];
  const add = (from) => {
    let code = from;
    const last = letters.length - 1;
    if (code >= 0x300 && code <= 0x36f) {
      if (last < 0 || marks[last] >= 0 || lost || !INDEX.has(code)) return;
      marks[last] = INDEX.get(code);
      if (code < 0x327 && letters[last] === indexOf('i')) letters[last] = INDEX.get(0x131);   // an accent takes the place of the dot
      if (code < 0x327 && letters[last] === indexOf('j')) letters[last] = INDEX.get(0x237);
      return;
    }
    if (code === 9 || code === 10 || code === 13) code = 0x20;
    if (hidden(code)) return;
    const alike = code <= 0xffff ? SAME.indexOf(String.fromCharCode(code)) : -1;
    if (alike >= 0 && alike % 2 === 0) code = SAME.charCodeAt(alike + 1);
    const letter = INDEX.get(code);
    lost = letter === undefined;   // an accent on it goes with it
    if (lost) return;
    if (letter === SPACE && (last < 0 || letters[last] === letter)) return;
    letters.push(letter); marks.push(-1);
  };
  let taken = 0, lost = false, escape = 0;   // escape: 1 behind the sign ESC, 2 in a sequence up to its last letter, 3 in one up to its end sign
  for (const whole of String(text ?? '')) {
    if (++taken > MOST_LETTERS * 4 || letters.length >= MOST_LETTERS) break;
    const code = whole.codePointAt(0);
    if (code === 0x1b || code === 0x9b) { escape = code === 0x9b ? 2 : 1; continue; }
    if (escape === 1) { escape = whole === '[' ? 2 : whole === ']' ? 3 : 0; continue; }
    if (escape === 2) { if (code >= 0x40 && code <= 0x7e) escape = 0; continue; }
    if (escape === 3) { if (code === 7) escape = 0; continue; }
    for (const sign of whole.normalize('NFD')) add(sign.codePointAt(0));
  }
  while (letters.at(-1) === SPACE) { letters.pop(); marks.pop(); }
  return { letters: letters.slice(0, MOST_LETTERS), marks: marks.slice(0, MOST_LETTERS) };
}

/** Whether a screen can show something of a text. */
export const isReadable = (text) => shape(text).letters.length > 0;

/** How wide a shaped text is, without the space behind the last letter. */
export function textWidth(text, size) {
  const { letters, gap } = FACES[size];
  let width = 0;
  for (const letter of text.letters) width += letters[letter].width + gap;
  return Math.max(0, width - gap);
}

function paint(canvas, x, y, letter, on, left = -Infinity, right = Infinity) {
  for (let row = 0; row < letter.rows.length; row++) {
    let bits = letter.rows[row];
    for (let column = letter.width - 1; bits !== 0; column--, bits >>>= 1) {
      if ((bits & 1) && x + column >= left && x + column < right) canvas.set(x + column, y + row, on);
    }
  }
}

// a letter and its accent; the columns outside left and right are left out
function putLetter(canvas, x, y, { letters, origin, lowMark, lowRing }, letter, accent, on, left, right) {
  paint(canvas, x, y, letter, on, left, right);
  if (accent < 0) return;
  const mark = letters[accent], up = mark.below ? 0 : -origin + (letter.tall ? 0 : mark.ring ? lowRing : lowMark);
  paint(canvas, x + Math.trunc((letter.width - mark.width) / 2), y + up, mark, on, left, right);
}
/** Draws the part of a shaped text that is in a window of `room` pixels from x, after the text went `offset` to the left; nothing falls beside the window. */
export function drawTextPart(canvas, x, y, text, size, room, offset) {
  const face = FACES[size], right = x + room, beside = 4 * face.gap;   // an accent can stick out of a narrow letter
  let at = x - offset;
  for (let i = 0; i < text.letters.length && at < right + beside; i++) {
    const letter = face.letters[text.letters[i]];
    if (at + letter.width + beside > x) putLetter(canvas, at, y, face, letter, text.marks[i], true, x, right);
    at += letter.width + face.gap;
  }
}

/** Draws a shaped text with the top of its capitals at y (accents are above it); one wider than `most` is shortened and ends in three dots. Returns the pixels it took. */
export function drawText(canvas, x, y, text, size, most = Infinity, on = true) {
  const face = FACES[size], { letters, gap } = face, dots = letters[ELLIPSIS], cut = textWidth(text, size) > most, room = cut ? most - dots.width : Infinity;
  if (room < 0) return 0;
  let at = 0;
  for (let i = 0; i < text.letters.length; i++) {
    const letter = letters[text.letters[i]];
    if (cut && at + letter.width + gap > room) break;
    putLetter(canvas, x + at, y, face, letter, text.marks[i], on);
    at += letter.width + gap;
  }
  if (!cut) return Math.max(0, at - gap);
  paint(canvas, x + at, y, dots, on);
  return at + dots.width;
}
