// The twin of src/Ample.Tracker/Model/Hashing.cs. Written by hand.
import { sha256 } from '../../sha256.mjs';

export const hashingHex = (bytes) => Array.from(sha256(bytes), (b) => b.toString(16).padStart(2, '0')).join('');

export const hashingOfText = (text) => hashingHex(new TextEncoder().encode(text));

export function hashingOfSamples(data) {
  const bytes = new Uint8Array(data.length * 2);
  for (let i = 0; i < data.length; i++) {
    bytes[i * 2] = data[i];
    bytes[i * 2 + 1] = data[i] >> 8;
  }
  return hashingHex(bytes);
}
