// The token table of the highlighters (spec/highlighting.json, docs/language/20-highlighting.md): the generated files are current, every word of the language
// has its colour, and the web lexer, the C# lexer and the VS Code grammar colour a song the same way.
// node --test tools/highlighting.test.mjs   (the grammar part needs node_modules, like highlight-corpus)
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import Module from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { outputs, stale } from './gen-highlighting.mjs';
import { format, songs } from './highlight-corpus.mjs';
import { root, vscodeTokenizer } from './highlight-tokens.mjs';
import { highlightTable, templates } from './highlighting-table.mjs';
import { startState, tokenizeLine } from '../web/codemirror/ample-lexer.mjs';
import { differences, formatSpans, lexerSpans, paint, writtenSpans } from './highlight-spans.mjs';

const table = highlightTable();
const readJson = (file) => JSON.parse(fs.readFileSync(path.join(root, file), 'utf8'));

/** The pieces of the last line of a text, as "kind:word". */
function last(...lines) {
  return lexerSpans(lines.join('\n')).filter(([line]) => line === lines.length - 1).map(([line, start, length, kind]) => `${kind}:${lines[line].slice(start, start + length)}`);
}

test('the generated files are what the table gives', () => {
  assert.deepEqual(stale(outputs(table)), []);
});

test('a changed table, a hand edit and a missing file are each found', () => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-highlighting-'));
  try {
    const files = outputs(table);
    for (const [file, text] of files) {
      fs.mkdirSync(path.dirname(path.join(folder, file)), { recursive: true });
      fs.writeFileSync(path.join(folder, file), text.replaceAll('\n', '\r\n'));
    }
    assert.deepEqual(stale(files, folder), []);
    const more = structuredClone(table);
    more.groups.units.words.push('parsec');
    assert.deepEqual(stale(outputs(more), folder), files.map(([file]) => file).filter((f) => !f.endsWith('ampletracker.tmLanguage.json')),
      'a new unit reaches every editor (a tracker text has no units)');
    fs.appendFileSync(path.join(folder, files[0][0]), '// by hand\n');
    fs.rmSync(path.join(folder, files[1][0]));
    assert.deepEqual(stale(files, folder), [files[0][0], files[1][0]]);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
});

test('the table holds every word of the spec files it reads', () => {
  const tokens = readJson('spec/tokens.json'), ops = readJson('spec/note-ops.json');
  const has = (group, words) => assert.deepEqual(words.filter((w) => !table.groups[group].words.includes(w)), [], group);
  has('keywords', tokens.keywords);
  has('moduleWords', tokens.modules);
  for (const [name, group] of Object.entries({ definition: 'definitionWords', control: 'controlWords', statement: 'statementWords', component: 'componentWords',
    operator: 'operatorWords', literal: 'literalWords' })) has(group, tokens.codeKeywords[name]);
  assert.deepEqual(Object.keys(tokens.codeKeywords).sort(), ['component', 'control', 'definition', 'literal', 'operator', 'statement'], 'a new word class needs a group');
  has('functions', [...ops.operators, ...ops.drumOps].map((o) => o.id));
  has('blockTypes', templates().flatMap((t) => [t.id, ...(t.aliases ?? [])]));
  for (const [name, group] of Object.entries(table.groups)) assert.ok(group.words.length, name);
});

test('every block type, parameter, section and option of the templates has its colour in the web editor', () => {
  const missed = [];
  let count = 0;
  const check = (expected, line, where) => { count++; if (!line.includes(expected)) missed.push(`${where}: ${expected}`); };
  const section = (type, s) => {
    check(`parameter:${s.kind}`, last(`${type} x {`, `  ${s.kind} {`), type);
    for (const o of s.options ?? []) {
      check(`parameter:${o.name}`, last(`${type} x {`, `  ${s.kind} {`, `    ${o.name} 1`), `${type}.${s.kind}`);
      check(`parameter:${o.name}`, last(`${type} x {`, `  ${s.kind} { ${s.options[0].name} 1  ${o.name} 1 }`), `${type}.${s.kind} on one line`);
    }
    for (const inner of s.sections ?? []) section(type, inner);
  };
  for (const t of templates()) {
    for (const id of [t.id, ...(t.aliases ?? [])]) check(`blockType:${id}`, last(`${id} x {`), id);
    for (const p of t.parameters) check(`parameter:${p.name}`, last(`${t.id} x {`, `  ${p.name} 1`), t.id);
    for (const s of t.sections ?? []) section(t.id, s);
  }
  assert.ok(count > 1500, `only ${count} words`);
  assert.deepEqual(missed, []);
});

test('the web lexer gives the pieces of the C# lexer', () => {
  // HighlightCorpusTests checks the same files with the C# lexer (AmpleHighlighter), so the two are equal on every song of the corpus
  for (const song of songs()) {
    const recorded = fs.readFileSync(song.expected('serendipity'), 'utf8').replaceAll('\r\n', '\n');
    assert.equal(format(song.text, lexerSpans(song.text), song.shown), recorded, song.name);
  }
});

/** The song and component files of the repository (what a person has of their own next to it does not count). */
function songFiles() {
  const listed = execFileSync('git', ['-C', root, 'ls-files', '-z', '--', '*.amplet', '*.amplec'], { encoding: 'utf8' });
  return listed.split('\0').filter((file) => file && fs.existsSync(path.join(root, file)));
}

/** The text of a module in a song has scopes of its own (tools/tracker-grammar.mjs); these are the kinds the lexer gives (KIND_OF of tracker-lines.mjs). */
const TRACKER_KIND = Object.fromEntries(Object.entries({
  keyword: ['keyword.control.statement'], parameter: ['entity.other.attribute-name.option'], type: ['entity.name.type.note'],
  number: ['constant.numeric', 'constant.numeric.color', 'constant.numeric.row', 'constant.numeric.channel'],
  text: ['string.quoted.double', 'string.unquoted.line', 'string.unquoted.data'], comment: ['comment.line.number-sign'],
  punctuation: ['block.begin', 'block.end'].map((s) => `punctuation.definition.${s}`).concat(['cell', 'same', 'value'].map((s) => `punctuation.separator.${s}`)),
  name: ['variable.other.instrument'], port: ['constant.language.volume'], operator: ['entity.name.function.effect'],
}).flatMap(([kind, scopes]) => scopes.map((scope) => [`${scope}.ampletracker`, kind])));

/** The kind of each scope of the VS Code grammar. */
function kindOfScope() {
  const kinds = new Map([...table.kinds.map((k) => [k.textmate, k.id]), ['comment.block', 'comment']]);
  assert.equal(kinds.size, table.kinds.length + 1, 'each kind has a scope of its own');
  return (scope) => kinds.get(scope) ?? TRACKER_KIND[scope] ?? scope;
}

test('the VS Code grammar colours every character of every song as the lexer does', async (t) => {
  // no exceptions: a line that only the grammar reads differently is a case with a reason in spec-tests/highlighting/cases.json
  const tokenize = await vscodeTokenizer();
  if (!tokenize) { t.skip('vscode-textmate is not installed'); return; }
  const name = kindOfScope(), files = [...songFiles(), ...fs.readdirSync(path.join(root, 'spec-tests/highlighting/songs')).map((file) => `spec-tests/highlighting/songs/${file}`)];
  const differ = [];
  let characters = 0;
  for (const file of new Set(files)) {
    const text = fs.readFileSync(path.join(root, file), 'utf8').replaceAll('\r\n', '\n');
    characters += text.length;
    for (const d of differences(text, paint(text, lexerSpans(text)), paint(text, tokenize(text), name))) {
      differ.push(`${file}:${d.line} ${d.start}+${d.length} ${d.text}: ${d.want}, in VS Code ${d.have}`);
    }
  }
  assert.ok(files.length > 200 && characters > 1_000_000, `${files.length} files, ${characters} characters`);
  assert.deepEqual(differ, []);
});

const CASES = readJson('spec-tests/highlighting/cases.json');
const caseText = (c) => [...(c.before ?? CASES.block), c.line].join('\n');

test('each written case has exactly its pieces in the web lexer', () => {
  for (const c of CASES.cases) {
    const text = caseText(c), line = text.split('\n').length - 1;
    assert.deepEqual(lexerSpans(text).filter(([at]) => at === line).map(([, ...span]) => span), writtenSpans(c.line, c.pieces), c.name);
  }
});

test('each written case has its colours in VS Code, but for the differences that are written with it', async (t) => {
  const tokenize = await vscodeTokenizer();
  if (!tokenize) { t.skip('vscode-textmate is not installed'); return; }
  const name = kindOfScope();
  for (const c of CASES.cases) {
    const text = caseText(c), line = text.split('\n').length - 1;
    const written = (pieces) => paint(text, writtenSpans(c.line, pieces).map((span) => [line, ...span]))[line];
    assert.deepEqual(paint(text, tokenize(text), name)[line], written(c.vscode?.pieces ?? c.pieces), c.name);
    if (c.vscode) assert.ok(c.vscode.why && differences(c.line, [written(c.pieces)], [written(c.vscode.pieces)]).length, `${c.name}: no longer different, or no reason`);
  }
});

test('the comparison finds one character, a shift, a length and an order', () => {
  const text = 'ab  cd\n\uD83C\uDFB9 x', spans = [[0, 0, 2, 'name'], [0, 4, 2, 'port'], [1, 3, 1, 'name']];
  const have = (...changed) => differences(text, paint(text, spans), paint(text, changed)).map((d) => `${d.line} ${d.start}+${d.length} ${d.want}>${d.have}`);
  assert.deepEqual(have(...spans), []);
  assert.deepEqual(have([0, 0, 1, 'name'], [0, 1, 1, 'name'], ...spans.slice(1)), [], 'one colour in two pieces looks the same');
  assert.deepEqual(have([0, 0, 1, 'name'], ...spans.slice(1)), ['1 1+1 name>null'], 'the second character of a word');
  assert.deepEqual(have(spans[0], [0, 4, 2, 'port'], [1, 2, 1, 'name']), ['2 3+1 name>null'], 'UTF-16 units');
  assert.notEqual(formatSpans([...spans].reverse()), formatSpans(spans));
  assert.equal(formatSpans(spans), '1: 0+2 name, 4+2 port\n2: 3+1 name\n');
});

test('the recorded spans are what the web lexer gives', () => {
  // HighlightCorpusTests checks the same files with the C# lexer
  for (const song of songs().filter((s) => s.spans)) assert.equal(formatSpans(lexerSpans(song.text)), fs.readFileSync(song.spans, 'utf8').replaceAll('\r\n', '\n'), song.name);
});

test('code after a block comment on its line has its colours in VS Code too', async (t) => {
  const tokenize = await vscodeTokenizer();
  if (!tokenize) { t.skip('vscode-textmate is not installed'); return; }
  const lines = ['composition "x" { tempo 120 }', 'use koda.kit@1 k {}', 'synth s {', '  gain -3 dB', '  notes C4 D#4', '}', 'let a = 3',
    'helper after(Int n) -> Notes {', '  var x = n', '  if (x > 1) { return a }', '  x = 2', '}'];
  const comments = { 'on the line': '/* a # b */ ', 'from the line before': '/* a\nb # c */ ' };
  for (const [index, line] of lines.entries()) {
    const before = index > 2 && index < 6 ? 'synth s {\n' : index > 7 ? 'helper f(Int n) -> Notes {\n' : '';
    const words = (text) => tokenize(text).filter(([, , , kind]) => kind !== 'comment.block').map(([, , length, kind]) => `${length} ${kind}`);
    for (const [where, comment] of Object.entries(comments)) assert.deepEqual(words(before + comment + line), words(before + line), `${line}, a comment ${where}`);
  }
});

test('a long line of plugin state is coloured without a copy of it', () => {
  const lines = [`blob "sha256:${'a'.repeat(64)}" {`, '  ' + 'A'.repeat(4_000_000)], state = startState();
  tokenizeLine(lines[0], state);
  tokenizeLine(lines[1].slice(0, 100), state);
  const before = process.memoryUsage().heapUsed;
  assert.deepEqual(tokenizeLine(lines[1], state), [[2, 4_000_000, 'text']]);
  assert.ok(process.memoryUsage().heapUsed - before < 4e6, 'the line is not copied (a blanked copy is over 100 MB)');
});

test('VS Code starts the language server with only the arguments "ample lsp" takes', async () => {
  // the semantic colours come from the server; vscode-languageclient adds --stdio when a transport is named, and the server refused to start
  const started = [];
  const stubs = {
    vscode: {
      // a full path, so the test does not need an installed ample
      workspace: { getConfiguration: () => ({ get: (name, value) => (name === 'server.command' ? process.execPath : value) }) },
      commands: { registerCommand: () => ({}) },
      window: {},
    },
    'vscode-languageclient/node': {
      LanguageClient: class { constructor(id, name, server) { started.push(server); } start() { return Promise.resolve(); } },
      TransportKind: { stdio: 0 },
    },
  };
  const load = Module._load;
  Module._load = function (request, ...rest) { return stubs[request] ?? load.call(this, request, ...rest); };
  try {
    await Module.createRequire(import.meta.url)('../editors/vscode/extension.js').activate({ subscriptions: [] });
  } finally {
    Module._load = load;
  }
  assert.deepEqual(started, [{ command: process.execPath, args: ['lsp'], options: { cwd: os.homedir() } }]);
});

test('a word keeps its colour in VS Code when the language server answers', () => {
  // the scope VS Code looks up for a semantic token type (its own tokenClassificationRegistry); a theme colours by the start of a scope
  const looked = {
    comment: 'comment', string: 'string', number: 'constant.numeric', keyword: 'keyword.control', operator: 'keyword.operator', type: 'entity.name.type',
    function: 'entity.name.function', variable: 'variable.other.readwrite', property: 'variable.other.property', enumMember: 'variable.other.enummember',
    decorator: 'entity.name.function',
  };
  for (const kind of table.kinds.filter((k) => k.lsp)) assert.ok(`${kind.textmate}.`.startsWith(`${looked[kind.lsp]}.`), `${kind.id}: ${kind.textmate} and ${kind.lsp}`);
});
