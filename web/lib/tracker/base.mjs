// Small parts that the files of web/lib/tracker/ share. Written by hand.

// A failure while playing, with the code that C# throws as an AmpleException (AMP5800 to AMP5809).
export class TrackerFailure extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'TrackerFailure';
    this.code = code;
  }
}

// Stops when an AbortSignal says so; null is no signal. The twin of CancellationToken.ThrowIfCancellationRequested.
export function checkToken(token) {
  if (token && token.aborted) throw token.reason ?? new DOMException('The work was stopped.', 'AbortError');
}

// Whether two records, lists or plain values are the same in everything, as C# compares records and spans.
export function same(a, b) {
  if (a === b) return true;
  if (typeof a !== 'object' || typeof b !== 'object' || a === null || b === null) return a !== a && b !== b;
  if (Array.isArray(a) || ArrayBuffer.isView(a)) {
    if (a.length !== b.length) return false;
    for (let i = 0; i < a.length; i++) if (!same(a[i], b[i])) return false;
    return true;
  }
  for (const key in a) if (!same(a[key], b[key])) return false;
  return true;
}

// A number of 32 bits and its bits, as BitConverter gives them in C#.
const word = new DataView(new ArrayBuffer(8));
export function int32BitsToSingle(bits) {
  word.setInt32(0, bits);
  return word.getFloat32(0);
}
export function singleToInt32Bits(value) {
  word.setFloat32(0, value);
  return word.getInt32(0);
}

// Adds to a set, and says whether it was not there yet, as HashSet.Add does in C#.
export function addTo(set, value) {
  const fresh = !set.has(value);
  set.add(value);
  return fresh;
}

// Refuses a number outside its range, as the ThrowIf helpers of C# do.
export function needRange(good, name) {
  if (!good) throw new RangeError(`${name} is out of its range.`);
}
