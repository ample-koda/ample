// The twin of src/Ample.Tracker/Foundations/Num.cs. Written by hand: both languages round to and from decimal in the same way.

// Whether a text is digits with at most one point and a minus in front, at most 64 characters.
export const numIsNumber = (text) => text.length <= 64 && /^-?(?:[0-9]+\.?[0-9]*|\.[0-9]+)$/.test(text);

export const numParse = (text) => (numIsNumber(text) ? Number(text) : NaN);

// The whole number in a text of digits (and a minus in front) of at most 9 digits, else the other value.
export const numInt = (text, otherwise) => (/^-?[0-9]{1,9}$/.test(text) ? Number(text) + 0 : otherwise);

// The value of a hex text of 1 to 8 digits, or -1.
export const numHex = (text) => (/^[0-9a-fA-F]{1,8}$/.test(text) ? parseInt(text, 16) : -1);

export const numToHex = (value, digits) => value.toString(16).toUpperCase().padStart(digits, '0');

export const numText = (value) => String(value);

// The shortest decimal that reads back to this double, never with an exponent.
export const numShortest = (value) => plain(String(value));

// The shortest decimal that reads back to this 32-bit float: the fewest digits, and of those the nearest.
export const numShortest32 = (value) => {
  const f = Math.fround(value);
  if (!Number.isFinite(f) || f === 0) return plain(String(f));
  for (let digits = 1; digits < 10; digits++) {
    const text = f.toPrecision(digits);
    if (Math.fround(Number(text)) === f) return plain(String(Number(toEven(f, text, digits))));
  }
  return plain(String(f));
};

// toPrecision rounds a tie away from zero, .NET to the even digit: 1.03515625 is 1.0351562 in both.
const toEven = (f, text, digits) => {
  const all = Math.abs(f).toPrecision(100).split('e')[0].replace('.', '').replace(/^0+/, '');
  if (!/^50*$/.test(all.slice(digits)) || Number(all[digits - 1]) % 2 !== 0) return text;
  const under = text.slice(0, text.search(/\d(?!.*\d)|\d(?=e)/)) + all[digits - 1] + (/e.*$/.exec(text)?.[0] ?? '');
  return Math.fround(Number(under)) === f ? under : text;
};

export const numFixed = (value, digits) => value.toFixed(digits);

const plain = (text) => {
  const e = text.indexOf('e');
  if (e < 0) return text === '-0' ? '0' : text;
  const minus = text[0] === '-';
  let digits = text.slice(minus ? 1 : 0, e);
  const point = digits.indexOf('.');
  const whole = (point < 0 ? digits.length : point) + Number(text.slice(e + 1));
  digits = digits.replace('.', '');
  let result;
  if (whole <= 0) result = '0.' + '0'.repeat(-whole) + digits;
  else if (whole >= digits.length) result = digits + '0'.repeat(whole - digits.length);
  else result = digits.slice(0, whole) + '.' + digits.slice(whole);
  return minus ? '-' + result : result;
};
