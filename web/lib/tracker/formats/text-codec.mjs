// The twin of src/Ample.Tracker/Formats/TextCodec.cs: the same names, the same order of work, the same bits.

// The character set of a file.
export const CodePage = Object.freeze({
  // Latin-1: MOD.
  Latin1: 0,
  // Code page 437: S3M and IT.
  Dos: 1,
  // Windows 1252: XM and what OpenMPT writes.
  Windows: 2,
  // UTF-8, where OpenMPT says so.
  Utf8: 3,
});

// A text as bytes for a file.
export class EncodedText {
  // The bytes, filled up with zeros to the length of the field.
  data = null;
  // How many characters did not fit, by their kind or by the length.
  lost = 0;

  // Makes it.
  constructor(data, lost) {
    this.data = data;
    this.lost = lost;
  }
}

// Texts of files, by tables of our own. Control characters show as the Unicode pictures of them, so that a writer can put them back.
export const TextCodec = {
  DosHigh: 'ÇüéâäàåçêëèïîìÄÅÉæÆôöòûùÿÖÜ¢£¥₧ƒáíóúñÑªº¿⌐¬½¼¡«»░▒▓│┤╡╢╖╕╣║╗╝╜╛┐└┴┬├─┼╞╟╚╔╩╦╠═╬╧╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀αßΓπΣσµτΦΘΩδ∞φε∩≡±≥≤⌠⌡÷≈°∙·√ⁿ²■\u00A0',
  WindowsHigh: '€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008DŽ\u008F\u0090‘’“”•–—˜™š›œ\u009DžŸ',
};

// The character of a byte.
export function textCodecCharOf(value, page) {
  if (value < 32) return String.fromCharCode((0x2400 + value));
  if (value === 127) return '\u2421';
  if (value < 128) return String.fromCharCode(value);
  if (page === CodePage.Dos) return TextCodec.DosHigh[value - 128];
  if (page === CodePage.Windows && value < 160) return TextCodec.WindowsHigh[value - 128];
  return String.fromCharCode(value);
}

// The byte of a character, -1 when the set does not have it.
export function textCodecByteOf(c, page) {
  let code = c.charCodeAt(0);
  if (code >= 0x2401 && code < 0x2420) return code - 0x2400;
  if (code === 0x2421) return 127;
  if (code >= 32 && code < 127) return code;
  for (let b = 128; b < 256; b++) {
    if (textCodecCharOf(b, page) === c) return b;
  }

  return -1;
}

// A text from bytes. What stands after the last character that shows is dropped; a zero inside becomes a space.
export function textCodecDecode(bytes, page) {
  let end = bytes.length;
  while (end > 0 && (bytes[end - 1] === 0 || bytes[end - 1] === 32)) end--;
  if (page === CodePage.Utf8) return textCodecUtf8(bytes.subarray(0, end).slice());
  let text = [];
  for (let i = 0; i < end; i++) text.push(bytes[i] === 0 ? ' ' : textCodecCharOf(bytes[i], page));
  return text.join('');
}

// A field of a file as a text.
export function textCodecField(b, at, length, page) { return textCodecDecode(b.take(at, length), page); }

// A field that ends at its first zero.
export function textCodecStop(b, at, length, page) {
  let n = 0, there = b.left(at, length);
  while (n < there && b.u8(at + n) !== 0) n++;
  return textCodecDecode(b.take(at, n), page);
}

// A message: a carriage return, a line feed or both end a line.
export function textCodecMessage(bytes, page) {
  let end = bytes.length;
  while (end > 0 && (bytes[end - 1] === 0 || bytes[end - 1] === 32)) end--;
  let text = [];
  for (let i = 0; i < end; i++) {
    let c = bytes[i];
    if (c === 10 && i > 0 && bytes[i - 1] === 13) continue;
    if (c === 13 || c === 10) text.push('\n');
    else text.push(c === 0 ? ' ' : c === 9 ? '\t' : textCodecCharOf(c, page));
  }

  return text.join('');
}

export const textCodecUtf8 = (bytes) => new TextDecoder('utf-8', { ignoreBOM: true }).decode(bytes);

export const textCodecUtf8Bytes = (text) => new TextEncoder().encode(text);

// A text as the bytes of a field with a fixed length.
export function textCodecEncode(text, page, length) {
  let bytes = new Uint8Array(length);
  let lost = 0, n = 0;
  for (let i = 0; i < text.length; i++) {
    let code = text[i].charCodeAt(0);
    if (code >= 0xDC00 && code < 0xE000) continue;
    if (n >= length) {
      lost++;
      continue;
    }

    let value = textCodecByteOf(text[i], page);
    if (value < 0) {
      lost++;
      value = '?'.charCodeAt(0);
    }

    bytes[n++] = (value & 255);
  }

  return new EncodedText(bytes, lost);
}

// A message as bytes, its lines ended by a carriage return, with a zero at the end.
export function textCodecEncodeMessage(text, page) {
  let bytes = new Uint8Array(text.length + 1);
  let lost = 0, n = 0;
  for (let i = 0; i < text.length; i++) {
    let code = text[i].charCodeAt(0);
    if (code >= 0xDC00 && code < 0xE000) continue;
    let value = code === 10 ? 13 : code === 9 ? 9 : textCodecByteOf(text[i], page);
    if (value < 0) {
      lost++;
      value = '?'.charCodeAt(0);
    }

    bytes[n++] = (value & 255);
  }

  return new EncodedText(bytes.subarray(0, n + 1).slice(), lost);
}
