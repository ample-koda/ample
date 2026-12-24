// The twin of src/Ample.Tracker/Playing/Bits.cs: the same names, the same order of work, the same bits.

// The bits of numbers, for a saved state: a word of a state is a whole number below 2^53, so a double takes two.

const wide = new Float64Array(1), halves = new Uint32Array(wide.buffer), single = new Float32Array(1),
  whole = new Uint32Array(single.buffer);
wide[0] = 1;
const top = halves[1] !== 0 ? 1 : 0;
export const bitsHigh = (value) => { wide[0] = value; return halves[top]; };
export const bitsLow = (value) => { wide[0] = value; return halves[1 - top]; };
export const bitsJoin = (high, low) => { halves[top] = high; halves[1 - top] = low; return wide[0]; };
export const bitsOfFloat = (value) => { single[0] = value; return whole[0]; };
export const bitsToFloat = (bits) => { whole[0] = bits; return single[0]; };
export const bitsOfHex = (text, at) => Number.parseInt(text.slice(at, at + 8), 16);
export function bitsSum(words, count) {
  let sum = 2166136261 | 0;
  for (let i = 0; i < count; i++) {
    sum = Math.imul(sum ^ (words[i] | 0), 16777619);
    sum = Math.imul(sum ^ (Math.floor(words[i] / 4294967296) | 0), 16777619);
  }
  return sum >>> 0;
}
