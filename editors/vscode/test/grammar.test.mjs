// Tokenises sample lines with the generated grammar (vscode-textmate + the Oniguruma regex engine of VS Code)
// and checks the scope of each token class; tools/highlighting.test.mjs compares it with the lexer of the other editors on every song. Needs "npm install" in ample/.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const require = createRequire(path.join(here, '..', '..', '..', 'package.json'));
let textmate; let oniguruma;
try { textmate = require('vscode-textmate'); oniguruma = require('vscode-oniguruma'); } catch { /* not installed */ }

const grammarPath = path.join(here, '..', 'syntaxes', 'amplet.tmLanguage.json');
const trackerPath = path.join(here, '..', 'syntaxes', 'ampletracker.tmLanguage.json');

async function tokenize(lines, scope = 'source.amplet') {
  const wasm = fs.readFileSync(require.resolve('vscode-oniguruma/release/onig.wasm')).buffer;
  await oniguruma.loadWASM(wasm);
  const registry = new textmate.Registry({
    onigLib: Promise.resolve({ createOnigScanner: (s) => new oniguruma.OnigScanner(s), createOnigString: (s) => new oniguruma.OnigString(s) }),
    loadGrammar: async (name) => {
      const file = name === 'source.ampletracker' ? trackerPath : grammarPath;
      return textmate.parseRawGrammar(fs.readFileSync(file, 'utf8'), file);
    },
  });
  const grammar = await registry.loadGrammar(scope);
  let stack = textmate.INITIAL;
  return lines.map((line) => {
    const r = grammar.tokenizeLine(line, stack);
    stack = r.ruleStack;
    return r.tokens.map((t) => ({ text: line.slice(t.startIndex, t.endIndex), scopes: t.scopes }));
  });
}

const has = (tokens, text, scope) => tokens.some((t) => t.text === text && t.scopes.some((s) => s.startsWith(scope)));

test('a song is tokenised into the scopes of each token class', { skip: !textmate && 'vscode-textmate is not installed' }, async () => {
  const lines = [
    '# a comment',
    'composition "demo" { ample 1  tempo 92  master-seed 424242 }',
    'drums beats stable@1.2 at 1 for 16 as "beat A" {',
    '  kit kit/tape',
    '  from chords.notes -> trigger',
    '}',
    'layout beats 120 -40',
    'view {',
    '  section "Drop" at 33 for 32',
    '}',
  ];
  const t = await tokenize(lines);
  assert.ok(has(t[0], '# a comment', 'comment.line'));
  assert.ok(has(t[1], 'composition', 'keyword.control.word'));
  assert.ok(has(t[1], 'tempo', 'keyword.control.word'));
  assert.ok(has(t[1], '"demo"', 'string.quoted'));
  assert.ok(has(t[1], '92', 'constant.numeric'));
  assert.ok(has(t[2], 'drums', 'entity.name.type.block'));
  assert.ok(has(t[2], 'beats', 'variable.other.readwrite'));
  assert.ok(has(t[2], 'stable@1.2', 'variable.other.enummember.version'));
  assert.ok(has(t[2], 'at', 'keyword.control.word'));
  assert.ok(has(t[2], '"beat A"', 'string.quoted'));
  assert.ok(has(t[3], 'kit', 'variable.other.property.parameter'));
  assert.ok(has(t[4], 'from', 'keyword.control.word'));
  assert.ok(has(t[4], 'chords', 'variable.other.readwrite'));
  assert.ok(has(t[4], 'notes', 'variable.other.property'));
  assert.ok(has(t[4], '->', 'keyword.operator'));
  assert.ok(has(t[4], 'trigger', 'variable.other.property.port'));
  assert.ok(has(t[5], '}', 'punctuation.separator'));
  assert.ok(has(t[6], 'layout', 'keyword.control.word'));
  assert.ok(has(t[7], 'view', 'keyword.control.word'));
  assert.ok(has(t[8], 'section', 'keyword.control.word'));
  assert.ok(has(t[8], '"Drop"', 'string.quoted'));
  assert.ok(has(t[8], '33', 'constant.numeric'));
  assert.ok(has(t[6], '-40', 'constant.numeric'));
});

test('text outside a block is not mistaken for a parameter', { skip: !textmate && 'vscode-textmate is not installed' }, async () => {
  const t = await tokenize(['  kit kit/tape']);
  assert.ok(!has(t[0], 'kit', 'variable.other.property.parameter'));
});

test('every block type of the spec is recognised at the start of a line', { skip: !textmate && 'vscode-textmate is not installed' }, async () => {
  const spec = path.join(here, '..', '..', '..', 'spec', 'templates');
  // a template the tree does not ship ('!' line of release-paths.txt) is left out of the grammar on purpose (tools/gen-highlighting.mjs), so it is left out here
  const paths = path.join(here, '..', '..', '..', 'release-paths.txt');
  const lines = fs.existsSync(paths) ? fs.readFileSync(paths, 'utf8').split(/\r?\n/).map((l) => l.trim()) : [];
  const notShipped = new Set(lines.filter((l) => l.startsWith('!spec/templates/')).map((l) => l.slice('!spec/templates/'.length)));
  for (const f of fs.readdirSync(spec).filter((x) => x.endsWith('.json') && !notShipped.has(x))) {
    const id = JSON.parse(fs.readFileSync(path.join(spec, f), 'utf8')).id;
    const t = await tokenize([`${id} name stable@1.0 {`, '}']);
    assert.ok(has(t[0], id, 'entity.name.type.block'), id);
  }
});

// a sample file of a module, with the scope of every word that has one
const MODULE = [
  ['tracker 1', 'tracker keyword.control.statement', '1 constant.numeric'],
  ['title "Tiny"  # a song', 'title keyword.control.statement', '"Tiny" string.quoted.double', '# a song comment.line'],
  ['speed 6  tempo-mode modern', 'speed keyword.control.statement', '6 constant.numeric', 'tempo-mode entity.other.attribute-name.option', 'modern entity.other.attribute-name.option'],
  ['channel 1 "Lead" color #FF8000', 'channel keyword.control.statement', '"Lead" string.quoted.double', 'color entity.other.attribute-name.option', '#FF8000 constant.numeric.color'],
  ['instrument 1 "Lead" {', 'instrument keyword.control.statement', '{ punctuation.definition.block.begin'],
  ['  map C-0..B-9 = 1', 'map entity.other.attribute-name.option'],
  ['}', '} punctuation.definition.block.end'],
  ['pattern 0 "A" rows 16 {', 'pattern keyword.control.statement', '"A" string.quoted.double', 'rows entity.other.attribute-name.option', '{ punctuation.definition.block.begin'],
  ['   0  1 C-5 01 v64 A06 | 2 === # end', '0 constant.numeric.row', '1 constant.numeric.channel', 'C-5 entity.name.type.note', '01 variable.other.instrument',
    'v64 constant.language.volume', 'A06 entity.name.function.effect', '| punctuation.separator.cell', '2 constant.numeric.channel', '=== entity.name.type.note', '# end comment.line'],
  ['   1  2 ... .. .. #1F', '... entity.name.type.note', '.. variable.other.instrument', '#1F entity.name.function.effect'],
  ['}', '} punctuation.definition.block.end'],
  ['message {'],
  ['  | a { brace', '  | a { brace string.unquoted.line'],
  ['}', '} punctuation.definition.block.end'],
  ['sequence 1 "Main" { 0 }', 'sequence keyword.control.statement', '0 constant.numeric', '} punctuation.definition.block.end'],
];

/** Every word of the sample must have its scope; a word is written with its scope behind the last space. */
function checkModule(tokens, from) {
  MODULE.forEach(([line, ...words], i) => {
    for (const entry of words) {
      const space = entry.lastIndexOf(' '), word = entry.slice(0, space), scope = entry.slice(space + 1);
      const found = tokens[from + i].filter((t) => t.text.trim() === word.trim());
      assert.ok(found.some((t) => t.scopes.some((s) => s.startsWith(scope))), `${word} of "${line}" has ${JSON.stringify(found.map((t) => t.scopes))}, not ${scope}`);
    }
  });
}

test('H-07 a module file is tokenised into the scopes of each word', { skip: !textmate && 'vscode-textmate is not installed' }, async () => {
  checkModule(await tokenize(MODULE.map(([line]) => line), 'source.ampletracker'), 0);
});

test('H-07 the source { } of a song has the same scopes, and the song goes on behind it', { skip: !textmate && 'vscode-textmate is not installed' }, async () => {
  const t = await tokenize(['tracker t at 1 for 4 {', '  source {', ...MODULE.map(([line]) => (line ? `    ${line}` : line)), '  }', '  gain -3 dB', '}', 'layout t 1 2']);
  assert.ok(has(t[0], 'tracker', 'entity.name.type.block'));
  assert.ok(has(t[1], 'source', 'variable.other.property.parameter'));
  checkModule(t, 2);
  assert.ok(t[2].every((x) => x.scopes.includes('meta.embedded.block.ampletracker')));
  const after = 2 + MODULE.length;
  assert.ok(has(t[after + 1], 'gain', 'variable.other.property.parameter'));
  assert.ok(!t[after + 1].some((x) => x.scopes.includes('meta.embedded.block.ampletracker')));
  assert.ok(has(t[after + 3], 'layout', 'keyword.control.word'));
});

test('the committed grammar and snippets are valid JSON with the expected top-level shape', () => {
  const g = JSON.parse(fs.readFileSync(grammarPath, 'utf8'));
  assert.equal(g.scopeName, 'source.amplet');
  assert.equal(JSON.parse(fs.readFileSync(trackerPath, 'utf8')).scopeName, 'source.ampletracker');
  const snippets = JSON.parse(fs.readFileSync(path.join(here, '..', 'snippets', 'amplet.code-snippets'), 'utf8'));
  assert.ok(Object.keys(snippets).length >= 10);
  for (const s of Object.values(snippets)) assert.ok(Array.isArray(s.body) && s.prefix.length === 1);
});

test('songs and components are both coloured with the grammar', () => {
  const { languages, grammars } = JSON.parse(fs.readFileSync(path.join(here, '..', 'package.json'), 'utf8')).contributes;
  for (const extension of ['.amplet', '.amplec']) {
    const language = languages.find((l) => l.extensions.includes(extension));
    assert.ok(language, extension);
    assert.equal(grammars.find((g) => g.language === language.id)?.path, './syntaxes/amplet.tmLanguage.json');
  }
});
