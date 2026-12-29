// The answers for a folder outside the project (security finding SA-05), and for a link in the place of the project's own folder (finding 185).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// the module draws with the page: only its two plain functions are read here
const source = readFileSync(new URL('../../app/storage-folders.js', import.meta.url), 'utf8').replace(/^import .*$/gm, '');
const { folderAnswers, folderState } = await import(`data:text/javascript,${encodeURIComponent(source)}`);

const folder = (more = {}) => ({ for: ['takes'], refused: null, network: false, exists: true, ...more });

test('a folder that the storage options name can be replaced', () => {
  assert.deepEqual(folderAnswers(folder()).map((a) => a.use), ['project', 'replace', 'accept']);
});

test('a link of the project itself is used or not: there is nothing to replace', () => {
  const answers = folderAnswers(folder({ for: ['own'] }));
  assert.deepEqual(answers.map((a) => a.use), ['project', 'accept']);
  assert.match(answers[0].note, /does not open the project/);
  assert.equal(folderAnswers(folder({ for: ['own'], refused: 'is a system folder' }))[1].disabled, true);
  assert.equal(folderState(folder({ for: ['own'], network: true })).kind, 'bad');
});

test('a card shows every answer once, also when there are two', () => {
  assert.match(source, /\[rows\[0\], rows\[1\], target, error, \.\.\.rows\.slice\(2\)\]/);
});
