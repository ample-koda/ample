import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { withoutTrailingComment } from '../curve-calls.mjs';
import { withoutComment } from '../drum-pattern-block.mjs';
import { withoutTrailing } from '../tracker-host/routing.mjs';
import { blankBlocks, DECLARATION, inNoteLanguage } from '../doc-comments.mjs';
import { splitStatements, unquoteValue } from '../statements.mjs';
import { readSection } from '../sections.mjs';
import { oldQuotes, withQuoteRule } from '../quotes.mjs';
import { buildHelperTable, helperSourcesOf } from '../note-lang.mjs';
import { readdirSync } from 'node:fs';

// The one rule for an escape in a text; tests/Ample.Language.Tests/QuotesTests.cs reads the same table.
const table = JSON.parse(readFileSync(new URL('../../../spec-tests/quotes/cases.json', import.meta.url), 'utf8'));

for (const reader of [withoutTrailingComment, withoutComment, withoutTrailing]) {
  test(`${reader.name} takes the comment off after a text with an escape`, () => {
    withQuoteRule(4, () => { for (const c of table.comments) assert.equal(reader(c.text), c.code, c.id); });   // pieces of a song, read as ample 4
  });
  test(`${reader.name} reads a line as before ample 4 when nobody says a version, and by the rule when told ample 4`, () => {
    for (const c of table.lines) {
      assert.equal(reader(c.text), c.old, c.id);
      assert.equal(withQuoteRule(3, () => reader(c.text)), c.old, c.id);
      assert.equal(withQuoteRule(4, () => reader(c.text)), c.new, c.id);
    }
  });
}

test('blankBlocks finds the block comment after a text with an escape, and leaves the sign in the text', () => {
  for (const c of table.blocks) assert.equal(blankBlocks(c.text, 4).text, c.blanked, c.id);
});

test('a line of a block splits into its statements by the same rule', () => {
  for (const c of table.statements) assert.deepEqual(splitStatements(c.line, c.version).map((s) => [s.text, s.column]), c.statements, c.id);
});

test('a written value gives its text: the escapes are turned back, and a text that is not closed stays as written', () => {
  for (const c of table.values) assert.equal(unquoteValue(c.written), c.value, c.written);
});

test('each line is read by one rule: the note language ends a text at the next quote, every other line asks the rule', () => {
  for (const c of table.languages) {
    assert.deepEqual(inNoteLanguage(c.text).map((n, i) => (n ? i + 1 : 0)).filter(Boolean), c.note, c.id);
    assert.equal(blankBlocks(c.text).text, c.blanked, c.id);
  }
});

// A reader of a whole song reads it once. A look at the last character of a text that grows by += read the whole text again each time: 1 second
// for a song of 4,000 lines, and about 16 seconds for this text (it takes 0.03 seconds now).
test('the reader of a whole song grows with the length of the song, not with its square', () => {
  const text = '/* c */\nsynth lead {\n  gain 2  # n\n  text "a \\" b"\n}\nlet a = b |> named("x")\n'.repeat(6000);
  const from = process.cpuUsage();
  blankBlocks(text);
  const used = process.cpuUsage(from), took = (used.user + used.system) / 1000;   // CPU time: a busy machine does not count
  assert.ok(took < 2500, `a text of ${text.length} characters took ${Math.round(took)} ms of CPU`);
});

// Where a declaration starts is one pattern (Parser.HelperStart): the reader of the lines and the collector of the helpers ask the same one.
test('the collector of the declarations sees every declaration that the reader of the lines sees', () => {
  for (const c of table.languages) {
    const text = blankBlocks(c.text).text.split('\n');
    const note = inNoteLanguage(c.text);   // a line inside a block is no declaration, whatever its first word
    const starts = text.map((line, i) => (note[i] && DECLARATION.test(line) ? i : -1)).filter((i) => i >= 0);
    assert.deepEqual(helperSourcesOf(c.text).map((s) => s.line), starts, c.id);
  }
  assert.deepEqual(helperSourcesOf('type naïf = "a"\n').map((s) => s.line), [0]);
});

test('the pattern for the start of a declaration is written once in web/lib', () => {
  const folder = new URL('../', import.meta.url);
  const holders = readdirSync(folder).filter((f) => f.endsWith('.mjs') && /dynamic\\+s\+helper\|helper/.test(readFileSync(new URL(f, folder), 'utf8')));
  assert.deepEqual(holders, ['doc-comments.mjs']);
});

test('a helper that cannot be read is known by its whole name, with the letters outside ASCII (as NoteLang.cs reads it)', () => {
  const table = buildHelperTable([{ text: 'helper naïf2(x) = (', line: 0 }], () => ({ ast: null, errors: [] }));
  assert.equal(table.isBroken('naïf2'), true);
  assert.equal(table.isBroken('na'), false);
});

test('a song before ample 4 keeps the reading of its block comments', () => {
  const song = (version, rest) => (version === 1 ? 'composition "g" { tempo 100  master-seed 1 }\n' : `composition "g" { ample ${version}  tempo 100  master-seed 1 }\n`) + rest;
  // a whole song without a composition line is ample 1, as the parser reads it (AmpleVersions.Unstated)
  for (const c of table.versions) assert.equal(blankBlocks(c.text).text, c.old, `${c.id} (no composition line)`);
  for (const version of [1, 2, 3, 4]) {
    for (const c of table.versions) {
      const expected = song(version, version < 4 ? c.old : c.new);
      assert.equal(blankBlocks(song(version, c.text)).text, expected, `${c.id} (ample ${version}, by the song)`);
      assert.equal(blankBlocks(song(4, c.text), version).text, song(4, version < 4 ? c.old : c.new), `${c.id} (ample ${version}, as told)`);
    }
  }
});

test('a section value with an escaped quote and a brace is one text from ample 4, and as it was read before', () => {
  for (const [version, whole] of [[3, false], [4, true]]) {
    const lines = [`composition "g" { ample ${version}  tempo 100  master-seed 1 }`, 'synth lead at 1 for 2 {', '  osc 1 { sample "q\\" }" }', '  gain 2', '}'];
    const sample = readSection(lines, 2, 2).section?.params.find((o) => o.name === 'sample')?.value;
    assert.equal(sample === '"q\\" }"', whole, `ample ${version}: ${sample}`);
  }
});

test('the kept answer of a song is asked again when its composition line is edited in place, wherever that line stands', () => {
  const song = ['# a song', 'composition "g" { ample 3 }', 'speech v { text "a \\" /* b */" }'];
  assert.equal(oldQuotes(song), true);
  song[1] = 'composition "g" { ample 4 }';   // same number of lines, same first line
  assert.equal(oldQuotes(song), false);
});

test('a component file is read by its own ample line', () => {
  const file = (version) => [`ample ${version}`, String.raw`  property label: String = "a \" /* b */"`];
  assert.equal(oldQuotes(file(3)), true);
  assert.equal(oldQuotes(file(4)), false);
  assert.equal(oldQuotes(file(4).join('\n')), false);
});
