// The twin of src/Ample.Tracker/Playing/Wide.cs: the same names, the same order of work, the same bits.

// Whole numbers of 128 bits, positive, in eight numbers of 16 bits, the lowest first, inside a list. Allocates nothing.
export const Wide = {
  // How many places of the list a number takes.
  Size: 8,
};

// Puts a number below 2^53 in its place.
export function wideSet(a, at, value) {
  let rest = value;
  for (let i = 0; i < Wide.Size; i++) {
    a[at + i] = (rest % 65536);
    rest = Math.trunc(rest / 65536);
  }
}

// Copies a number.
export function wideCopy(a, from, b, to) {
  for (let i = 0; i < Wide.Size; i++) b[to + i] = a[from + i];
}

// a = a x value, with a value below 2^36.
export function wideMultiply(a, at, value) {
  let carry = 0;
  for (let i = 0; i < Wide.Size; i++) {
    let product = a[at + i] * value + carry;
    a[at + i] = (product % 65536);
    carry = Math.trunc(product / 65536);
  }
}

// a = a + b.
export function wideAdd(a, at, b, from) {
  let carry = 0;
  for (let i = 0; i < Wide.Size; i++) {
    let sum = a[at + i] + b[from + i] + carry;
    a[at + i] = sum & 65535;
    carry = sum >> 16;
  }
}

// a = a - b, where b is not larger.
export function wideSubtract(a, at, b, from) {
  let borrow = 0;
  for (let i = 0; i < Wide.Size; i++) {
    let left = a[at + i] - b[from + i] - borrow;
    borrow = left < 0 ? 1 : 0;
    a[at + i] = left + borrow * 65536;
  }
}

// -1, 0 or 1.
export function wideCompare(a, at, b, from) {
  for (let i = Wide.Size - 1; i >= 0; i--) {
    let left = a[at + i] - b[from + i];
    if (left !== 0) return left < 0 ? -1 : 1;
  }

  return 0;
}

// a = 2 a + bit.
export function wideDouble(a, at, bit) {
  let carry = bit;
  for (let i = 0; i < Wide.Size; i++) {
    let sum = a[at + i] * 2 + carry;
    a[at + i] = sum & 65535;
    carry = sum >> 16;
  }
}

// One bit of a number.
export function wideBit(a, at, bit) { return (a[at + (bit >> 4)] >> (bit & 15)) & 1; }
