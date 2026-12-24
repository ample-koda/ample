// The public calls of the text form: the twin of src/Ample.Tracker/Text/TextFacade.cs and EffectsFacade.cs, written by hand.
import { TrackerFormat, TrackerSeverity, trackerIssue, trackerPlace } from '../model/enums.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { numInt } from '../foundations/num.mjs';
import { cellBlocksRead, cellBlocksWrite } from './cell-blocks.mjs';
import { cellTextNoteName, cellTextNoteOf, cellTextRead, cellTextWrite } from './cell-text.mjs';
import { effectHelpFor } from './effect-help.mjs';
import { formatterFormat } from './formatter.mjs';
import { importerToText } from './importer.mjs';
import { Word, WordKind, lexerIsSpace, lexerLineEnd, lexerSkipSpace, lexerWords } from './lexer.mjs';
import { TrackerText, trackerExtract, trackerParse, trackerSampleSourceOf, trackerTextOptions } from './options.mjs';
import { textHelpComplete, textHelpHover } from './text-help.mjs';
import { textParserRead } from './text-parser.mjs';
import { textTidyTidy } from './text-tidy.mjs';
import { textTokensOf } from './text-tokens.mjs';

const noSamples = () => null;

function looksLike(text) {
  for (let at = 0; at < text.length;) {
    const end = lexerLineEnd(text, at), p = lexerSkipSpace(text, at, end);
    if (p < end && text[p] !== '#') {
      const words = lexerWords(text, p, end);
      return words.length > 1 && words[0].value === 'tracker' && numInt(words[1].value, -1) >= 0;
    }
    at = end + 1;
  }
  return false;
}

// Reads a text. samples(path) gives the WAV file of a path as a Uint8Array or as { wav, sha256 }, or null: then the text is refused
// (AMP7021). A file without bytes says that the caller goes on without it: the sample is missing and silent.
// With an earlier result (previous) only the statements that changed are read again.
function parse(text, samples = noSamples, limits = TrackerLimitsK.Default, token = null, previous = null) {
  const r = textParserRead(text, previous === null ? null : previous.map, trackerSampleSourceOf(samples), limits, token);
  return trackerParse(r.issues.errors > 0 ? null : r.module, r.map, [...r.issues.items]);
}

export const trackerText = Object.freeze({
  version: TrackerText.Version,
  looksLike,
  parse,
  format: (module, options = {}) => formatterFormat(module, trackerTextOptions(options)),
  formatText: textTidyTidy,
  tokens: textTokensOf,
  complete: textHelpComplete,
  hover: textHelpHover,
});

export const trackerImport = Object.freeze({
  toText(module, samplesFolder, token = null) {
    const made = importerToText(module, samplesFolder, token);
    return trackerExtract(made.text, made.files.map((f) => ({ path: f.path, bytes: f.bytes })));
  },
});

// A cell has no comment: a hash sign is an effect here.
function cellWordsOf(text) {
  const words = [];
  for (let p = lexerSkipSpace(text, 0, text.length); p < text.length; p = lexerSkipSpace(text, p, text.length)) {
    const start = p;
    while (p < text.length && !lexerIsSpace(text[p])) p++;
    words.push(new Word(WordKind.Word, start, p, text.slice(start, p), words.length === 0));
  }
  return words;
}

// The one reader and writer of cells. readCell gives { issue, cell }: the issue is null when the cell is good.
export const cellCodec = Object.freeze({
  readCell(text, format) {
    const words = cellWordsOf(text), read = cellTextRead(words, 0, words.length, format);
    if (read.code === '') return { issue: null, cell: read.cell };
    const at = words[read.word];
    return { issue: trackerIssue(read.code, TrackerSeverity.Error, read.message, trackerPlace(1, at.start + 1, at.end + 1)), cell: read.cell };
  },
  writeCell: cellTextWrite,
  noteName: cellTextNoteName,
  noteOf: cellTextNoteOf,
  writeBlock: cellBlocksWrite,
  readBlock: cellBlocksRead,
});

const effects = Object.values(TrackerFormat).map((format) => Object.freeze(effectHelpFor(format)));

export const trackerEffects = Object.freeze({ for: (format) => effects[format] });
