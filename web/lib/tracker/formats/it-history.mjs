// The twin of src/Ample.Tracker/Formats/ItHistory.cs: the same names, the same order of work, the same bits.
import { itReaderSession } from './it-reader.mjs';
import { numInt } from '../foundations/num.mjs';

// The edit history of an IT file: when a session was, and how long. In the model it is a line of text.

// The date, the time and the length in ticks of 18.2 a second; empty when the line is not one.
export function itHistoryNumbers(line) {
  let parts = [];
  let number = '', all = line + ' ';
  for (let i = 0; i < all.length; i++) {
    let c = all[i];
    if (c >= '0' && c <= '9' && number.length < 12) {
      number += c;
      continue;
    }

    if (number.length === 0) return [];
    parts.push(numInt(number, 0));
    number = '';
  }

  if (parts.length !== 8 || line.length < 20) return [];
  let date = (parts[0] - 1980) * 512 + parts[1] * 32 + parts[2], time = parts[3] * 2048 + parts[4] * 32 + Math.trunc(parts[5] / 2);
  let run = (Math.trunc(Math.floor((parts[6] + parts[7] / 100.0) * 18.2 + 0.5)) + 0);
  return date < 0 || date > 65535 || time > 65535 || run > 0xFFFFFFFF ? [] : [date, time, run];
}

// The line as it comes back from a file; empty when it cannot be written.
export function itHistoryBack(line) {
  let n = itHistoryNumbers(line);
  return n.length === 0 ? '' : itReaderSession(n[0], n[1], n[2]);
}
