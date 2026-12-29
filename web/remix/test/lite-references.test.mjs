import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { namesFiles, renamed } from '../lite-references.mjs';

const { changes, cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/package-names/cases.json', import.meta.url), 'utf8')), names = new Map(changes);

for (const [text, expected] of cases) {
  test(`only what names a file changes, as in the program: ${JSON.stringify(text)}`, () => assert.equal(renamed(`x\n${text}\r\ny`, names), `x\n${expected}\r\ny`));
}

test('a text does not grow past its limit, whatever the new names are', () => {
  assert.throws(() => renamed('file pack:kit/bd.wav\n'.repeat(100), new Map([['pack:kit/bd.wav', 'x'.repeat(200)]]), 1000), /far longer/);
  assert.equal(renamed('file a.wav', new Map([['a.wav', '$&$_']]), 1000), 'file $&$_');
});

test('only the files that name files are changed', () => {
  assert.deepEqual(['a.amplet', 'b.AMPLEC', 'c.ampleseq', 'd.ampletracker', 'read.md', 'e.txt', 'f.json'].map(namesFiles), [true, true, true, true, false, false, false]);
});
