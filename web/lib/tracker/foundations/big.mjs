// The twin of src/Ample.Tracker/Foundations/Big.cs, over BigInt. Written by hand. Never call this while playing: BigInts are garbage.
export const bigOf = (value) => BigInt(value);
export const bigMul = (a, b) => a * b;
export const bigAdd = (a, b) => a + b;
export const bigSub = (a, b) => a - b;

// a divided by b above 0, rounded down.
export const bigFloor = (a, b) => {
  const q = a / b;
  return Number(a % b < 0n ? q - 1n : q);
};
export const bigExact = (a, b) => a / b;

export const bigGcd = (a, b) => {
  let x = a < 0n ? -a : a, y = b < 0n ? -b : b;
  while (y !== 0n) [x, y] = [y, x % y];
  return x;
};
export const bigCompare = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

// a divided by b above 0, as a double with at least 20 bits behind the point.
export const bigRatio = (a, b) => Number((a << 24n) / b) / 16777216;
