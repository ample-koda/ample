// The memory of the MIDI monitor (M25, contract part 8): every message as one row, at most 20,000 of them, with filters. Pure: no page, no timers.
import { readLive } from './midi-message.mjs';

export const MOST_KEPT = 20_000, MOST_SHOWN = 500;
const NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'], pitchName = (note) => `${NAMES[note % 12]}${Math.floor(note / 12) - 1}`;
const TYPES = {
  on: 'Note on', off: 'Note off', pressure: 'Key pressure', 'channel-pressure': 'Pressure', control: 'Controller', program: 'Program', bend: 'Bend', clock: 'Clock', start: 'Start',
  continue: 'Continue', stop: 'Stop', position: 'Song position', sysex: 'SysEx', picture: 'Display', other: 'Other',
};
export const TYPE_NAMES = Object.entries(TYPES);
const signed = (value, digits) => `${value > 0 ? '+' : ''}${value.toFixed(digits)}`;
function words(m, length, range) {
  switch (m.kind) {
    case 'on': case 'off': return `${pitchName(m.number)}  velocity ${m.value}`;
    case 'pressure': return `${pitchName(m.number)}  pressure ${m.value}`;
    case 'channel-pressure': return `pressure ${m.value}`;
    case 'control': return `CC ${m.number}  ${m.value}`;
    case 'program': return `program ${m.value + 1}`;
    case 'bend': { const part = (m.value - 8192) / (m.value > 8192 ? 8191 : 8192); return part === 0 ? 'middle' : `${signed(part * 100, 0)} % (${signed(part * range, 2)} st)`; }
    case 'position': return `beat ${m.value / 4 + 1}`;
    case 'sysex': case 'picture': return `${length} bytes`;
    default: return '';
  }
}
const MOST_BYTES = 64;   // a picture for a display has 1225: the memory keeps its start
export const hexOf = (bytes) => Array.from(bytes.slice(0, MOST_BYTES), (byte) => byte.toString(16).toUpperCase().padStart(2, '0')).join(' ') + (bytes.length > MOST_BYTES ? ' …' : '');

/** A picture that AMPLE sends to the display of a Launchkey, twenty a second: as the clock it is left out unless it is asked for. */
const isPicture = (bytes) => bytes.length > 1000 && bytes[1] === 0x00 && bytes[2] === 0x20 && bytes[3] === 0x29 && bytes[6] === 0x09;

/** One message as a row: { id, at (seconds since the start), out, device, channel, kind, type, data, bytes }. range: semitones of a whole bend. */
export function rowOf(id, at, device, bytes, out, range = 2) {
  const m = bytes[0] === 0xf0 ? { kind: out && isPicture(bytes) ? 'picture' : 'sysex', channel: 0 } : readLive(bytes) ?? { kind: 'other', channel: 0 };
  return { id, at, out, device, channel: m.channel, kind: m.kind, type: TYPES[m.kind], data: words(m, bytes.length, range), bytes: hexOf(bytes) };
}
/** createMidiLog(): add(row) keeps the newest; shown(filter) the last rows that pass it; filter: { device, channel (0 all), kind, clock, find }. */
export function createMidiLog(most = MOST_KEPT) {
  const rows = new Array(most);
  let count = 0;
  const isRare = (row) => row.kind !== 'clock' && row.kind !== 'picture';
  const passes = (row, { device = '', channel = 0, kind = '', clock = false, find = '' }) => (clock || isRare(row)) && (!device || row.device === device) && (!channel || row.channel === channel)
    && (!kind || row.kind === kind) && (!find || `${row.device} ${row.type} ${row.data} ${row.bytes}`.toLowerCase().includes(find.toLowerCase()));
  return {
    get count() { return count; },
    add(row) { rows[count % most] = row; count++; },
    clear() { rows.fill(undefined); count = 0; },
    /** { rows, hidden }: the last `limit` rows up to message number `until` that pass, and how many of the kept ones do not. */
    shown(filter = {}, until = count, limit = MOST_SHOWN) {
      const from = Math.max(0, count - most), found = [];
      let passed = 0;
      for (let i = until - 1; i >= from; i--) { const row = rows[i % most]; if (!row || !passes(row, filter)) continue; passed++; if (found.length < limit) found.push(row); }
      return { rows: found.reverse(), hidden: Math.max(0, until - from) - passed };
    },
  };
}
/** Rows as text with a head line, a tab between the columns. */
export const asText = (rows) => ['Time\tDirection\tDevice\tChannel\tType\tData\tBytes', ...rows.map((row) => [row.at.toFixed(3), row.out ? 'out' : 'in', row.device, row.channel || '', row.type, row.data, row.bytes]
  .map((cell) => String(cell).replace(/[\t\r\n]/g, ' ')).join('\t'))].join('\n');
