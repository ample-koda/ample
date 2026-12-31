// The one rule for a backslash in a text between quotes, for everything that walks over a line of the song language: inside quotes a backslash
// takes the next character along, always. So \" does not end the text and \\ is one character. Nothing looks at what follows a quote.
// The twin of src/Ample.Language/Quotes.cs; spec-tests/quotes/cases.json holds both to it. The note language, a sequence and the lists of a
// tracker block have no escapes: their readers do not ask this. Pure. @ample:quotes
import { songVersionOf } from './statements.mjs';

/** From this version every reader takes the rule (AmpleVersions.QuoteRuleFrom). */
export const QUOTE_RULE_FROM = 4;

const asked = new WeakMap();
let told = null;

/**
 * Runs `work` for a piece of a song whose version the caller knows (as Quotes.For in C#): the readers inside take that version and do not ask
 * the text. The reading around it comes back afterwards.
 */
export function withQuoteRule(version, work) {
  const before = told;
  told = version;
  try { return work(); } finally { told = before; }
}

/**
 * As escapes() for a reader of one line that did not step over an escaped character before ample 4 (the twin of Quotes.EscapeFrom4): only where
 * the caller said the version is ample 4 or later (withQuoteRule). A reader of one line that nobody told a version reads as before, for every song.
 */
export function escapesFrom4(text, i, quoted) {
  return told !== null && told >= QUOTE_RULE_FROM && escapes(text, i, quoted);
}

// a module or component file says its version on a line of its own (AmpleVersions.OfLines)
const FILE_LINE = /^ample[ \t]+([0-9]{1,3})\s*$/;
function versionOfLines(lines) {
  const own = lines.find((line) => FILE_LINE.test(line));
  return own ? Number(FILE_LINE.exec(own)[1]) : songVersionOf(lines);
}

/**
 * Whether a song is read as before ample 4 by the readers that had a reading of their own then (block comments, the values of a section): such a
 * song keeps what it read, so it sounds as it did. `song` is its text or its lines, taken as a whole song, as the parser takes it: a composition
 * line that states no version, and a song without a composition line, are ample 1; a component file says it on its own line. A reader that holds only a piece of a song cannot know that
 * here; its caller says the version with withQuoteRule.
 */
export function oldQuotes(song) {
  if (told !== null) return told < QUOTE_RULE_FROM;
  if (typeof song === 'string') return versionOfLines(song.split('\n')) < QUOTE_RULE_FROM;
  // the answer is kept per array of lines with the line it was read from, and asked again when that line is another one (an edit in place)
  const kept = asked.get(song);
  if (kept && kept.at >= 0 && song[kept.at] === kept.line) return kept.old;
  const old = versionOfLines(song) < QUOTE_RULE_FROM;
  const at = song.findIndex((line) => FILE_LINE.test(line) || /^\s*(?:composition|project)\s*"/.test(line));   // no such line: nothing is kept
  asked.set(song, { old, at, line: song[at] });
  return old;
}

/**
 * Whether the backslash at `i` takes the next character along: the caller steps over it. A line break is never stepped over, so a reader of
 * several lines still sees every line end; a text that ends in a backslash is not closed on its line.
 */
export function escapes(text, i, quoted) {
  return quoted && text[i] === '\\' && i + 1 < text.length && text[i + 1] !== '\n';
}
