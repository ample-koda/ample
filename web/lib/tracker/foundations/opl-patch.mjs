// The twin of src/Ample.Tracker/Foundations/Contract/OplPatch.cs,
// src/Ample.Tracker/Foundations/OplPatch.cs: the same names, the same order of work, the same bits.
import { numHex, numToHex } from './num.mjs';

// One named value of an FM patch: the word of the text form, its largest value, and a sentence.
export function oplField(name, max, help) {
  return { name, max, help };
}

// An FM sound of two operators (12 bytes) or four (24 bytes: two pairs). Bytes per pair: modulator and carrier in turn for
// tremolo-vibrato-multiplier, level, attack-decay, sustain-release and wave, then feedback and connection, then one spare byte.
export function oplPatch(bytes) {
  return { bytes };
}

// A patch from a file, with its name.
export class NamedPatch {
  // The patch.
  patch = null;
  // The name; empty when there is none.
  name = null;

  // Makes it.
  constructor(patch, name) {
    this.patch = patch;
    this.name = name;
  }
}

// The named values of FM patches, and the files and texts that hold one.
export const OplPatches = {
  // Per field: the byte (for the modulator; the carrier is the next one), the lowest bit, the number of bits.
  Layout: Int32Array.of(0, 0, 4, 2, 0, 6, 4, 4, 4, 4, 0, 4, 6, 4, 4, 6, 0, 4, 8, 0, 3, 2, 6, 2, 0, 7, 1, 0, 6, 1, 0, 5, 1, 0, 4, 1),
  Words: ['multiplier', 'level', 'attack', 'decay', 'sustain', 'release', 'wave', 'key-scale', 'tremolo', 'vibrato', 'sustained',
    'scale-rate'],
  Helps: ['frequency factor: 0 is a half, 11 is 10, 13 is 12, 14 and 15 are 15',
    'how much quieter, in steps of 0.75 dB; 63 is nearly silent', 'speed of the attack; 0 never starts', 'speed of the decay; 0 stays',
    'how much quieter the held level is, in steps of 3 dB', 'speed of the release; 0 goes on',
    'wave: sine, half sine, rectified, quarter, double sine, double rectified, square, sawtooth', 'less level for higher notes',
    'volume that moves 3.7 times a second', 'pitch that moves 6.1 times a second',
    '1 holds the level until the key goes up, 0 goes on to the release at once', 'a faster envelope for higher notes'],
};
// Every field, in the order of the editor.
OplPatches.Fields = oplPatchesMakeFields();

export function oplPatchesMakeFields() {
  let fields = new Array(52).fill(null);
  let n = 0;
  for (let pair = 0; pair < 2; pair++) {
    let behind = pair === 0 ? '' : '2';
    for (let side = 0; side < 2; side++) {
      for (let i = 0; i < 12; i++) {
        let part = side === 0 ? 'modulator' : 'carrier';
        fields[n++] = oplField(`${part}${behind}-${OplPatches.Words[i]}`, (1 << OplPatches.Layout[i * 3 + 2]) - 1, OplPatches.Helps[i]);
      }
    }

    fields[n++] = oplField(`feedback${behind}`, 7, 'how much of the modulator goes back into itself');
    fields[n++] = oplField(`additive${behind}`, 1, '1 adds the two operators, 0 lets the first one bend the second');
  }

  return fields;
}

// Whether a patch has four operators.
export function oplPatchesFourOperators(patch) { return patch.bytes.length >= 24; }

// The place of a field: byte times 64, lowest bit times 8, number of bits.
export function oplPatchesFind(field) {
  for (let i = 0; i < OplPatches.Fields.length; i++) {
    if (OplPatches.Fields[i].name !== field) continue;
    let pair = Math.trunc(i / 26), rest = i % 26;
    if (rest === 24) return (pair * 12 + 10) * 64 + 8 + 3;
    if (rest === 25) return (pair * 12 + 10) * 64 + 1;
    let side = Math.trunc(rest / 12), at = (rest % 12) * 3;
    return (pair * 12 + OplPatches.Layout[at] + side) * 64 + OplPatches.Layout[at + 1] * 8 + OplPatches.Layout[at + 2];
  }

  throw new RangeError(`There is no FM value named ${field}.`);
}

// A named value.
export function oplPatchesGet(patch, field) {
  let place = oplPatchesFind(field), at = Math.trunc(place / 64);
  return at >= patch.bytes.length ? 0 : (patch.bytes[at] >> (Math.trunc(place / 8) % 8)) & ((1 << (place % 8)) - 1);
}

// The patch with another value.
export function oplPatchesWith(patch, field, value) {
  let place = oplPatchesFind(field), at = Math.trunc(place / 64), shift = Math.trunc(place / 8) % 8, mask = (1 << (place % 8)) - 1;
  if (value < 0 || value > mask) throw new RangeError(`${field} is 0 to ${mask}, not ${value}.`);
  let bytes = new Uint8Array(at >= 12 ? 24 : Math.max(12, patch.bytes.length));
  for (let i = 0; i < patch.bytes.length; i++) bytes[i] = patch.bytes[i];
  bytes[at] = (((bytes[at] & ~(mask << shift)) | (value << shift)) & 255);
  return oplPatch([...bytes]);
}

// The bytes in hex, with spaces.
export function oplPatchesToHex(patch) {
  let text = [];
  for (let i = 0; i < patch.bytes.length; i++) {
    if (i > 0) text.push(' ');
    text.push(numToHex(patch.bytes[i], 2));
  }

  return text.join('');
}

// A patch from an .sbi or .s3i file or from hex text; null when it is none of them.
export function oplPatchesParse(data) {
  if (data.length >= 47 && oplPatchesStarts(data, 0, 'SBI')) return new NamedPatch(oplPatchesPiece(data, 36), oplPatchesLetters(data, 4,
    32));
  if (data.length >= 80 && data[0] >= 2 && data[0] <= 7 && oplPatchesStarts(data, 76,
    'SCRI')) return new NamedPatch(oplPatchesPiece(data, 16), oplPatchesLetters(data, 48, 28));
  if (data.length > 200) return null;
  let hex = '';
  for (let i = 0; i < data.length; i++) {
    let c = String.fromCharCode(data[i]);
    if (c === ' ' || c === ',' || c === '\n' || c === '\r' || c === '\t') continue;
    hex += c;
  }

  if (hex.length !== 24 && hex.length !== 48 && hex.length !== 22) return null;
  let bytes = new Uint8Array(hex.length === 48 ? 24 : 12);
  for (let i = 0; i * 2 < hex.length; i++) {
    let value = numHex(hex.slice(i * 2, i * 2 + 2));
    if (value < 0) return null;
    bytes[i] = (value & 255);
  }

  return new NamedPatch(oplPatch([...bytes]), '');
}

export function oplPatchesStarts(data, at, text) {
  for (let i = 0; i < text.length; i++) {
    if (data[at + i] !== text[i].charCodeAt(0)) return false;
  }

  return true;
}

export function oplPatchesPiece(data, at) {
  let bytes = new Uint8Array(12);
  for (let i = 0; i < 11; i++) bytes[i] = data[at + i];
  return oplPatch([...bytes]);
}

export function oplPatchesLetters(data, at, length) {
  let text = '';
  for (let i = 0; i < length && data[at + i] !== 0; i++) {
    let c = String.fromCharCode(data[at + i]);
    text += c >= ' ' && c <= '~' ? c : ' ';
  }

  return text.trim();
}
