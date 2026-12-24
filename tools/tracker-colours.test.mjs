// The colours of a module text: the lines of the web editor (web/codemirror/tracker-lines.mjs) against what the tracker itself says of every word,
// and the nested mode of the editor inside source { } of a song.
// node --test tools/tracker-colours.test.mjs   (the test of the mode needs node_modules, like build-codemirror)
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { isTrackerFirstLine, takeTrackerLine, trackerLine, trackerLineState, trackerState } from '../web/codemirror/tracker-lines.mjs';
import { TrackerTokenKind } from '../web/lib/tracker/text/options.mjs';
import { textTokensOf } from '../web/lib/tracker/text/text-tokens.mjs';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const fixtures = path.join(root, 'spec-tests/tracker-block/fixtures');
const names = ['tiny', 'turns', 'subs', 'two', 'nna', 'plug', 'ext', 'jump', 'odd', 'rings', 'same', 'seven'];
const kindName = (kind) => Object.entries(TrackerTokenKind).find(([, value]) => value === kind)[0].toLowerCase();

/** Every coloured word of a text as "line:column text kind". */
function ofLines(text, margin = 0) {
  const state = trackerLineState(), found = [];
  text.split('\n').forEach((line, row) => {
    for (const w of trackerLine(line, state, margin)) found.push(`${row + 1}:${w.from - margin} ${line.slice(w.from, w.to).trimEnd()} ${w.kind}`);
  });
  return found;
}

/** The same from the tracker; a word it does not know has no colour. */
function ofTracker(text) {
  const found = [];
  for (const t of textTokensOf(text)) {
    const kind = kindName(t.kind);
    if (kind === 'unknown') continue;
    const before = text.slice(0, t.start), row = before.split('\n').length, start = before.lastIndexOf('\n') + 1;
    found.push(`${row}:${t.start - start} ${text.slice(t.start, t.start + t.length).trimEnd()} ${kind}`);
  }
  return found;
}

for (const name of names) {
  test(`H-08 ${name}: every word has the colour the tracker gives it`, () => {
    const text = fs.readFileSync(path.join(fixtures, `${name}.ampletracker`), 'utf8').replaceAll('\r\n', '\n');
    assert.deepEqual(ofLines(text), ofTracker(text));
    // the same text four columns to the right, as it stands in a song
    const moved = text.split('\n').map((line) => (line ? `    ${line}` : line)).join('\n');
    assert.deepEqual(ofLines(moved, 4), ofTracker(text));
  });
}

test('H-08 a row: the channel, the note, the instrument, the volume and the effect; a hash is a comment or an effect', () => {
  const state = trackerLineState();
  trackerLine('pattern 0 "A" rows 4 {', state);
  const kinds = (line) => trackerLine(line, state).map((w) => `${line.slice(w.from, w.to)}=${w.kind}`);
  assert.deepEqual(kinds('  0  1 C-5 01 v64 A06 | 2 ... .. .. #1F # end'), [
    '0=number', '1=number', 'C-5=note', '01=instrument', 'v64=volume', 'A06=effect', '|=punctuation',
    '2=number', '...=note', '..=instrument', '..=volume', '#1F=effect', '# end=comment',
  ]);
  assert.deepEqual(kinds('  1  1 C-5 01 # quiet'), ['1=number', '1=number', 'C-5=note', '01=instrument', '# quiet=comment']);
  assert.deepEqual(kinds('}'), ['}=punctuation']);
  assert.equal(state.depth, 0);
});

test('H-08 a pattern that was never closed ends at the next statement at the margin', () => {
  const state = trackerLineState();
  trackerLine('    pattern 0 rows 4 {', state, 4);
  assert.equal(state.depth, 1);
  const line = '    sequence 1 "Main" { 0 }';
  assert.equal(trackerLine(line, state, 4)[0].kind, 'keyword');
  assert.equal(state.depth, 0);
});

test('H-08 what opens and closes the text of a module', () => {
  const taken = (lines) => { const state = trackerState(); return lines.map((line) => takeTrackerLine(line, state) !== null); };
  const block = ['composition "x" { ample 4 }', 'tracker t {'];
  assert.deepEqual(taken([...block, '  source {', '    message {', '    }', '', '  }', '  gain -3 dB', '}', '  source {']),
    [false, false, false, true, true, true, false, false, false, false], 'only the lines between source { and its own brace');
  assert.deepEqual(taken([...block, '  source {', '    tracker 1', '}', '    tracker 1']), [false, false, false, true, false, false], 'a brace further left ends it too');
  assert.deepEqual(taken([...block, '  source "a.ampletracker"', '    tracker 1']), [false, false, false, false]);
  assert.deepEqual(taken(['# a module', 'tracker 1', 'format it']), [false, true, true], 'a whole file');
  assert.ok(isTrackerFirstLine('tracker 1'));
  assert.ok(!isTrackerFirstLine('tracker t at 1 for 4 {'));
});

let esbuild = null;
try { esbuild = await import('esbuild'); } catch { /* not installed */ }

test('H-08 the editor colours source { } as a module and the rest as a song', { skip: !esbuild && 'esbuild is not installed' }, async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-tc-')), out = path.join(dir, 'bundle.mjs');
  try {
    await esbuild.build({
      absWorkingDir: root, entryPoints: ['web/codemirror/ample-language.js'], bundle: true, format: 'esm', platform: 'node', outfile: out,
      logLevel: 'silent', footer: { js: 'export { ampleMode as __ampleMode };' },
    });
    const { __ampleMode: mode } = await import(pathToFileURL(out).href);
    const { highlightTree, tagHighlighter, tags } = await import('@lezer/highlight');
    const classes = tagHighlighter([
      { tag: tags.keyword, class: 'keyword' }, { tag: tags.typeName, class: 'type' }, { tag: tags.propertyName, class: 'property' },
      { tag: tags.labelName, class: 'label' }, { tag: tags.variableName, class: 'name' },
    ]);
    const colours = (text) => {
      const found = [];
      highlightTree(mode.parser.parse(text), classes, (from, to, cls) => found.push([text.slice(from, to), cls]));
      return found;
    };
    const of = (list, word) => list.filter(([w]) => w === word).map(([, c]) => c);
    const module = ['tracker 1', 'format it', 'pattern 0 rows 4 {', '  0  1 C-5 01 v64', '}', 'sequence 1 { 0 }'];
    const song = ['composition "x" { ample 4  tempo 125 }', 'tracker t at 1 for 4 {', '  source {', ...module.map((l) => `    ${l}`), '  }', '  gain -3 dB', '}',
      'pattern p {', '}'].join('\n');
    const inSong = colours(song);
    assert.deepEqual(of(inSong, 'C-5'), ['type']);
    assert.deepEqual(of(inSong, 'v64'), ['label']);
    assert.deepEqual(of(inSong, 'format'), ['keyword']);
    assert.deepEqual(of(inSong, 'gain'), ['property'], 'behind the module the song goes on');
    assert.deepEqual(of(inSong, 'pattern'), ['keyword', 'type'], 'the word is a statement of the module, and a block of the song');
    const file = colours(module.join('\n'));
    assert.deepEqual(of(file, 'sequence'), ['keyword']);
    assert.deepEqual(of(file, 'C-5'), ['type']);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});
