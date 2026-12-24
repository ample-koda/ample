// The twin of src/Ample.Tracker/Text/Base64Text.cs: the same names, the same order of work, the same bits.

// Base64, the same in both languages.
export const Base64Text = {
  Letters: 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/',
};

// The bytes of a text; null when it is none.
export function base64TextRead(text) {
  let length = text.length;
  while (length > 0 && text[length - 1] === '=') length--;
  if (length % 4 === 1 || text.length - length > 2) return null;
  let bytes = new Uint8Array(Math.trunc(length / 4) * 3 + Math.max(0, length % 4 - 1));
  let buffer = 0, held = 0, n = 0;
  for (let i = 0; i < length; i++) {
    let v = Base64Text.Letters.indexOf(text[i]);
    if (v < 0) return null;
    buffer = ((buffer << 6) | v) & 0xFFFFFF;
    held += 6;
    if (held < 8) continue;
    held -= 8;
    bytes[n++] = ((buffer >> held) & 255);
  }

  return bytes;
}

// The text of bytes.
export function base64TextWrite(data) {
  let text = [];
  for (let i = 0; i < data.length; i += 3) {
    let left = data.length - i, v = (data[i] << 16) | ((left > 1 ? data[i + 1] : 0) << 8) | (left > 2 ? data[i + 2] : 0);
    text.push(Base64Text.Letters[v >> 18]);
    text.push(Base64Text.Letters[(v >> 12) & 63]);
    text.push(left > 1 ? Base64Text.Letters[(v >> 6) & 63] : '=');
    text.push(left > 2 ? Base64Text.Letters[v & 63] : '=');
  }

  return text.join('');
}
