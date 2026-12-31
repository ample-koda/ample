import test from 'node:test';
import assert from 'node:assert/strict';
import { cutOffAlreadySeen, cutOffSentence, cutOffToSay } from '../history-cutoff.mjs';

test('a change that was cut off is said with its branches and its day', () => {
  const cut = { seq: 7, kind: 'merge', from: 'idea', to: 'garage' };
  assert.equal(cutOffSentence(cut, '2 October'), 'The merge of idea into garage on 2 October was cut off. No checkpoint was made. The folder may hold a part of it.');
  assert.equal(cutOffSentence({ seq: 8, kind: 'promote', from: '', to: '' }), 'A promote was cut off. No checkpoint was made. The folder may hold a part of it.');
});

test('a change that was cut off is said once in a window', () => {
  const said = new Set();
  assert.deepEqual(cutOffToSay([{ seq: 7 }, { seq: 9 }], said).map((c) => c.seq), [7, 9]);
  assert.deepEqual(cutOffToSay([{ seq: 7 }, { seq: 9 }, { seq: 11 }], said).map((c) => c.seq), [11]);
  assert.deepEqual(cutOffToSay(undefined, said), []);
});

test('"there is no such interrupted command" means another window dealt with it', () => {
  assert.equal(cutOffAlreadySeen({ code: 'AMP5231' }), true);
  assert.equal(cutOffAlreadySeen({ code: 'AMP5230' }), false);
  assert.equal(cutOffAlreadySeen(new Error('offline')), false);
});
