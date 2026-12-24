// The twin of src/Ample.Tracker/Text/TextTokens.cs: the same names, the same order of work, the same bits.
import { numIsNumber } from '../foundations/num.mjs';
import { profilesNames } from '../model/profiles.mjs';
import { quirkOf } from '../model/quirk.mjs';
import { cellTextNoteOf, cellTextRead } from './cell-text.mjs';
import { WordKind, lexerIsHex, lexerLineEnd, lexerSections, lexerSkipSpace, lexerWords } from './lexer.mjs';
import { TrackerTokenKind, trackerToken } from './options.mjs';
import { patternParserBrace } from './pattern-parser.mjs';
import { rowTextRead } from './row-text.mjs';
import { textParserFormatOf } from './text-parser.mjs';
import { TextWords, textWordsFind, textWordsIsSongKey, textWordsIsStatement } from './text-words.mjs';

// Gives every word of a text its kind, for the colours.

// The words in order.
export function textTokensOf(text) {
  let tokens = [];
  let sections = [];
  lexerSections(text, 0, 1, [], sections);
  let format = textParserFormatOf(sections);
  let at = 0;
  for (const s of sections) {
    textTokensBetween(text, at, s.start, tokens);
    if (s.keyword === 'pattern') textTokensPattern(text, s, format, tokens);
    else textTokensSection(text, s, tokens);
    at = s.end;
  }

  textTokensBetween(text, at, text.length, tokens);
  return tokens;
}

export function textTokensAdd(tokens, kind, w) {
  if (w.end > w.start) tokens.push(trackerToken(kind, w.start, w.end - w.start));
}

// Between two statements there are only comments.
export function textTokensBetween(text, from, to, tokens) {
  for (const w of lexerWords(text, from, to)) {
    textTokensAdd(tokens, w.kind === WordKind.Comment ? TrackerTokenKind.Comment : TrackerTokenKind.Unknown, w);
  }
}

export function textTokensIsAny(word, list) { return list.indexOf(word) >= 0; }

// Whether a word is a choice that some statement knows.
export function textTokensIsChoice(word) {
  if (textTokensIsAny(word, TextWords.Formats) || textTokensIsAny(word, TextWords.Pitches) || textTokensIsAny(word,
    TextWords.Tempos) || textTokensIsAny(word, TextWords.Mixes) || textTokensIsAny(word, TextWords.Resamplings)) return true;
  if (textTokensIsAny(word, TextWords.Ramps) || textTokensIsAny(word, TextWords.NewNotes) || textTokensIsAny(word,
    TextWords.Checks) || textTokensIsAny(word, TextWords.Actions) || textTokensIsAny(word, TextWords.Velocities)) return true;
  if (textTokensIsAny(word, TextWords.PluginVolumes) || textTokensIsAny(word, TextWords.Waves) || textTokensIsAny(word,
    TextWords.Storages) || textTokensIsAny(word, TextWords.Places) || textTokensIsAny(word, TextWords.Tunings)) return true;
  return textTokensIsAny(word, TextWords.Globals) || textTokensIsAny(word, TextWords.Routings);
}

// What a word of a statement is.
export function textTokensKindOf(place, word) {
  if (word.length === 0) return TrackerTokenKind.Unknown;
  if (textWordsFind(place, word) !== null || textWordsFind(textWordsIsSongKey(place) ? '' : '-',
    word) !== null) return TrackerTokenKind.Option;
  if (place === 'profile') {
    if ((word[0] === '+' || word[0] === '-') && quirkOf(word.slice(1, 1 + (word.length - 1))) >= 0) return TrackerTokenKind.Option;
    for (const name of profilesNames()) {
      if (name === word) return TrackerTokenKind.Option;
    }

    return TrackerTokenKind.Unknown;
  }

  if (place === 'flags') {
    let flag = word.startsWith('no-') ? word.slice(3, 3 + (word.length - 3)) : word;
    return textTokensIsAny(flag, TextWords.Flags) ? TrackerTokenKind.Option : TrackerTokenKind.Unknown;
  }

  if (word[0] === '#') return TrackerTokenKind.Number;
  let dots = word.indexOf('..');
  if (cellTextNoteOf(dots > 0 ? word.slice(0, dots) : word) >= 1 && !numIsNumber(word)) return TrackerTokenKind.Note;
  if (word[0] >= '0' && word[0] <= '9' || word === '+' || word === '-' || numIsNumber(word)) return TrackerTokenKind.Number;
  if (textTokensIsChoice(word)) return TrackerTokenKind.Option;
  for (let i = 0; i < word.length; i++) {
    if (!lexerIsHex(word[i])) return TrackerTokenKind.Unknown;
  }

  return place === 'sample' || place === 'plugin' || place === 'macros'
    || place === 'origin' ? TrackerTokenKind.Number : TrackerTokenKind.Unknown;
}

export function textTokensSection(text, s, tokens) {
  let first = true, data = false;
  let depth = 0;
  let before = '';
  for (const w of lexerWords(text, s.start, s.end)) {
    if (w.kind === WordKind.Open) {
      depth++;
      data = s.keyword === 'chunk' || s.keyword === 'midi-map' || (s.keyword === 'plugin' && before === 'data');
    }

    if (w.kind === WordKind.Close) {
      depth--;
      data = false;
    }

    if (first) {
      textTokensAdd(tokens, textWordsIsStatement(w.value) ? TrackerTokenKind.Keyword : TrackerTokenKind.Unknown, w);
    } else if (w.kind === WordKind.Comment) textTokensAdd(tokens, TrackerTokenKind.Comment, w);
    else if (w.kind === WordKind.Text || w.kind === WordKind.Line) textTokensAdd(tokens, TrackerTokenKind.Text, w);
    else if (w.kind === WordKind.Bad) textTokensAdd(tokens, TrackerTokenKind.Unknown, w);
    else if (w.kind !== WordKind.Word) textTokensAdd(tokens, TrackerTokenKind.Punctuation, w);
    else if (data) textTokensAdd(tokens, TrackerTokenKind.Text, w);
    else if (before === '=' && w.value.length === 64) textTokensAdd(tokens, TrackerTokenKind.Number, w);
    else textTokensAdd(tokens, textTokensKindOf(s.keyword, w.value), w);
    first = false;
    before = w.value;
  }
}

export function textTokensPattern(text, s, format, tokens) {
  let brace = patternParserBrace(s.text), open = brace < 0 ? s.end : s.start + brace;
  let first = true;
  for (const w of lexerWords(text, s.start, open)) {
    if (first) textTokensAdd(tokens, TrackerTokenKind.Keyword, w);
    else if (w.kind === WordKind.Text) textTokensAdd(tokens, TrackerTokenKind.Text, w);
    else if (w.kind === WordKind.Comment) textTokensAdd(tokens, TrackerTokenKind.Comment, w);
    else {
      textTokensAdd(tokens, w.kind === WordKind.Word ? textTokensKindOf('pattern', w.value) : TrackerTokenKind.Unknown, w);
    }
    first = false;
  }

  if (brace < 0) return;
  tokens.push(trackerToken(TrackerTokenKind.Punctuation, open, 1));
  for (let at = open + 1; at < s.end; ) {
    let end = Math.min(lexerLineEnd(text, at), s.end), p = lexerSkipSpace(text, at, end), close = text.indexOf('}', p);
    let last = close >= 0 && close < end && s.closed && end === s.end;
    textTokensRow(text, p, last ? close : end, format, tokens);
    if (last) tokens.push(trackerToken(TrackerTokenKind.Punctuation, close, 1));
    if (last && close + 1 < end) textTokensBetween(text, close + 1, end, tokens);
    at = end + 1;
  }
}

export function textTokensRow(text, from, to, format, tokens) {
  let row = rowTextRead(text, from, to);
  let kinds = new Array(row.words.length).fill(null);
  for (let i = 0; i < kinds.length; i++) {
    let k = row.words[i].kind;
    kinds[i] = k === WordKind.Comment ? TrackerTokenKind.Comment
      : k === WordKind.Bar || (row.star && i === 1) ? TrackerTokenKind.Punctuation
      : i === 0 && row.row >= 0 ? TrackerTokenKind.Number : TrackerTokenKind.Unknown;
  }

  for (const c of row.cells) {
    if (c.channel > 0) kinds[c.from] = TrackerTokenKind.Number;
    let read = cellTextRead(row.words, c.from + 1, c.to, format);
    for (let i = c.from + 1; i < c.to; i++) {
      let column = i - c.from - 1;
      if (column > 3 || (read.code.length > 0 && column >= read.word)) break;
      kinds[i] = column === 0 ? TrackerTokenKind.Note : column === 1
        ? TrackerTokenKind.Instrument : column === 2 ? TrackerTokenKind.Volume : TrackerTokenKind.Effect;
    }
  }

  for (let i = 0; i < kinds.length; i++) textTokensAdd(tokens, kinds[i], row.words[i]);
}
