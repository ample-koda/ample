// The twin of src/Ample.Tracker/Text/TextHelp.cs: the same names, the same order of work, the same bits.
import { effectLettersHasVolume, effectLettersVolumeLetterOf, effectLettersVolumeMax } from '../formats/effect-letters.mjs';
import { numInt, numText } from '../foundations/num.mjs';
import { TrackerNote, VolumeCommand } from '../model/cell.mjs';
import { profilesNames } from '../model/profiles.mjs';
import { Quirk, quirkNames, quirkOf } from '../model/quirk.mjs';
import { cellTextNoteName, cellTextRead } from './cell-text.mjs';
import { effectHelpFor } from './effect-help.mjs';
import { WordKind, lexerIsSpace, lexerLineEnd, lexerSections, lexerWords } from './lexer.mjs';
import { textSpan, trackerCompletion, trackerHover } from './options.mjs';
import { patternParserBrace } from './pattern-parser.mjs';
import { QuirkHelp } from './quirk-help.mjs';
import { rowTextRead } from './row-text.mjs';
import { SectionResult } from './section-result.mjs';
import { textParserFormatOf } from './text-parser.mjs';
import { TextWords, textWordsFind, textWordsIsSongKey } from './text-words.mjs';
import { WordCursor } from './word-cursor.mjs';

// What can be written at a place, and what stands there.
export const TextHelp = {
  VolumeNames: ['', 'sets the volume', 'sets the pan, 32 is the middle', 'volume up on every tick but the first',
    'volume down on every tick but the first', 'volume up on the first tick', 'volume down on the first tick',
    'sets the speed of the vibrato', 'vibrato with this depth', 'pan to the left', 'pan to the right', 'glides to the note', 'pitch up',
    'pitch down', 'starts at a cue point of the sample', 'a value that the format does not define; it is kept'],
};

// What a command of the volume column does.
export function textHelpVolumeHelp(command) { return TextHelp.VolumeNames[command]; }

export function textHelpOffer(found, name, insert, typed, span, help) {
  if (name.startsWith(typed)) found.push(trackerCompletion(name, insert, span, help));
}

export function textHelpOfferAll(found, names, typed, span, help) {
  for (const name of names) textHelpOffer(found, name, name, typed, span, help);
}

// The choices that come behind a word; empty when a number or a text comes.
export function textHelpChoicesOf(place, word) { return (word === 'format'
  ? TextWords.Formats : word === 'profile' ? [...profilesNames()]
  : word === 'tempo-mode' ? TextWords.Tempos : word === 'mix-levels'
  ? TextWords.Mixes : word === 'resampling' ? TextWords.Resamplings
  : word === 'pitch-law' ? TextWords.Pitches : word === 'ramp'
  ? (place === 'instrument' ? [] : TextWords.Ramps) : word === 'nna'
  ? TextWords.NewNotes : word === 'dct' ? TextWords.Checks : word === 'dca'
  ? TextWords.Actions : word === 'velocity' ? TextWords.Velocities
  : word === 'plugin-volume' ? TextWords.PluginVolumes : word === 'wave'
  ? TextWords.Waves : word === 'stored' ? TextWords.Storages
  : word === 'at' ? TextWords.Places : word === 'type' ? TextWords.Tunings
  : word === 'global' ? (place === 'macros' ? TextWords.Globals
  : []) : word === 'routing' ? TextWords.Routings : word === 'bits' ? ['8', '16'] : []); }

// What can be written at a place, best first.
export function textHelpComplete(text, offset) {
  let found = [];
  offset = Math.min(text.length, Math.max(0, offset));
  let sections = [];
  lexerSections(text, 0, 1, [], sections);
  let s = null;
  for (const one of sections) {
    if (offset >= one.start && (offset <= one.end || (offset <= lexerLineEnd(text, one.end) && one.lines === 1))) s = one;
  }

  if (s !== null && s.keyword === 'pattern' && textHelpInRows(s, offset)) {
    textHelpCell(text, s, offset, textParserFormatOf(sections), found);
    return found;
  }

  let from = offset, to = offset;
  while (from > 0 && textHelpIsWord(text[from - 1])) from--;
  while (to < text.length && textHelpIsWord(text[to])) to++;
  let typed = text.slice(from, from + (offset - from));
  let span = textSpan(from, to - from);
  if (s === null || from <= s.start) {
    for (const w of TextWords.All) {
      if (w.place.length === 0) textHelpOffer(found, w.name, w.name, typed, span, `${w.form}. ${w.help}`);
    }

    return found;
  }

  let words = [];
  for (const w of lexerWords(text, s.start, from)) {
    if (w.kind !== WordKind.Comment) words.push(w);
  }

  let before = words[words.length - 1];
  if (before.kind === WordKind.Line || before.kind === WordKind.Bad) return found;
  let place = textWordsIsSongKey(s.keyword) ? '' : s.keyword;
  if (place === 'profile' && words.length > 1) {
    let sign = typed.startsWith('-') ? '-' : '+';
    for (let q = 0; q < Quirk.Count; q++) {
      textHelpOffer(found, sign + quirkNames()[q], sign + quirkNames()[q], typed, span, QuirkHelp.All[q]);
    }
    return found;
  }

  let choices = textHelpChoicesOf(place, before.value);
  if (choices.length > 0) {
    let asked = textWordsFind(place, before.value) ?? textWordsFind('', before.value);
    textHelpOfferAll(found, choices, typed, span, asked === null ? '' : asked.help);
    return found;
  }

  if (place === 'flags') {
    let no = typed.startsWith('no-') ? 'no-' : '';
    for (let i = 0; i < TextWords.Flags.length; i++) {
      textHelpOffer(found, no + TextWords.Flags[i], no + TextWords.Flags[i], typed, span, TextWords.FlagHelps[i]);
    }
    return found;
  }

  for (const w of TextWords.All) {
    if (w.place !== place || (place.length === 0 && !textWordsIsSongKey(w.name))) continue;
    textHelpOffer(found, w.name, w.name, typed, span, `${w.form}${(w.form.length > 0 ? '. ' : '')}${w.help}`);
  }

  return found;
}

export function textHelpIsWord(c) { return (c >= 'a' && c <= 'z')
  || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c === '-' || c === '+' || c === '#' || c === '.'; }

export function textHelpInRows(s, offset) {
  let brace = patternParserBrace(s.text);
  return brace >= 0 && offset > s.start + brace && (offset < s.end || !s.closed);
}

// The column that a place of a row is in: 0 is the note; -1 in front of a cell. The words of the cell come with it.
export function textHelpCell(text, s, offset, format, found) {
  let start = offset === 0 ? 0 : text.lastIndexOf('\n', offset - 1) + 1;
  let row = rowTextRead(text, Math.max(start, s.start), offset);
  if (row.comment >= 0 || row.cells.length === 0) return;
  let cell = row.cells[row.cells.length - 1];
  let last = row.words[cell.to - 1];
  let typing = last.end === offset;
  let column = cell.to - cell.from - (typing ? 2 : 1), from = typing ? last.start : offset, to = offset;
  while (to < text.length && !lexerIsSpace(text[to]) && text[to] !== '|' && text[to] !== '\n' && text[to] !== '}') to++;
  let span = textSpan(from, to - from);
  let typed = typing ? last.value : '';
  if (column === 0) {
    textHelpOffer(found, '===', '===', typed, span, 'Releases the key.');
    textHelpOffer(found, '^^^', '^^^', typed, span, 'Cuts the note.');
    textHelpOffer(found, '~~~', '~~~', typed, span, 'Fades the note out.');
    textHelpOffer(found, '...', '...', typed, span, 'No note.');
    let upper = typed.toUpperCase();
    for (let n = 49; n < 85; n++) textHelpOffer(found, cellTextNoteName(n), cellTextNoteName(n), upper, span, 'A note.');
  } else if (column === 1) {
    textHelpOffer(found, '..', '..', typed, span, 'No instrument.');
    for (const one of textHelpNames(text, 'instrument')) textHelpNumber(found, one, typed, span);
    if (found.length > 1) return;
    for (const one of textHelpNames(text, 'sample')) textHelpNumber(found, one, typed, span);
  } else if (column === 2) {
    textHelpOffer(found, '...', '...', typed, span, 'Nothing.');
    for (let i = 1; i < VolumeCommand.Raw; i++) {
      let command = i;
      if (!effectLettersHasVolume(format, command)) continue;
      let letter = effectLettersVolumeLetterOf(command) + '';
      textHelpOffer(found, letter + '00', letter + '00', typed, span,
        `0 to ${effectLettersVolumeMax(format, command)}: ${TextHelp.VolumeNames[i]}.`);
    }
  } else if (column === 3) {
    for (const info of effectHelpFor(format)) {
      let letters = info.letter.padEnd(3, '0').slice(0, 3).replaceAll('x', '0').replaceAll('y', '0');
      textHelpOffer(found, letters, letters, typed, span, `${info.name}. ${info.help}`);
    }
  }
}

export function textHelpNumber(found, s, typed, span) {
  if (s.result.number < 1) return;
  let number = numText(s.result.number).padStart(2, '0');
  textHelpOffer(found, number, number, typed, span, s.result.text.length > 0 ? s.result.text : `${s.keyword} ${number}`);
}

// The statements of a kind, with only their numbers and names read.
export function textHelpNames(text, keyword) {
  let all = [], found = [];
  lexerSections(text, 0, 1, [], all);
  for (const s of all) {
    if (s.keyword !== keyword) continue;
    let r = new SectionResult(keyword);
    let c = new WordCursor(s.text.slice(0, lexerLineEnd(s.text, 0)), keyword, r.issues);
    c.take();
    r.number = c.isNumber ? numInt(c.take().value, -1) : -1;
    r.text = c.peek.kind === WordKind.Text ? c.peek.value : '';
    s.result = r;
    found.push(s);
  }

  return found;
}

export function textHelpNameOf(text, keyword, number) {
  for (const s of textHelpNames(text, keyword)) {
    if (s.result.number === number) return s.result.text.length > 0 ? s.result.text : `${keyword} ${number}`;
  }

  return '';
}

// The help for a place, or null.
export function textHelpHover(text, offset) {
  offset = Math.min(text.length, Math.max(0, offset));
  let sections = [];
  lexerSections(text, 0, 1, [], sections);
  for (const s of sections) {
    if (offset < s.start || offset >= s.end) continue;
    if (s.keyword === 'pattern' && textHelpInRows(s, offset)) return textHelpCellHover(text, s, offset, textParserFormatOf(sections));
    for (const w of lexerWords(text, s.start, s.end)) {
      if (offset < w.start || offset >= w.end) continue;
      return w.kind === WordKind.Word ? textHelpWordHover(text, s, w) : null;
    }
  }

  return null;
}

export function textHelpWordHover(text, s, w) {
  let span = textSpan(w.start, w.end - w.start);
  let known = w.start === s.start ? textWordsFind('', w.value) : textWordsFind(textWordsIsSongKey(s.keyword) ? '' : s.keyword, w.value);
  if (known !== null) {
    return trackerHover(span, `${known.name}${(known.form.length > 0 ? ' ' + known.form : '')}`, known.help);
  }
  if (s.keyword === 'sequence') {
    if (w.value === '+') return trackerHover(span, '+', 'This order is passed over.');
    if (w.value === '-') return trackerHover(span, '-', 'The song ends here.');
    let name = textHelpNameOf(text, 'pattern', numInt(w.value, -1));
    return name.length === 0 ? null : trackerHover(span, `pattern ${w.value}`, name);
  }

  if (s.keyword === 'flags') {
    let flag = TextWords.Flags.indexOf(w.value.startsWith('no-') ? w.value.slice(3, 3 + (w.value.length - 3)) : w.value);
    return flag < 0 ? null : trackerHover(span, w.value, TextWords.FlagHelps[flag]);
  }

  if (s.keyword !== 'profile' || w.value.length < 2) return null;
  let quirk = quirkOf(w.value.slice(1, 1 + (w.value.length - 1)));
  return quirk < 0 ? null : trackerHover(span, w.value, QuirkHelp.All[quirk]);
}

export function textHelpCellHover(text, s, offset, format) {
  let start = offset === 0 ? 0 : text.lastIndexOf('\n', offset - 1) + 1;
  let row = rowTextRead(text, Math.max(start, s.start), Math.min(lexerLineEnd(text, offset), s.end));
  for (let i = 0; i < row.words.length; i++) {
    let w = row.words[i];
    if (offset < w.start || offset >= w.end || w.kind !== WordKind.Word) continue;
    let span = textSpan(w.start, w.end - w.start);
    if (i === 0) return trackerHover(span, `Row ${w.value}`, '');
    for (const c of row.cells) {
      if (i < c.from || i >= c.to) continue;
      if (i === c.from) {
        return trackerHover(span, `Channel ${w.value}`, textHelpNameOf(text, 'channel', c.channel));
      }
      let read = cellTextRead(row.words, c.from + 1, c.to, format);
      if (read.code.length > 0 && i - c.from - 1 === read.word) return trackerHover(span, w.value, read.message);
      return textHelpColumnHover(text, read.cell, i - c.from - 1, w.value, span, format);
    }
  }

  return null;
}

export function textHelpColumnHover(text, cell, column, word, span, format) {
  if (word === '...' || word === '..') return null;
  let parameter = cell.note === TrackerNote.Parameter || cell.note === TrackerNote.ParameterSmooth;
  if (column === 0) {
    let what = (cell.note === TrackerNote.Off ? 'Releases the key.'
      : cell.note === TrackerNote.Cut ? 'Cuts the note.' : cell.note === TrackerNote.Fade
      ? 'Fades the note out.' : cell.note === TrackerNote.Parameter
      ? 'Sets a parameter of a plugin: slot, parameter, value 0 to 999.'
      : cell.note === TrackerNote.ParameterSmooth ? 'Glides a parameter of a plugin over the row.'
      : 'A note; C-5 plays a sample at its own rate.');
    return trackerHover(span, word, what);
  }

  if (column === 1) {
    let name = textHelpNameOf(text, parameter ? 'plugin' : 'instrument', cell.instrument);
    if (name.length === 0 && !parameter) name = textHelpNameOf(text, 'sample', cell.instrument);
    return trackerHover(span, `${(parameter ? 'Plugin' : 'Instrument')} ${cell.instrument}`, name);
  }

  if (parameter) {
    return trackerHover(span, column === 2 ? `Parameter ${cell.volume}` : `Value ${cell.param}`,
      column === 2 ? 'Counted from 0.' : '0 to 999.');
  }
  if (column === 2) {
    return trackerHover(span, word, `The volume column: ${TextHelp.VolumeNames[cell.volumeCommand]}.`);
  }
  let best = null;
  for (const info of effectHelpFor(format)) {
    if (info.effect !== cell.effect || (info.subCommand >= 0 && info.subCommand !== cell.param >> 4)) continue;
    if (best === null || info.subCommand >= 0) best = info;
  }

  if (best === null) {
    return trackerHover(span, word, 'An effect that this format does not define; it is kept.');
  }
  let more = (best.range.length > 0 ? ' ' + best.range : '') + (best.memory.length > 0 ? ' ' + best.memory : '');
  return trackerHover(span, `${best.letter} ${best.name}`, best.help + more);
}
