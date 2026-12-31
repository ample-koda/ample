#!/usr/bin/env node
// Fails on a reader that keeps "inside a text" by itself without asking the one rule for an escaped quote: Quotes.Escape (src/Ample.Language/Quotes.cs) or
// escapes (web/lib/quotes.mjs). A reader that flips at every " takes the \" in "He said \"hello" for the end of the text; one that looks back at the
// character before it takes the closing quote of "a \\" for an escaped one. Both cut a comment, a brace or a section in the wrong place.
// Three forms are found on a line with a quote literal: `x = !x`, `x = true` or `x = false` (the form with two branches), and a look at the character
// before; and under src/Ample.Language and web/lib a search for the next quote (IndexOf('"')). The rule is asked in the same function, a few lines above.
// A reader of a language without escapes says so on the same line or the line above: `// quotes-ok: <reason>`.
// Known, not seen by this check (a reader of these kinds is read by a person):
//   - a reader that is a regex with a quote in it (OneLineBlock.HeaderStart has one, with its own rule for a quoted name);
//   - Split('"') and Trim('"'), which cut at every quote;
//   - a walker that keeps its state in a number or an enum instead of a true/false;
//   - a search for the next quote (IndexOf) outside src/Ample.Language and web/lib.
// The next guard is the list of the regexes with a quote, each with its reason.
// Usage: node tools/check-quotes.mjs
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const FOLDERS = ['src', 'web/app', 'web/lib', 'web/remix', 'web/codemirror', 'tools'];
const NEAR = 8;   // the rule is asked in the same loop, at most this many lines above
const QUOTE = /'\\?"'|"\\""/;
const FLIP = /\b(\w+) = !\1\b/;
const SET = /\b\w+ = (?:true|false)\b/;   // the form with two branches: quoted = true in one, quoted = false in the other
const TESTS_QUOTE = /[!=]==?\s*(?:'\\?"'|"\\"")/;
const LOOK_BACK = /\[\s*\w+\s*-\s*1\s*\]\s*[!=]==?\s*(?:'\\\\'|"\\\\")/;
const NEXT_QUOTE = /\b(?:[iI]ndexOf|[lL]astIndexOf)\(\s*(?:'\\?"'|"\\"")/;   // a reader that looks for the next quote
const NEXT_QUOTE_IN = /^(?:src\/Ample\.Language|web\/lib)\//;
const ASKS = /\bQuotes\.Escape(?:From4)?\(|\bescapes(?:From4)?\(|\bStatements\.QuotedLength\(/;
const OK = /quotes-ok:\s*\S/;
// where a function starts: an ask above it is the ask of another function
const HEADER = /^\s*(?:(?:public|private|internal|protected)\b.*\(|(?:export\s+)?(?:async\s+)?function\b|(?:export\s+)?const \w+ = (?:async\s*)?\(?[\w\s,{}=[\]]*\)?\s*=>\s*\{\s*$)/;

function asked(lines, i) {
  for (let k = i; k >= Math.max(0, i - NEAR); k--) {
    if (ASKS.test(lines[k])) return true;
    if (k < i && HEADER.test(lines[k])) return false;
  }
  return false;
}

/** The lines (from 1) of a file that read quotes by hand: [{ line, text }]. `file` is its path from the repository root. */
export function handMade(source, file = '') {
  const lines = source.split(/\r?\n/), found = [], nextQuote = NEXT_QUOTE_IN.test(file);
  for (let i = 0; i < lines.length; i++) {
    const text = lines[i];
    if (text.length > 600 || /^\s*(?:\/\/|\*|\/\*)/.test(text)) continue;
    const walks = QUOTE.test(text) && (FLIP.test(text) || (TESTS_QUOTE.test(text) && SET.test(text)) || LOOK_BACK.test(text));
    const seeks = nextQuote && NEXT_QUOTE.test(text);
    if (!walks && !seeks) continue;
    if (OK.test(text) || (i > 0 && OK.test(lines[i - 1]))) continue;
    if (!LOOK_BACK.test(text) && asked(lines, i)) continue;
    found.push({ line: i + 1, text: text.trim() });
  }
  return found;
}

const isSource = (file) => /\.(cs|js|mjs)$/.test(file) && !/(^|\/)(test|vendor|obj|bin)\//.test(file) && !/\.test\.mjs$/.test(file);

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
  const listed = execFileSync('git', ['ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', ...FOLDERS], { cwd: root, encoding: 'utf8', maxBuffer: 1 << 26 });
  const files = listed.split('\0').filter((f) => isSource(f) && fs.existsSync(path.join(root, f)));
  const hits = files.flatMap((f) => handMade(fs.readFileSync(path.join(root, f), 'utf8'), f).map((h) => `${f}:${h.line}  ${h.text}`));
  if (hits.length) {
    console.error(`${hits.length} reader(s) walk over quotes without the one rule for an escaped quote:\n  ${hits.join('\n  ')}`);
    console.error('Ask Quotes.Escape (C#) or escapes (web/lib/quotes.mjs) first, or say why there is no escape: // quotes-ok: <reason>');
    process.exit(1);
  }
  console.log(`check-quotes: ${files.length} files, every reader of quotes asks the one rule or says why not.`);
}
