// The highlighting corpus (spec-tests/highlighting): how each editor colours a set of songs, as text files a person can read in a diff.
// This tool runs the web editor and the VS Code grammar; tests/Ample.Lsp.Tests/HighlightCorpusTests.cs runs the C# side (Serendipity, Visual Studio, the LSP).
//   node tools/highlight-corpus.mjs --write     writes the expected files of the web editor and VS Code, and the exact spans
//   node tools/highlight-corpus.mjs --check     fails when an expected file is not what the editor gives now
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { formatSpans, lexerSpans } from './highlight-spans.mjs';
import { root, vscodeTokenizer, webTokenizer } from './highlight-tokens.mjs';

/** The folders with a songs.json; music/ is private, so a public tree has only the first. */
export const CORPUS_FOLDERS = ['spec-tests/highlighting', 'music/beyond-perception/highlighting'].filter((folder) => fs.existsSync(path.join(root, folder, 'songs.json')));

const SHOWN_CHARACTERS = 32;

/** FNV-1a (32 bit) over the UTF-16 units of a text, as 8 hex digits; HighlightCorpusTests.Hash is the same. */
export function hash(text) {
  let h = 0x811c9dc5;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 0x01000193) >>> 0;
  return h.toString(16).padStart(8, '0');
}

/**
 * The colouring of a text: every different line once ("line number xhow-often  kind:text kind:text ..."), in the order of the text. A line shows its first
 * tokens (songs.json says how many) and a hash of the rest, a long token its first characters and its length.
 */
export function format(text, tokens, shown = 30) {
  const lines = text.split('\n');
  const perLine = new Map();
  for (const [line, start, length, kind] of tokens) {
    if (!perLine.has(line)) perLine.set(line, []);
    const word = lines[line].slice(start, start + length);
    const cut = word.length <= SHOWN_CHARACTERS ? word : `${word.slice(0, SHOWN_CHARACTERS)}~${word.length}`;
    perLine.get(line).push(`${kind}:${cut}`);
  }
  const seen = new Map();
  for (const [line, pieces] of [...perLine].sort((a, b) => a[0] - b[0])) {
    const rest = pieces.slice(shown);
    const more = rest.length ? ` +${rest.length} ${hash(rest.join(' '))}` : '';
    const row = pieces.slice(0, shown).join(' ') + more;
    if (seen.has(row)) seen.get(row).times++;
    else seen.set(row, { line: line + 1, times: 1 });
  }
  return [...seen].map(([row, { line, times }]) => `${line}${times > 1 ? ` x${times}` : ''}  ${row}\n`).join('');
}

/** Every song of the corpus: its name, its text (LF) and where its expected files are. */
export function songs() {
  return CORPUS_FOLDERS.flatMap((folder) => {
    const list = JSON.parse(fs.readFileSync(path.join(root, folder, 'songs.json'), 'utf8'));
    return Object.entries(list.songs).map(([name, file]) => ({
      name,
      shown: list.shownTokens,
      text: fs.readFileSync(path.join(root, file), 'utf8').replaceAll('\r\n', '\n'),
      // the exact spans, for the public songs only (music/ is long, and HighlightTwinTests compares every song of the repository)
      spans: folder.startsWith('spec-tests') ? path.join(root, folder, 'spans', `${name}.txt`) : null,
      expected: (editor) => path.join(root, folder, 'expected', `${name}.${editor}.txt`),
    }));
  });
}

/** The first line on which two texts differ, for a message. */
export function firstDifference(have, want) {
  const a = have.split('\n'), b = want.split('\n');
  const at = a.findIndex((line, i) => line !== b[i]);
  return `line ${at + 1}:\n  now      ${a[at] ?? '(nothing)'}\n  expected ${b[at] ?? '(nothing)'}`;
}

/** The expected files that differ from what the editors give now, as messages; with write they are written instead. */
export async function run({ write }) {
  const editors = { web: await webTokenizer(), vscode: await vscodeTokenizer() };
  const problems = [];
  for (const song of songs()) {
    if (write && song.spans) { fs.mkdirSync(path.dirname(song.spans), { recursive: true }); fs.writeFileSync(song.spans, formatSpans(lexerSpans(song.text))); }
    for (const [editor, tokenize] of Object.entries(editors)) {
      if (!tokenize) continue;
      const now = format(song.text, tokenize(song.text), song.shown), file = song.expected(editor);
      if (write) { fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, now); continue; }
      const want = fs.existsSync(file) ? fs.readFileSync(file, 'utf8').replaceAll('\r\n', '\n') : '';
      if (now !== want) problems.push(`${path.relative(root, file)} ${firstDifference(now, want)}`);
    }
  }
  return problems;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === path.resolve(process.argv[1])) {
  const write = process.argv.includes('--write');
  const problems = await run({ write });
  for (const problem of problems) console.error(problem);
  if (problems.length) console.error(`${problems.length} recorded colourings differ; when that is meant, run node tools/highlight-corpus.mjs --write and review the diff.`);
  process.exit(problems.length ? 1 : 0);
}
