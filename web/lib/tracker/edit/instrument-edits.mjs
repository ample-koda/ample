// The twin of src/Ample.Tracker/Editing/InstrumentEdits.cs: the same names, the same order of work, the same bits.
import { editRunIsLine, editRunParsed } from './run.mjs';
import { FormatConversion } from '../formats/format-conversion.mjs';
import { numInt, numText } from '../foundations/num.mjs';
import { trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerInstrumentK, noteMapEntry, trackerInstrument } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerSampleK } from '../model/sample.mjs';
import { cellTextNoteName, cellTextNoteOf } from '../text/cell-text.mjs';
import { soundWriterInstrument } from '../text/sound-writer.mjs';

// Changes the instruments and their keys.
export const InstrumentEdits = {
  // The fields that a person can set.
  Fields: ['name', 'file-name', 'nna', 'dct', 'dca', 'fadeout', 'volume', 'pan', 'cutoff', 'resonance', 'filter', 'random-volume',
    'random-pan', 'random-cutoff', 'random-resonance', 'pitch-pan', 'center', 'ramp', 'resampling', 'tuning', 'lock-tempo', 'plugin',
    'velocity', 'plugin-volume', 'midi-channel', 'midi-program', 'midi-bank', 'midi-bend', 'xm-type'],
};

// Whether the cells of a module name instruments.
export function instrumentEditsInCells(m) { return m.profile.instrumentMode && m.instruments.length > 0; }

// A map in which every key plays one sample at its own note.
export function instrumentEditsWholeMap(sample) {
  let map = new Array(TrackerInstrumentK.Keys).fill(null);
  for (let i = 0; i < map.length; i++) map[i] = noteMapEntry(((i + 1) & 255), (sample & 65535));
  return map;
}

// Whether nothing is said about an instrument.
export function instrumentEditsIsNothing(i) { return soundWriterInstrument(1, i)[0] === 'instrument 1 { }'; }

// Puts an instrument at a free number, or behind the last; its number, or -1 and refused.
export function instrumentEditsPut(state, i, at) {
  let count = state.now.instruments.length, number = at ?? (count + 1);
  if (number < 1 || number > ModelLimits.Instruments) {
    state.over(`Instruments have the numbers 1 to ${ModelLimits.Instruments}.`);
    return -1;
  }

  if (number <= count && !instrumentEditsIsNothing(state.now.instruments[number - 1])) {
    state.bad(`Instrument ${number} is there already.`);
    return -1;
  }

  let all = [...state.now.instruments];
  while (all.length < number) all.push(TrackerInstrumentK.Empty);
  all[number - 1] = i;
  state.now = ({ ...state.now, instruments: [...all] });
  return number;
}

// Adds an instrument that plays one sample on every key; 0 is none.
export function instrumentEditsAdd(state, name, sample, at) {
  if (!editRunIsLine(state, 'A name', name) || (sample !== 0 && state.sample(sample) === null)) return;
  let i = trackerInstrument({ name });
  instrumentEditsPut(state, sample === 0 ? i : ({ ...i, map: [...instrumentEditsWholeMap(sample)] }), at);
}

// How many cells name a number.
export function instrumentEditsUses(m, number) {
  let uses = 0;
  for (const p of m.patterns) {
    for (let i = 0; i < p.cells.length; i++) {
      uses += p.cells[i].instrument === number && !trackerNoteIsParameter(p.cells[i].note) ? 1 : 0;
    }
  }

  return uses;
}

// The sentence about cells that name something that went.
export function instrumentEditsSayUses(state, what, number) {
  let uses = instrumentEditsUses(state.now, number);
  if (uses > 0) {
    state.stillUsed(`${uses} ${(uses === 1 ? 'cell names' : 'cells name')} ${what} ${number}, which is empty now.`);
  }
}

export function instrumentEditsPlays(i, sample) {
  for (let k = 0; k < i.map.length; k++) {
    if (i.map[k].sample === sample) return true;
  }

  return false;
}

// Empties an instrument, with the samples that only it plays when wanted.
export function instrumentEditsDelete(state, instrument, withSamples) {
  let old = state.instrument(instrument);
  if (old === null) return;
  if (instrumentEditsInCells(state.now)) instrumentEditsSayUses(state, 'instrument', instrument);
  state.setInstrument(instrument, TrackerInstrumentK.Empty);
  for (let s = 1; s <= state.now.samples.length && withSamples; s++) {
    if (!instrumentEditsPlays(old, s)) continue;
    let other = false;
    for (const i of state.now.instruments) other = other || instrumentEditsPlays(i, s);
    if (!other) state.setSample(s, TrackerSampleK.Empty);
  }
}

// Adds a copy behind the last.
export function instrumentEditsDuplicate(state, instrument) {
  let i = state.instrument(instrument);
  if (i !== null) instrumentEditsPut(state, i, null);
}

// The numbers of a kind with two of them swapped.
export function instrumentEditsSwapped(count, a, b) {
  let to = new Int32Array(count + 1);
  for (let i = 0; i <= count; i++) to[i] = i === a ? b : i === b ? a : i;
  return to;
}

// Swaps two numbers in the cells.
export function instrumentEditsSwapInCells(state, a, b) {
  let patterns = [];
  for (const p of state.now.patterns) {
    let cells = [...p.cells];
    let changed = false;
    for (let i = 0; i < cells.length; i++) {
      let n = cells[i].instrument;
      if ((n !== a && n !== b) || n === 0 || trackerNoteIsParameter(cells[i].note)) continue;
      cells[i] = ({ ...cells[i], instrument: ((n === a ? b : a) & 255) });
      changed = true;
    }

    patterns.push(changed ? ({ ...p, cells: [...cells] }) : p);
  }

  state.now = ({ ...state.now, patterns: [...patterns] });
}

// Swaps two instruments, in the cells too.
export function instrumentEditsMove(state, instrument, to) {
  let a = state.instrument(instrument), b = state.instrument(to);
  if (a === null || b === null || instrument === to) return;
  state.move('instrument', instrumentEditsSwapped(state.now.instruments.length, instrument, to));
  state.setInstrument(instrument, b);
  state.setInstrument(to, a);
  if (instrumentEditsInCells(state.now)) instrumentEditsSwapInCells(state, instrument, to);
}

export function instrumentEditsStatement(field, value) { return (field === 'filter'
  ? (value === 'unchanged' ? '' : 'filter ' + value) : field === 'cutoff'
  ? 'filter cutoff ' + value : field === 'resonance' ? 'filter resonance '
  + value : field === 'random-volume' ? 'random volume ' + value
  : field === 'random-pan' ? 'random pan ' + value : field === 'random-cutoff'
  ? 'random cutoff ' + value : field === 'random-resonance' ? 'random resonance '
  + value : field === 'center' ? 'pitch-pan 0 center ' + value
  : field === 'midi-channel' ? 'midi channel ' + value : field === 'midi-program'
  ? 'midi program ' + value : field === 'midi-bank' ? 'midi bank '
  + value : field === 'midi-bend' ? 'midi bend ' + value : field + ' ' + value); }

// Sets one field with the words of the text; an empty value puts the default back.
export function instrumentEditsSet(state, instrument, field, value) {
  let i = state.instrument(instrument);
  if (i === null || state.choice('The field', field, InstrumentEdits.Fields) < 0) return;
  if (field === 'name' || field === 'file-name') {
    if (editRunIsLine(state, 'A name', value)) {
      state.setInstrument(instrument, field === 'name' ? ({ ...i, name: value }) : ({ ...i, fileName: value }));
    }
    return;
  }

  let word = value.trim();
  if (field === 'tuning' && word.length > 0 && (numInt(word, 0) < 1 || numInt(word, 0) > state.now.tunings.length)) {
    state.notThere(`tuning ${word}`);
    return;
  }

  let statement = word.length === 0 ? '' : instrumentEditsStatement(field, word);
  let r = editRunParsed(state, 'instrument', `instrument 1 {\n${statement}\n}`);
  if (r === null) return;
  let said = r.instrument;
  let made = (field === 'nna' ? ({ ...i, nna: said.nna }) : field === 'dct' ? ({ ...i, dct: said.dct }) : field === 'dca' ? ({ ...i,
    dca: said.dca }) : field === 'fadeout' ? ({ ...i, fadeout: said.fadeout }) : field === 'volume' ? ({ ...i,
    globalVolume: said.globalVolume }) : field === 'pan' ? ({ ...i, pan: said.pan }) : field === 'cutoff' ? ({ ...i,
    cutoff: said.cutoff }) : field === 'resonance' ? ({ ...i, resonance: said.resonance }) : field === 'filter' ? ({ ...i,
    filter: said.filter }) : field === 'random-volume' ? ({ ...i, randomVolume: said.randomVolume }) : field === 'random-pan' ? ({ ...i,
    randomPan: said.randomPan }) : field === 'random-cutoff' ? ({ ...i,
    randomCutoff: said.randomCutoff }) : field === 'random-resonance' ? ({ ...i,
    randomResonance: said.randomResonance }) : field === 'pitch-pan' ? ({ ...i,
    pitchPanSeparation: said.pitchPanSeparation }) : field === 'center' ? ({ ...i,
    pitchPanCenter: said.pitchPanCenter }) : field === 'ramp' ? ({ ...i,
    volumeRamp: said.volumeRamp }) : field === 'resampling' ? ({ ...i, resampling: said.resampling }) : field === 'tuning' ? ({ ...i,
    tuning: said.tuning }) : field === 'lock-tempo' ? ({ ...i, lockTempo: said.lockTempo }) : field === 'plugin' ? ({ ...i,
    plugin: said.plugin }) : field === 'velocity' ? ({ ...i, velocityStyle: said.velocityStyle }) : field === 'plugin-volume' ? ({ ...i,
    volumeStyle: said.volumeStyle }) : field === 'midi-channel' ? ({ ...i,
    midiChannel: said.midiChannel }) : field === 'midi-program' ? ({ ...i,
    midiProgram: said.midiProgram }) : field === 'midi-bank' ? ({ ...i, midiBank: said.midiBank }) : field === 'midi-bend' ? ({ ...i,
    pitchWheelDepth: said.pitchWheelDepth }) : ({ ...i, xmTypeByte: said.xmTypeByte }));
  state.setInstrument(instrument, made);
}

// Gives an instrument a tuning; 0 takes it away.
export function instrumentEditsTuning(state, instrument, tuning) { instrumentEditsSet(state, instrument, 'tuning',
  tuning === 0 ? '' : numText(tuning)); }

// A key by its name; 0 and refused when it is none.
export function instrumentEditsKey(state, name) {
  let key = cellTextNoteOf(name.trim());
  if (key >= 1 && key <= TrackerInstrumentK.Keys) return key;
  state.bad(`${name} is no key from C-0 to B-9.`);
  return 0;
}

// The map of an instrument, with a note of its own for every key.
export function instrumentEditsMapOf(i) {
  if (i.map.length === 0) return instrumentEditsWholeMap(0);
  let map = [...i.map];
  for (let k = 0; k < map.length; k++) {
    if (map[k].note === 0) map[k] = ({ ...map[k], note: ((k + 1) & 255) });
  }

  return map;
}

// Sets what a range of keys plays: a sample, and one note for all or, with an empty text, the note of the key.
export function instrumentEditsSetMap(state, instrument, from, to, sample, note) {
  let i = state.instrument(instrument);
  if (i === null) return;
  let low = instrumentEditsKey(state, from), high = instrumentEditsKey(state, to),
    played = note === null || note.trim().length === 0 ? 0 : instrumentEditsKey(state, note);
  if (sample !== null && sample !== 0) state.sample(sample);
  if (state.refused) return;
  let map = instrumentEditsMapOf(i);
  for (let k = Math.min(low, high); k <= Math.max(low, high); k++) {
    let e = map[k - 1];
    map[k - 1] = noteMapEntry(note === null ? e.note : ((played === 0 ? k : played) & 255),
      sample === null ? e.sample : (sample & 65535));
  }

  state.setInstrument(instrument, ({ ...i, map: [...map] }));
}

// Moves the notes that a range of keys plays.
export function instrumentEditsTransposeMap(state, instrument, steps, from, to) {
  let i = state.instrument(instrument);
  if (i === null) return;
  let low = instrumentEditsKey(state, from), high = instrumentEditsKey(state, to);
  if (state.refused) return;
  let map = instrumentEditsMapOf(i);
  for (let k = Math.min(low, high); k <= Math.max(low, high); k++) {
    // Keys without a sample play nothing: their notes do not stand in the way of the others.
    let note = map[k - 1].note + steps;
    if (map[k - 1].sample === 0) continue;
    if (note < 1 || note > TrackerInstrumentK.Keys) {
      state.bad(`The key ${cellTextNoteName(k)} would play a note outside C-0 to B-9.`);
      return;
    }

    map[k - 1] = ({ ...map[k - 1], note: (note & 255) });
  }

  state.setInstrument(instrument, ({ ...i, map: [...map] }));
}

// Turns a module whose cells name samples into one with an instrument for each sample.
export function instrumentEditsOfSamples(state) {
  let m = state.now;
  if (instrumentEditsInCells(m)) {
    state.bad('The cells of this module name instruments already.');
    return;
  }

  if (m.samples.length > ModelLimits.Instruments) {
    state.over(`This module has ${m.samples.length} samples; it can have at most ${ModelLimits.Instruments} instruments.`);
    return;
  }

  state.now = ({ ...m, instruments: [...FormatConversion.instrumentsOf(m)], profile: ({ ...m.profile, instrumentMode: true }) });
}
