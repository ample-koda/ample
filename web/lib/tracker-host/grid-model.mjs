// The state of the pattern grid: where the cursor is, what is selected, and what is typed with. It draws nothing, reads no clock and changes no text: every function
// gives a new state and, when the song must change, the command for it. The twin of src/Ample.Serendipity/Tracker/TrackerGridModel.cs (and .Typing.cs), tested with
// the same corpus (spec-tests/tracker-ui/grid.json). Channels count from 1; columns are 0 note, 1 instrument, 2 volume, 3 effect, 4 parameter.
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerNoteIsParameter } from '../tracker/model/cell.mjs';
import { TrackerColumn } from '../tracker/text/options.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';
import { FORMAT_NAMES, cellAt, cellWords, effectLine, paramHex, readWords, signProblem, spokenCell, two } from './cells.mjs';
import { centered, inView } from './grid-layout.mjs';

export { TrackerColumn };
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
/** The names of the columns in a command (JSON). */
export const COLUMN_WORDS = Object.freeze(['note', 'instrument', 'volume', 'effect', 'param']);

/** The state at the start, with some values set. */
export const gridState = (init = {}) => Object.freeze({
  sequence: 0, order: 0, pattern: 0, row: 0, channel: 1, column: 0, nibble: 0, selection: null, octave: 4, editStep: 1, instrument: 1, record: false,
  follow: true, keepTiming: false, wrapOrders: false, chordChannels: 4, rowsShown: 32, channelsShown: 8, firstRow: 0, firstChannel: 0, ...init,
});
const step = (next, command = null, status = '', notes = []) => ({ next, command, status, notes, refused: command === null && status !== '' });
const change = (state, more) => Object.freeze({ ...state, ...more });

// the rows and channels of a pattern; one that is not there is an empty row
function shape(module, pattern) {
  const p = module.patterns[pattern];
  return p ? { rows: Math.max(1, p.rows), channels: Math.max(1, p.channels) } : { rows: 1, channels: Math.max(1, module.channels.length) };
}

export const rowsOf = (state, module) => shape(module, state.pattern).rows;
export const channelsOf = (state, module) => shape(module, state.pattern).channels;
export const cellOf = (state, module) => cellAt(module, state.pattern, state.row, state.channel);

/** The place in the order list before or after one, over the skip and end marks; -1 when there is none. */
export function nextOrder(module, sequence, order, direction) {
  const orders = module.sequences[sequence]?.orders ?? [];
  for (let at = order + direction; at >= 0 && at < orders.length; at += direction) if (orders[at] < module.patterns.length) return at;
  return -1;
}

/** How heavy the line of a row is: 2 at a bar, 1 at a beat, 0 between. */
export function accent(module, pattern, row) {
  const p = module.patterns[pattern];
  if (!p) return 0;
  const beat = p.rowsPerBeat || module.profile.rowsPerBeat, bar = p.rowsPerMeasure || module.profile.rowsPerMeasure;
  return bar > 0 && row % bar === 0 ? 2 : beat > 0 && row % beat === 0 ? 1 : 0;
}

const seen = (state, { rows, channels }) => change(state, {
  firstRow: inView(state.firstRow, state.row, state.rowsShown, rows),
  firstChannel: inView(state.firstChannel, state.channel - 1, state.channelsShown, channels),
});

/** The state after the module changed: every number is inside it again. */
export function inside(state, module) {
  const pattern = clamp(state.pattern, 0, Math.max(0, module.patterns.length - 1)), size = shape(module, pattern), s = state.selection;
  const row = (n) => clamp(n, 0, size.rows - 1), channel = (n) => clamp(n, 1, size.channels);
  return seen(change(state, {
    sequence: clamp(state.sequence, 0, Math.max(0, module.sequences.length - 1)), pattern, row: row(state.row), channel: channel(state.channel),
    octave: clamp(state.octave, 0, 9), editStep: clamp(state.editStep, 0, 64), chordChannels: clamp(state.chordChannels, 1, 32),
    selection: s && s.pattern === pattern ? { ...s, row1: row(s.row1), row2: row(s.row2), channel1: channel(s.channel1), channel2: channel(s.channel2) } : null,
  }), size);
}

/** Shows an order (a double click on it, or the playing song); the same state when the order is a mark. */
export function goTo(state, module, order, row) {
  const pattern = module.sequences[state.sequence]?.orders[order];
  if (pattern === undefined || pattern >= module.patterns.length) return state;
  return inside(change(state, { order, pattern, row, nibble: 0, selection: pattern === state.pattern ? state.selection : null }), module);
}

// rows down (or up); past an end it goes on in the next order only when the setting says so
function down(state, module, count) {
  const size = shape(module, state.pattern), row = state.row + count;
  if (state.wrapOrders && (row < 0 || row >= size.rows)) {
    const order = nextOrder(module, state.sequence, state.order, count < 0 ? -1 : 1);
    if (order >= 0) {
      const other = shape(module, module.sequences[state.sequence].orders[order]).rows;
      return goTo(state, module, order, row < 0 ? Math.max(0, other + row) : Math.min(row - size.rows, other - 1));
    }
  }
  return seen(change(state, { row: clamp(row, 0, size.rows - 1) }), size);
}

function moved(state, module, dx, dy, unit) {
  const size = shape(module, state.pattern);
  let next = change(state, { nibble: 0 });
  if (unit === 'column') {
    const at = clamp((state.channel - 1) * 5 + state.column + dx, 0, size.channels * 5 - 1);
    next = change(next, { channel: Math.floor(at / 5) + 1, column: at % 5 });
  } else if (unit === 'channel') {
    next = change(next, { channel: clamp(state.channel + dx, 1, size.channels) });
  } else if (unit === 'edge') {
    next = change(next, {
      row: dy < 0 ? 0 : dy > 0 ? size.rows - 1 : state.row, channel: dx < 0 ? 1 : dx > 0 ? size.channels : state.channel,
    });
  } else if (unit === 'order') {
    const order = nextOrder(module, state.sequence, state.order, dx < 0 ? -1 : 1);
    return order < 0 || dx === 0 ? next : goTo(next, module, order, state.row);
  } else {
    return down(next, module, dy * (unit === 'page' ? 16 : 1));
  }
  return seen(next, size);
}

/** Moves the cursor and lets the selection go. unit: column, row, page (16 rows), channel, edge (first or last), order. */
export const move = (state, module, dx, dy, unit) => change(moved(state, module, dx, dy, unit), { selection: null });

const anchored = (state, next) => change(next, {
  selection: {
    ...(state.selection ?? { pattern: state.pattern, row1: state.row, channel1: state.channel, column1: state.column }),
    row2: next.row, channel2: next.channel, column2: next.column,
  },
});

/** Moves the cursor and takes the selection along; a new selection begins at the cursor. A selection stays in one pattern. */
export function extend(state, module, dx, dy, unit) {
  if (unit === 'order') return state;
  return anchored(state, change(moved(change(state, { wrapOrders: false }), module, dx, dy, unit), { wrapOrders: state.wrapOrders }));
}

/** Puts the cursor at a place, as a click does; more (Shift, or dragging) takes the selection there. */
export function click(state, module, place, more = false) {
  const size = shape(module, state.pattern);
  const next = change(state, {
    row: clamp(place.row, 0, size.rows - 1), channel: clamp(place.channel, 1, size.channels), column: place.column, nibble: 0,
  });
  return seen(more ? anchored(state, next) : change(next, { selection: null }), size);
}

const sameSelection = (a, b) => !!a && a.pattern === b.pattern && a.row1 === b.row1 && a.channel1 === b.channel1 && a.column1 === b.column1
  && a.row2 === b.row2 && a.channel2 === b.channel2 && a.column2 === b.column2;

/** Selects the channel under the cursor; once more, the whole pattern. */
export function selectMore(state, module) {
  const { rows, channels } = shape(module, state.pattern);
  const channel = { pattern: state.pattern, row1: 0, channel1: state.channel, column1: 0, row2: rows - 1, channel2: state.channel, column2: 4 };
  const pattern = { ...channel, channel1: 1, channel2: channels };
  return change(state, { selection: sameSelection(state.selection, channel) || sameSelection(state.selection, pattern) ? pattern : channel });
}

/** The state while the song plays: with follow on, the playing row is under the cursor and in the middle. */
export function following(state, module, playing) {
  if (!state.follow) return state;
  const next = state.order === playing.order && state.pattern === playing.pattern
    ? change(state, { row: playing.row }) : goTo(state, module, playing.order, playing.row);
  const { rows } = shape(module, next.pattern);
  return change(next, { row: clamp(next.row, 0, rows - 1), firstRow: centered(playing.row, state.rowsShown, rows) });
}

/** What a command works on: the selection from its upper left to its lower right corner, or the cell (whole) or column under the cursor. */
export function rangeOf(state, whole = true) {
  const s = state.selection, { pattern, row, channel, column } = state;
  if (s) {
    const turn = s.channel1 > s.channel2 || (s.channel1 === s.channel2 && s.column1 > s.column2);
    return {
      pattern: s.pattern, row1: Math.min(s.row1, s.row2), channel1: turn ? s.channel2 : s.channel1, column1: turn ? s.column2 : s.column1,
      row2: Math.max(s.row1, s.row2), channel2: turn ? s.channel1 : s.channel2, column2: turn ? s.column1 : s.column2,
    };
  }
  const effect = column >= TrackerColumn.Effect;
  return {
    pattern, row1: row, channel1: channel, column1: whole ? 0 : effect ? 3 : column, row2: row, channel2: channel, column2: whole || effect ? 4 : column,
  };
}

/** A range as a command writes it: its columns are words. */
export const selectionJson = (s) => ({ ...s, column1: COLUMN_WORDS[s.column1], column2: COLUMN_WORDS[s.column2] });

/** What the status line says about the cursor. */
export function statusLine(state, module) {
  const cell = cellOf(state, module);
  const note = cell.note === TrackerNote.None ? 'note empty' : `note ${cellCodec.noteName(cell.note).trimEnd()}`;
  return `Row ${two(state.row)}, channel ${state.channel}, ${note}. ${effectLine(cell, module.profile.format)}`;
}

/** The cursor as a screen reader says it. */
export const spoken = (state, module) => `Row ${state.row}, channel ${state.channel}, ${spokenCell(cellOf(state, module), module.profile.format)}`;

// ---- typing. A digit or a letter that the column does not take is refused with a reason, and the cell keeps its value.

const RECORD_OFF = 'Record is off, so nothing is written.';
const LOW = [25, 13, 13, 1, 1], HIGH = [108, 108, 108, 120, 120];
const digitOf = (c) => (/^[0-9]$/.test(c) ? Number(c) : -1);
const hexOf = (c) => (/^[0-9a-fA-F]$/.test(c) ? parseInt(c, 16) : -1);
const noteProblem = (note) => (note > 120 ? 'There is no note above B-9.' : note < 1 ? 'There is no note below C-0.' : null);
const notesText = (n) => (n === 1 ? '1 note' : `${n} notes`);
const rangeStatus = (note, format) => (note >= LOW[format] && note <= HIGH[format] ? ''
  : `It plays, but a ${FORMAT_NAMES[format]} file has only ${cellCodec.noteName(LOW[format])} to ${cellCodec.noteName(HIGH[format])}.`);
const volumeOf = (velocity, format) => (velocity < 0 || format === TrackerFormat.Mod ? null
  : `v${two(Math.floor((Math.min(velocity, 127) * 64 + 63) / 127))}`);
const numbered = (format) => format === TrackerFormat.Mod || format === TrackerFormat.Xm;
const advanced = (state, module) => down(change(state, { nibble: 0, selection: null }), module, state.editStep);
// a field that is not given is not in the JSON: it leaves the column
const setAt = (pattern, row, channel, fields) => ({
  op: 'set', pattern, row, channel, ...Object.fromEntries(Object.entries(fields).filter(([, v]) => v !== null && v !== undefined)),
});
const set = (state, fields) => setAt(state.pattern, state.row, state.channel, fields);

/** A key of the two rows of a piano, or of a MIDI keyboard: offset in semitones above the C of the octave, velocity 0 to 127 or -1. */
export function playKey(state, module, offset, velocity = -1) {
  const note = state.octave * 12 + offset + 1, problem = noteProblem(note), format = module.profile.format;
  if (problem) return step(state, null, problem);
  if (!state.record) return step(state, null, '', [note]);
  const volume = volumeOf(velocity, format);
  const command = {
    op: 'type-note', pattern: state.pattern, row: state.row, channel: state.channel, note: cellCodec.noteName(note), instrument: state.instrument,
    ...(volume ? { volume } : {}), jump: state.editStep,
  };
  return step(advanced(state, module), command, rangeStatus(note, format), [note]);
}

/** The keys of a chord: each note gets a channel, from the cursor on, over at most chordChannels channels. */
export function playChord(state, module, offsets, velocity = -1) {
  const { channels } = shape(module, state.pattern), format = module.profile.format;
  const group = Math.min(state.chordChannels, channels - state.channel + 1), volume = volumeOf(velocity, format);
  const cells = [], sound = [];
  let lost = 0, high = 0;
  for (const offset of offsets) {
    const note = state.octave * 12 + offset + 1;
    if (note < 1 || note > 120) { high++; continue; }
    sound.push(note);
    if (cells.length === group) { lost++; continue; }
    const channel = state.channel + cells.length, words = cellWords(cellAt(module, state.pattern, state.row, channel), format);
    words[0] = cellCodec.noteName(note);
    if (state.instrument > 0) words[1] = two(state.instrument);
    if (volume) words[2] = volume;
    cells.push({ pattern: state.pattern, row: state.row, channel, text: words.join(' ') });
  }
  const status = lost > 0 ? `${notesText(lost)} did not fit in the chord group of ${group} channels.`
    : high > 0 ? `${notesText(high)} would be outside C-0 to B-9.` : '';
  if (!state.record || cells.length === 0) return step(state, null, status, sound);
  return step(advanced(state, module), { op: 'set-many', cells }, status, sound);
}

const effectFree = (module, pattern, row, channel) => { const cell = cellAt(module, pattern, row, channel); return cell.effect === TrackerEffect.None && cell.param === 0; };

// the row that the song plays after one, or the row itself at the end of the song
function rowBehind(state, module, { pattern, row, order }) {
  if (row + 1 < shape(module, pattern).rows) return { pattern, row: row + 1 };
  const next = nextOrder(module, state.sequence, order, 1);
  return next >= 0 ? { pattern: module.sequences[state.sequence].orders[next], row: 0 } : { pattern, row };
}

/**
 * The end of a key that was played along, in the channel where its note stands: key off, note cut in S3M, and C00 or a cut at a tick in MOD, which has no such sign. A note
 * keeps its cell, so the end goes one row on; where the next note stands as well, that note ends it and nothing is written.
 */
export function endAlong(state, module, channel, heard, ticksLate) {
  if (!state.record) return step(state);
  const { format } = module.profile, late = clamp(ticksLate, 0, Math.max(0, heard.speed - 1)), taken = (at) => cellAt(module, at.pattern, at.row, channel).note !== 0;
  let at = heard, exact = state.keepTiming ? late : 0;
  if (taken(at) || (!state.keepTiming && late * 2 >= heard.speed)) { at = rowBehind(state, module, heard); exact = 0; }
  if (taken(at)) return step(state);
  const free = effectFree(module, at.pattern, at.row, channel), tick = Math.min(exact, 15).toString(16).toUpperCase();
  if (format === TrackerFormat.Mod) {
    return free ? step(state, setAt(at.pattern, at.row, channel, { effect: exact > 0 ? `EC${tick}` : 'C00' }))
      : step(state, null, 'The effect column is in use here, so the end of the note is not written.');
  }
  const note = cellCodec.noteName(format === TrackerFormat.S3m ? TrackerNote.Cut : TrackerNote.Off);
  return step(state, setAt(at.pattern, at.row, channel, { note, effect: exact > 0 && free ? (numbered(format) ? 'ED' : 'SD') + tick : null }));
}

/** A key played while the song plays: written at the row that is heard, with the ticks it came late (keepTiming), or at the nearest row. */
export function playAlong(state, module, offset, heard, ticksLate, velocity = -1) {
  const note = state.octave * 12 + offset + 1, problem = noteProblem(note), format = module.profile.format;
  if (problem) return step(state, null, problem);
  if (!state.record) return step(state, null, '', [note]);
  const late = clamp(ticksLate, 0, Math.max(0, heard.speed - 1));
  let { pattern, row } = heard, effect = null, status = '';
  if (state.keepTiming && late > 0) {
    if (effectFree(module, pattern, row, state.channel)) effect = (numbered(format) ? 'ED' : 'SD') + Math.min(late, 15).toString(16).toUpperCase();
    else status = 'The effect column is in use here, so the note is written without its delay.';
  } else if (!state.keepTiming && late * 2 >= heard.speed) ({ pattern, row } = rowBehind(state, module, heard));
  const instrument = state.instrument > 0 ? two(state.instrument) : null;
  const command = setAt(pattern, row, state.channel, { note: cellCodec.noteName(note), instrument, volume: volumeOf(velocity, format), effect });
  return step(state, command, status, [note]);
}

/** Notes that came together while the song plays: as playChord, at the row that is heard and not at the cursor. */
export function playChordAlong(state, module, offsets, heard, ticksLate, velocity = -1) {
  const late = clamp(ticksLate, 0, Math.max(0, heard.speed - 1)), { pattern, row } = !state.keepTiming && late * 2 >= heard.speed ? rowBehind(state, module, heard) : heard;
  const made = { ...playChord({ ...state, pattern, row }, module, offsets, velocity), next: state };
  if (!state.keepTiming || late === 0 || made.command === null) return made;
  const effect = (numbered(module.profile.format) ? 'ED' : 'SD') + Math.min(late, 15).toString(16).toUpperCase();
  const free = made.command.cells.map((c) => effectFree(module, c.pattern, c.row, c.channel));
  const cells = made.command.cells.map((c, i) => (free[i] ? { ...c, text: [...c.text.split(' ').slice(0, 3), effect].join(' ') } : c));
  const status = made.status === '' && free.includes(false) ? 'The effect column is in use here, so a note is written without its delay.' : made.status;
  return { ...made, command: { ...made.command, cells }, status };
}

/** Whether the module still has a row that was heard: the text can be another one by the time that a note is written there. */
export function hasPlace(module, { pattern, row }, channel) {
  const p = module.patterns[pattern];
  return p !== undefined && p.exists && row < p.rows && channel <= p.channels;
}

/** Writes key off, note cut or note fade, or says that the format has no such sign. */
export function writeSign(state, module, sign) {
  const problem = signProblem(module.profile.format, sign);
  if (problem) return step(state, null, problem);
  if (!state.record) return step(state, null, RECORD_OFF);
  return step(advanced(state, module), set(state, { note: cellCodec.noteName(sign) }));
}

function typeInstrument(state, cell, key) {
  const digit = digitOf(key);
  if (digit < 0) return step(state, null, 'The instrument column takes digits.');
  const longer = (state.nibble > 0 ? cell.instrument : 0) * 10 + digit, again = longer > 255, n = again ? digit : longer;   // a number that is full begins again
  return step(change(state, { nibble: again ? 1 : state.nibble + 1, instrument: n > 0 ? n : state.instrument }), set(state, { instrument: n === 0 ? '' : two(n) }));
}

function typeVolume(state, format, words, cell, key) {
  const digit = digitOf(key), none = cell.volumeCommand === VolumeCommand.None || cell.volumeCommand === VolumeCommand.Raw;
  const old = none ? 0 : cell.volume, letter = digit >= 0 ? (none ? 'v' : words[2][0]) : key.toLowerCase();
  words[2] = letter + two(digit >= 0 ? (state.nibble > 0 ? old : 0) * 10 + digit : old);
  if (digit < 0 && readWords(words, format).problem) words[2] = letter + two(Math.min(old, 9));   // the new command has a smaller range
  let { problem } = readWords(words, format), nibble = digit >= 0 ? state.nibble + 1 : 0;
  if (problem && digit >= 0 && state.nibble > 0) {   // a number that is full begins again with the new digit
    words[2] = letter + two(digit);
    ({ problem } = readWords(words, format));
    nibble = 1;
  }
  return problem ? step(state, null, problem) : step(change(state, { nibble }), set(state, { volume: words[2] }));
}

function typeEffect(state, format, words, cell, key) {
  words[3] = key.toUpperCase() + (cell.effect === TrackerEffect.Raw ? '00' : paramHex(cell.param));
  const { problem } = readWords(words, format);
  return problem ? step(state, null, problem) : step(change(state, { column: TrackerColumn.Param, nibble: 0 }), set(state, { effect: words[3] }));
}

function typeParam(state, module, words, cell, key) {
  const digit = hexOf(key), format = module.profile.format;
  if (digit < 0) return step(state, null, 'The parameter takes the digits 0 to 9 and A to F.');
  if (cell.effect === TrackerEffect.Raw) return step(state, null, 'This is a kept value of the file. Type an effect letter first.');
  const param = state.nibble === 0 ? (digit << 4) | (cell.param & 15) : (cell.param & 0xF0) | digit;
  const letter = words[3][0] === '.' && numbered(format) ? '0' : words[3][0];
  words[3] = letter === '.' && param === 0 ? '...' : letter + paramHex(param);
  const { problem } = readWords(words, format);
  if (problem) return step(state, null, problem);
  const command = set(state, { effect: words[3] === '...' ? '' : words[3] });
  return state.nibble === 0 ? step(change(state, { nibble: 1 }), command) : step(advanced(state, module), command);
}

// a parameter cell (PC): plugin slot, parameter number and value, in decimal digits
function typeParameter(state, cell, key) {
  const digit = digitOf(key), c = state.column;
  const [field, old, most, what] = c === 1 ? ['instrument', cell.instrument, 250, 'plugin slot']
    : c === 2 ? ['volume', cell.volume, 999, 'parameter number'] : ['effect', cell.param, 999, 'value'];
  const n = (state.nibble > 0 ? old : 0) * 10 + digit;
  if (digit < 0 || n > most) return step(state, null, `The ${what} of a parameter cell is 0 to ${most}.`);
  return step(change(state, { nibble: state.nibble + 1 }), set(state, { [field]: String(n).padStart(c === 1 ? 2 : 3, '0') }));
}

/** Types a letter or a digit in the instrument, volume, effect or parameter column. A full stop empties the column. */
export function typeKey(state, module, key) {
  if (!state.record) return step(state, null, RECORD_OFF);
  const cell = cellOf(state, module), format = module.profile.format, parameter = trackerNoteIsParameter(cell.note);
  if (key === '.') {
    const fields = parameter ? { note: '', instrument: '', volume: '', effect: '' } : { [['note', 'instrument', 'volume', 'effect', 'effect'][state.column]]: '' };
    return step(advanced(state, module), set(state, fields));
  }
  if (parameter && state.column !== TrackerColumn.Note) return typeParameter(state, cell, key);
  const words = cellWords(cell, format);
  switch (state.column) {
    case TrackerColumn.Note: return step(state, null, 'The note column takes the piano keys.');
    case TrackerColumn.Instrument: return typeInstrument(state, cell, key);
    case TrackerColumn.Volume: return typeVolume(state, format, words, cell, key);
    case TrackerColumn.Effect: return typeEffect(state, format, words, cell, key);
    default: return typeParam(state, module, words, cell, key);
  }
}

/** Takes the instrument of the cell under the cursor, or of the nearest one above it. */
export function pickInstrument(state, module) {
  for (let row = state.row; row >= 0; row--) {
    const cell = cellAt(module, state.pattern, row, state.channel);
    if (cell.instrument !== 0 && !trackerNoteIsParameter(cell.note)) return step(change(state, { instrument: cell.instrument }));
  }
  return step(state, null, 'There is no instrument here or above it in this channel.');
}
