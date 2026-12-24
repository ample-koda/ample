// The coloured pieces of a text as exact spans, for the comparisons of the highlighters: [line, start, length, kind] in order, lines from 0, start and length in
// UTF-16 units. spec-tests/highlighting/spans holds them for the songs of the corpus, one row per line: "line: start+length kind, start+length kind".
//   node tools/highlight-spans.mjs <texts.json>   prints the spans the web lexer gives for each text of a JSON list (HighlightTwinTests compares them with C#)
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { startState, tokenizeLine } from '../web/codemirror/ample-lexer.mjs';

/** The spans of the web lexer over a text. */
export function lexerSpans(text) {
  const state = startState();
  return text.split('\n').flatMap((line, i) => tokenizeLine(line, state).map(([start, length, kind]) => [i, start, length, kind]));
}

/** Spans as text: a row for each line that has any, its number from 1. */
export function formatSpans(spans) {
  const rows = new Map();
  for (const [line, start, length, kind] of spans) {
    if (!rows.has(line)) rows.set(line, []);
    rows.get(line).push(`${start}+${length} ${kind}`);
  }
  return [...rows].map(([line, row]) => `${line + 1}: ${row.join(', ')}\n`).join('');
}

/** The spans of a line that is written as "kind:text kind:text" (spec-tests/highlighting/cases.json), a space in a text as _: each text is looked up behind the one before. */
export function writtenSpans(line, pieces) {
  let at = 0;
  const spans = [];
  for (const piece of pieces.split(' ').filter(Boolean)) {
    const colon = piece.indexOf(':'), kind = piece.slice(0, colon), text = piece.slice(colon + 1);
    const start = line.replaceAll(' ', '_').indexOf(text, at);
    if (start < 0) throw new Error(`${JSON.stringify(text)} does not follow in ${JSON.stringify(line)}`);
    spans.push([start, text.length, kind]);
    at = start + text.length;
  }
  return spans;
}

/** Per line, the kind of each UTF-16 unit that is not a space: two highlighters that split equal colours in another way compare as equal, every other difference shows. */
export function paint(text, spans, name = (kind) => kind) {
  const lines = text.split('\n'), painted = lines.map((line) => Array(line.length).fill(null));
  for (const [line, start, length, kind] of spans) {
    for (let i = start; i < start + length; i++) if (!/\s/.test(lines[line][i])) painted[line][i] = name(kind);
  }
  return painted;
}

/** Where two painted texts differ, as spans: { line, start, length, text, want, have }. */
export function differences(text, want, have) {
  const found = [];
  text.split('\n').forEach((line, i) => {
    for (let at = 0; at < line.length; at++) {
      const a = want[i][at], b = have[i][at], start = at;
      if (a === b) continue;
      while (at + 1 < line.length && want[i][at + 1] === a && have[i][at + 1] === b && !/\s/.test(line[at + 1])) at++;
      found.push({ line: i + 1, start, length: at + 1 - start, text: line.slice(start, at + 1), want: a, have: b });
    }
  });
  return found;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === path.resolve(process.argv[1])) {
  const texts = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  process.stdout.write(JSON.stringify(texts.map((text) => formatSpans(lexerSpans(text)))));
}
