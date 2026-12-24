// The recorded colouring of the highlighting corpus (spec-tests/highlighting) for the web editor and VS Code; HighlightCorpusTests does the C# editors.
// node --test tools/highlight-corpus.test.mjs   (needs node_modules, like build-codemirror)
import test from 'node:test';
import assert from 'node:assert/strict';
import { firstDifference, format, hash, run, songs } from './highlight-corpus.mjs';

test('the web editor and VS Code colour the songs of the corpus as recorded', async () => {
  assert.ok(songs().length >= 14);
  assert.deepEqual(await run({ write: false }), []);
});

test('the format: equal lines once with a count, a long line and a long word cut', () => {
  const text = 'a b\nc\na b\n';
  const tokens = [[0, 0, 1, 'x'], [0, 2, 1, 'y'], [1, 0, 1, 'x'], [2, 0, 1, 'x'], [2, 2, 1, 'y']];
  assert.equal(format(text, tokens), '1 x2  x:a y:b\n2  x:c\n');
  assert.equal(format(text, tokens, 1), `1 x2  x:a +1 ${hash('y:b')}\n2  x:c\n`);
  const long = 'z'.repeat(40);
  assert.equal(format(long, [[0, 0, 40, 'x']]), `1  x:${'z'.repeat(32)}~40\n`);
});

test('the hash is the one of HighlightCorpusTests', () => {
  assert.equal(hash(''), '811c9dc5');
  assert.equal(hash('foobar'), 'bf9cf968');
});

test('a difference is shown with its line', () => {
  assert.equal(firstDifference('a\nb\n', 'a\nc\n'), 'line 2:\n  now      b\n  expected c');
});
