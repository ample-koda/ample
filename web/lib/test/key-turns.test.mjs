import assert from 'node:assert/strict';
import { test } from 'node:test';
import { keyTurns } from '../key-turns.mjs';

const later = () => new Promise((done) => setTimeout(done, 5));

test('a key that comes while an edit is on its way is pressed after the drawing, and an edit of its own holds the next one', async () => {
  const seen = [];
  const turns = keyTurns({
    draw: () => seen.push('drawn'),
    press: (key) => { seen.push(key); if (key === 'edits') turns.run(later().then(() => seen.push('second edit'))); },
    failed: (error) => { throw error; },
  });
  assert.equal(turns.hold('free'), false);
  const first = turns.run(later().then(() => seen.push('first edit')));
  assert.equal(turns.hold('edits'), true);
  assert.equal(turns.hold('copy'), true);
  await first;
  await later();
  await later();
  assert.deepEqual(seen, ['first edit', 'drawn', 'edits', 'second edit', 'drawn', 'copy']);
});

test('Escape forgets the held keys, and an edit that throws does not hold the keys for ever', async () => {
  const failed = [], seen = [], turns = keyTurns({ draw: () => {}, press: (key) => seen.push(key), failed: (error) => failed.push(error.message) });
  const first = turns.run(later());
  turns.hold('ArrowRight');
  turns.drop();
  await first;
  await turns.run(Promise.reject(new Error('refused')));
  assert.equal(turns.hold('ArrowRight'), false);
  assert.deepEqual([failed, seen], [['refused'], []]);
});

test('the keys for what an edit takes away are thrown out, unless it was refused', async () => {
  const seen = [], turns = keyTurns({ draw: () => null, press: (key) => seen.push(key.on), failed: (error) => { throw error; } });
  const gone = turns.run(later(), 'clip a:0');
  turns.hold({ on: 'clip a:0' });
  turns.hold({ on: 'clip a:1' });
  await gone;
  const refused = turns.run(later().then(() => false), 'clip b:0');
  turns.hold({ on: 'clip b:0' });
  await refused;
  assert.deepEqual(seen, ['clip a:1', 'clip b:0']);
});
