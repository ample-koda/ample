// The twin of src/Ample.Tracker/Playing/DataWords.cs: the same names, the same order of work, the same bits.
import { int32BitsToSingle } from '../base.mjs';

// Numbers in the state of a plugin, which are written with the low byte first.

export function dataWordsInt(data, at) {
  return data[at] | (data[at + 1] << 8) | (data[at + 2] << 16) | (data[at + 3] << 24);
}

export function dataWordsFloat(data, at) {
  return int32BitsToSingle(dataWordsInt(data, at));
}

// A number with its high byte first.
export function dataWordsBig(data, at) { return (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3]; }

// Writes a number, low byte first.
export function dataWordsPut(data, at, value) {
  data[at] = ((value & 255) & 255);
  data[at + 1] = (((value >> 8) & 255) & 255);
  data[at + 2] = (((value >> 16) & 255) & 255);
  data[at + 3] = (((value >> 24) & 255) & 255);
}
