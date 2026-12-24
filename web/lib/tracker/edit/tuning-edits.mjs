// The twin of src/Ample.Tracker/Editing/TuningEdits.cs: the same names, the same order of work, the same bits.
import { editRunIsLine } from './run.mjs';
import { numParse, numShortest } from '../foundations/num.mjs';
import { TuningTable } from '../foundations/tuning-table.mjs';
import { TuningKind, trackerTuning } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';

// Changes the tunings of a module.

// The tuning whose steps a table has: it repeats with the ratio of its group, from C-5 on. The numbers are those that the text
// and the file keep, of 32 bits.
export function tuningEditsOf(table, name) {
  let ratios = [];
  for (let i = 0; i < table.steps; i++) ratios.push(Math.fround(table.ratio(i)));
  return trackerTuning(name, TuningKind.GroupGeometric, 0, [...ratios], table.steps, Math.fround(table.groupRatio), 0, []);
}

// The scale of a list of ratios: the steps above the first note, the last one the ratio of the group. A 1 in front is that first
// note. Null and refused when the numbers are no scale.
export function tuningEditsListed(state, value) {
  let ratios = [];
  for (const word of value.replaceAll(',', ' ').replaceAll('\n', ' ').replaceAll('\r', ' ').replaceAll('\t', ' ').split(' ')) {
    if (word.length === 0) continue;
    let ratio = numParse(word);
    if (!(ratio > 0) || !(ratio <= 1000000)) {
      state.bad(`${word} is no ratio above 0.`);
      return null;
    }

    if (ratios.length > 0 || ratio !== 1) ratios.push(ratio);
  }

  if (!state.within('The number of steps of a tuning', ratios.length, 1, 1024)) return null;
  if (ratios[ratios.length - 1] > 1) return TuningTable.fromRatios(ratios, '');
  state.bad('The last number is the ratio of the group, such as 2 for an octave: it is above 1.');
  return null;
}

// Adds a tuning.
export function tuningEditsAdd(state, name, type, value, notes, ratio) {
  if (!editRunIsLine(state, 'A name', name) || state.choice('The type', type, ['equal', 'scala', 'ratios']) < 0) return;
  if (state.now.tunings.length >= ModelLimits.Tunings) {
    state.over(`A module has at most ${ModelLimits.Tunings} tunings.`);
    return;
  }

  let table = null;
  let said = '';
  if (type === 'equal') {
    if (!state.within('The number of steps of a tuning', notes, 1, 1024)) return;
    if (!(ratio > 1) || !(ratio <= 1024)) {
      state.bad(`The ratio of a group is above 1 and at most 1024, not ${numShortest(ratio)}.`);
      return;
    }

    table = TuningTable.equal(notes, ratio);
  } else if (type === 'scala') {
    let read = TuningTable.readScala(value);
    if (read.table === null) state.bad(`Line ${read.line} of this Scala file is wrong: ${read.error}.`);
    else said = read.table.name;
    table = read.table;
  } else {
    table = tuningEditsListed(state, value);
  }

  if (table === null) return;
  let made = tuningEditsOf(table, name.length > 0 ? name : said.length > 0 ? said : `${table.steps} steps`);
  state.now = ({ ...state.now, tunings: [...state.now.tunings, made] });
}

export function tuningEditsIsThere(state, tuning) {
  if (tuning >= 1 && tuning <= state.now.tunings.length) return true;
  state.notThere(`tuning ${tuning}`);
  return false;
}

// Sets the name, the first note, the fine steps or the ratios of a tuning.
export function tuningEditsSet(state, tuning, name, firstNote, fineSteps, ratios) {
  if (!tuningEditsIsThere(state, tuning) || (name !== null && !editRunIsLine(state, 'A name', name))) return;
  let t = state.now.tunings[tuning - 1];
  if (firstNote !== null && !state.within('The first note', firstNote, -32768, 32767)) return;
  if (fineSteps !== null && !state.within('The number of fine steps', fineSteps, 0, 1000)) return;
  if (ratios !== null) {
    let table = tuningEditsListed(state, ratios);
    if (table === null) return;
    t = ({ ...tuningEditsOf(table, t.name), firstNote: t.firstNote, fineSteps: t.fineSteps, noteNames: t.noteNames });
  }

  if (name !== null) t = ({ ...t, name });
  if (firstNote !== null) t = ({ ...t, firstNote });
  if (fineSteps !== null) t = ({ ...t, fineSteps });
  let all = [...state.now.tunings];
  all[tuning - 1] = t;
  state.now = ({ ...state.now, tunings: [...all] });
}

// Deletes a tuning. Instruments that have it play in twelve steps again; those with a higher one follow.
export function tuningEditsDelete(state, tuning) {
  if (!tuningEditsIsThere(state, tuning)) return;
  let count = state.now.tunings.length, uses = 0;
  let to = new Int32Array(count + 1);
  for (let i = 1; i <= count; i++) to[i] = i === tuning ? -1 : i > tuning ? i - 1 : i;
  state.move('tuning', to);
  let rest = [];
  for (let i = 1; i <= count; i++) {
    if (i !== tuning) rest.push(state.now.tunings[i - 1]);
  }

  state.now = ({ ...state.now, tunings: [...rest] });
  for (let n = 1; n <= state.now.instruments.length; n++) {
    let i = state.now.instruments[n - 1];
    let had = i.tuning ?? 0;
    if (had < tuning) continue;
    uses += had === tuning ? 1 : 0;
    state.setInstrument(n, ({ ...i, tuning: had === tuning ? null : had - 1 }));
  }

  if (uses > 0) {
    state.stillUsed(`${uses} ${(uses === 1 ? 'instrument' : 'instruments')} had this tuning and ${(uses === 1 ? 'plays' : 'play')} in twelve equal steps now.`);
  }
}
