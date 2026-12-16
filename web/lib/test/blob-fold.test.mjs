import test from 'node:test';
import assert from 'node:assert/strict';
import { blobFolds, blobFoldText } from '../blob-fold.mjs';

const ID = 'a'.repeat(64);
const song = `song {\n  tempo 100\n}\n\nblob "sha256:${ID}" {\n${'A'.repeat(100)}\n${'B'.repeat(40)}\n}\n`;

test('the content lines of a blob are found, and nothing else', () => {
  const [fold] = blobFolds(song);
  assert.equal(song.slice(fold.from, fold.to), `${'A'.repeat(100)}\n${'B'.repeat(40)}`);
  assert.equal(fold.bytes, 105);
  assert.equal(fold.line, 4);
  assert.equal(fold.id, ID);
});

test('an empty, unclosed or badly named blob hides nothing', () => {
  assert.deepEqual(blobFolds(`blob "sha256:${ID}" {\n}\n`), []);
  assert.deepEqual(blobFolds(`blob "sha256:${ID}" {\nAAAA\n`), []);
  assert.deepEqual(blobFolds('blob "sha256:xyz" {\nAAAA\n}\n'), []);
  assert.deepEqual(blobFolds('song {\n  tempo 100\n}\n'), []);
});

test('two blobs and Windows line ends', () => {
  const text = `blob "sha256:${ID}" {\r\nAAAA\r\n}\r\nblob "sha256:${'b'.repeat(64)}" {\r\nBBBBBBBB\r\n}\r\n`;
  const folds = blobFolds(text);
  assert.equal(folds.length, 2);
  assert.equal(text.slice(folds[0].from, folds[0].to), 'AAAA');
  assert.equal(text.slice(folds[1].from, folds[1].to), 'BBBBBBBB');
});

test('the closed fold says the size', () => {
  assert.equal(blobFoldText(105), 'metadata blob: content hidden, 105 bytes');
  assert.equal(blobFoldText(2048), 'metadata blob: content hidden, 2.0 KB');
});
