// The twin of src/Ample.Tracker/Editing/EditRun.cs: the same names, the same order of work, the same bits.
import { addTo } from '../base.mjs';
import { PatchList } from './section-lines.mjs';
import { EditState } from './state.mjs';
import { statementsChanges, statementsIsAway } from './statements.mjs';
import { TextUpdater } from './text-updater.mjs';
import { numHex } from '../foundations/num.mjs';
import { TrackerPlaceK, TrackerSeverity } from '../model/enums.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { TextSection } from '../text/lexer.mjs';
import { sectionParserRead } from '../text/section-parser.mjs';
import { textParserRead } from '../text/text-parser.mjs';

// Reads the text for a command and makes the changes of the text when the command is done.
export const EditRun = {
  // The changes are made again at most this many times, when one statement took a value from another one.
  Rounds: 4,
};

// Reads a text for a command. The sound of a sample is only read when the command asks for it.
export function editRunBegin(text, samples) {
  let state = editRunOpen(text, samples);
  for (const i of state.reading.issues.items) {
    if ((i.code === 'AMP7001' || i.code === 'AMP7002' || i.code === 'AMP7030')
      && i.severity === TrackerSeverity.Error) state.refuse('AMP7092', `The text cannot be edited: ${i.message}`, i.place);
  }

  return state;
}

// Reads a text for a repair, however wrong it is.
export function editRunOpen(text, samples) { return new EditState(textParserRead(text, null,
  (path) => editRunIsWave(path) ? null : samples(path), TrackerLimitsK.Default, null), samples); }

export function editRunIsWave(path) { return path.length > 4 && path.slice(path.length - 4,
  path.length - 4 + 4).toLowerCase() === '.wav'; }

// The files of the samples of the module after the command, for the check: those that were read, and the new ones.
export function editRunKnown(state) {
  let known = new Set();
  for (const s of state.now.samples) {
    if (s.textPath.length > 0 && !statementsIsAway(s)) addTo(known, s.textPath);
  }

  return known;
}

export function editRunSameSounds(a, b) {
  for (let i = 0; i < b.samples.length; i++) {
    if (!statementsIsAway(b.samples[i]) && a.samples[i].sha256 !== b.samples[i].sha256) return false;
  }

  return true;
}

// The changes of the text. They are applied and read again: a text that would not say what the command made is refused.
export function editRunFinish(state) {
  let forced = new Set();
  let what = '';
  for (let round = 0; round < EditRun.Rounds && !state.refused; round++) {
    let updater = new TextUpdater(state, forced);
    let known = editRunKnown(state);
    let patches = updater.make();
    if (state.refused) return [];
    if (patches === null) break;
    let text = PatchList.patched(state.reading.map.text, patches);
    let again = textParserRead(text, state.reading.map, (path) => known.has(path) || !editRunIsWave(path) ? state.file(path) : null,
      TrackerLimitsK.Default, null);
    let wrong = statementsChanges(again.module, state.now);
    if (wrong.length === 0 && editRunSameSounds(again.module, state.now)) return patches;
    what = wrong.length === 0 ? 'the sound of a sample' : wrong[0];
    let count = forced.size;
    for (const w of wrong) addTo(forced, w);
    if (forced.size === count) break;
  }

  state.refuse('AMP7092', `The changed text would not say what was asked${(what.length > 0 ? ` (${what})` : '')}; nothing was changed.`,
    TrackerPlaceK.None);
  return [];
}

// The words of a value, read as a statement of the text; null and refused when it is not good.
export function editRunParsed(state, keyword, statement) {
  let s = new TextSection(keyword, 0, statement.length, 1, 1, statement, true);
  let r = sectionParserRead(s, state.format);
  for (const i of r.issues) {
    if (i.severity !== TrackerSeverity.Error) continue;
    state.bad(i.message);
    return null;
  }

  return r;
}

// Whether a text of a person is one line without a line feed in it.
export function editRunIsLine(state, what, text) {
  if (text.indexOf('\n') < 0 && text.indexOf('\r') < 0) return true;
  state.bad(`${what} is one line.`);
  return false;
}

// A colour of a text such as `#3A8FD0`: 0xRRGGBB, -1 for an empty text, -2 and refused when it is none.
export function editRunColor(state, text) {
  if (text.length === 0) return -1;
  let value = text.length === 7 && text[0] === '#' ? numHex(text.slice(1, 1 + 6)) : -1;
  if (value >= 0) return value;
  state.bad(`A colour is # and six hex digits, such as #3A8FD0; not "${text}".`);
  return -2;
}
