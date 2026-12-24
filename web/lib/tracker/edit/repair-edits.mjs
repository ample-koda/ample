// The twin of src/Ample.Tracker/Editing/RepairEdits.cs: the same names, the same order of work, the same bits.
import { instrumentEditsInCells } from './instrument-edits.mjs';
import { patternEditsDrop } from './pattern-edits.mjs';
import { PatchList } from './section-lines.mjs';
import { TrackerEffect, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerInstrumentK } from '../model/instrument.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { TrackerSampleK } from '../model/sample.mjs';
import { textPatch } from '../text/edit-contract.mjs';
import { lexerIsSpace } from '../text/lexer.mjs';
import { textParserRead } from '../text/text-parser.mjs';

// Takes out what a song does not use, and repairs the errors of a text that have one good way to repair them.

// The furthest order that a position jump goes to.
export function repairEditsFurthestJump(m) {
  let far = -1;
  for (const p of m.patterns) {
    for (let i = 0; i < p.cells.length; i++) {
      if (p.cells[i].effect === TrackerEffect.PositionJump) far = Math.max(far, p.cells[i].param);
    }
  }

  return far;
}

// Takes the orders behind the first end out, unless the song jumps or restarts there.
export function repairEditsOrders(state) {
  let far = repairEditsFurthestJump(state.now);
  let sequences = [];
  for (const s of state.now.sequences) {
    let end = 0;
    while (end < s.orders.length && s.orders[end] !== TrackerSequenceK.End) end++;
    if (end + 1 >= s.orders.length || far > end || s.restart > end) {
      sequences.push(s);
      continue;
    }

    let orders = [];
    for (let i = 0; i <= end; i++) orders.push(s.orders[i]);
    sequences.push(({ ...s, orders: [...orders] }));
  }

  state.now = ({ ...state.now, sequences: [...sequences] });
}

export function repairEditsPatterns(state) {
  let used = new Array(state.now.patterns.length).fill(false);
  for (const s of state.now.sequences) {
    for (let i = 0; i < s.orders.length; i++) {
      if (s.orders[i] < used.length) used[s.orders[i]] = true;
    }
  }

  for (let i = used.length - 1; i >= 0; i--) {
    if (!used[i] && state.now.patterns[i].exists) patternEditsDrop(state, i);
  }
}

// Which numbers the cells name.
export function repairEditsInCells(m, count) {
  let used = new Array(count + 1).fill(false);
  for (const p of m.patterns) {
    for (let i = 0; i < p.cells.length; i++) {
      if (p.cells[i].instrument <= count && !trackerNoteIsParameter(p.cells[i].note)) used[p.cells[i].instrument] = true;
    }
  }

  return used;
}

export function repairEditsInstruments(state) {
  if (!instrumentEditsInCells(state.now)) return;
  let all = [...state.now.instruments];
  let used = repairEditsInCells(state.now, all.length);
  for (let n = 1; n < used.length; n++) {
    if (!used[n]) all[n - 1] = TrackerInstrumentK.Empty;
  }

  // One stays, so the cells go on naming instruments.
  let last = used.length - 1;
  while (last > 1 && !used[last]) last--;
  while (all.length > last) all.splice(all.length - 1, 1);
  state.now = ({ ...state.now, instruments: [...all] });
}

export function repairEditsSamples(state) {
  let all = [...state.now.samples];
  let named = instrumentEditsInCells(state.now);
  let used = named ? new Array(all.length + 1).fill(false) : repairEditsInCells(state.now, all.length);
  for (const i of state.now.instruments) {
    for (let k = 0; k < i.map.length && named; k++) {
      if (i.map[k].sample < used.length) used[i.map[k].sample] = true;
    }
  }

  for (let n = 1; n < used.length; n++) {
    if (!used[n]) all[n - 1] = TrackerSampleK.Empty;
  }

  let last = used.length - 1;
  while (last > 0 && !used[last]) last--;
  while (all.length > last) all.splice(all.length - 1, 1);
  state.now = ({ ...state.now, samples: [...all] });
}

// Takes out what the song does not use. Numbers of what stays do not change. The sample files stay on the disk.
export function repairEditsCleanUp(state, samples, instruments, patterns, orders) {
  if (orders) repairEditsOrders(state);
  if (patterns) repairEditsPatterns(state);
  if (instruments) repairEditsInstruments(state);
  if (samples) repairEditsSamples(state);
}

// The place in the text of the start of a line, from 1; the length of the text when there are fewer.
export function repairEditsLineStart(text, line) {
  let at = 0;
  for (let n = 1; n < line; n++) {
    let end = text.indexOf('\n', at);
    if (end < 0) return text.length;
    at = end + 1;
  }

  return at;
}

export function repairEditsIsAt(i, code, line) { return i.code === code && (line < 0 || i.place.line === line); }

export function repairEditsCount(issues, code) {
  let count = 0;
  for (const i of issues) count += i.code === code ? 1 : 0;
  return count;
}

// The statement that an issue is in.
export function repairEditsSectionAt(map, offset) {
  for (const s of map.sections) {
    if (offset >= s.start && offset < Math.max(s.end, s.start + 1)) return s;
  }

  return null;
}

// The change that repairs an issue; null when only a person can say what was meant.
export function repairEditsRepair(map, i) {
  let text = map.text, fix = i.fix ?? '';
  let line = repairEditsLineStart(text, i.place.line), start = line + i.place.column - 1, end = line + i.place.endColumn - 1;
  let newline = text.indexOf('\r\n') >= 0 ? '\r\n' : '\n';
  if (i.code === 'AMP7001') return textPatch(0, 0, 'tracker 1' + newline);
  if (i.place.line < 1 || i.place.column < 1 || start > text.length) return null;
  let s = repairEditsSectionAt(map, start);
  if (i.code === 'AMP7003' && fix.startsWith('write rows')) {
    let brace = text.indexOf('{', line);
    return brace < 0 || s === null || brace >= s.end ? null : textPatch(brace, 0, 'rows 64 ');
  }

  if (i.code === 'AMP7005' && s !== null) {
    // The brace stands behind the last line that says something, in front of the next statement.
    let last = s.end;
    while (last > s.start && (lexerIsSpace(text[last - 1]) || text[last - 1] === '\n' || text[last - 1] === '\r')) last--;
    return textPatch(last, 0, newline + '}');
  }

  if (i.code === 'AMP7011') return textPatch(start, 0, '| ');
  if (i.code === 'AMP7025' && s !== null) {
    let hash = text.indexOf('sha256', s.start), stop = hash;
    if (hash < 0 || hash >= s.end) return null;
    while (stop < s.end && !lexerIsSpace(text[stop]) && text[stop] !== '\n' && text[stop] !== '\r') stop++;
    while (hash > s.start && lexerIsSpace(text[hash - 1])) hash--;
    return textPatch(hash, stop - hash, '');
  }

  if (!fix.startsWith('write ')) return null;
  return textPatch(start, Math.min(end, text.length) - start, fix.slice(6, 6 + (fix.length - 6)));
}

// Repairs the first issue with a code, on a line or anywhere, in the way its fix says. The issue is gone afterwards, or nothing is
// changed.
export function repairEditsFix(state, patches, samples, code, line) {
  let text = state.reading.map.text;
  let read = textParserRead(text, null, samples, TrackerLimitsK.Default, null);
  let found = null;
  for (const i of read.issues.items) {
    if (found === null && repairEditsIsAt(i, code, line)) found = i;
  }

  if (found === null) {
    state.notThere(line < 0 ? `${code} in this text` : `${code} on line ${line}`);
    return;
  }

  let patch = repairEditsRepair(read.map, found);
  if (patch === null) {
    let more = found.fix === null ? '' : ` To repair it, ${found.fix}.`;
    state.refuse('AMP7092', `This is for a person to repair: ${found.message}${more}`, found.place);
    return;
  }

  let made = [patch];
  let again = textParserRead(PatchList.patched(text, made), null, samples, TrackerLimitsK.Default, null);
  if (repairEditsCount(again.issues.items, code) >= repairEditsCount(read.issues.items, code)) {
    state.refuse('AMP7092', `The usual way to repair this does not help here: ${found.message}`, found.place);
    return;
  }

  patches.push(patch);
}
