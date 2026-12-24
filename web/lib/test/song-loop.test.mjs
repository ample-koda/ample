// The loop of the song in bars (song-loop.mjs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { loopPart, movedLoop } from '../song-loop.mjs';

test('the first turn loops the bar of the playhead, then the ends move', () => {
  assert.deepEqual(movedLoop(null, 'end', 3, 5.4), { start: 5, end: 5 });
  assert.deepEqual(movedLoop({ start: 3, end: 6 }, 'end', 2), { start: 3, end: 8 });
  assert.deepEqual(movedLoop({ start: 3, end: 6 }, 'end', -9), { start: 3, end: 3 });
  assert.deepEqual(movedLoop({ start: 3, end: 6 }, 'start', -9), { start: 1, end: 6 });
  assert.deepEqual(movedLoop({ start: 3, end: 6 }, 'start', 9), { start: 6, end: 6 });
});

test('the part of a take: bars 3 and 4 of eight bars are a quarter to a half', () => {
  assert.deepEqual(loopPart({ start: 3, end: 4 }, { barSeconds: 2, duration: 16 }), [0.25, 0.5]);
  assert.deepEqual(loopPart({ start: 3, end: 4 }, { firstBar: 3, barSeconds: 2, duration: 16 }), [0, 0.25]);
  assert.deepEqual(loopPart({ start: 8, end: 12 }, { barSeconds: 2, duration: 16 }), [0.875, 1]);
  assert.equal(loopPart({ start: 9, end: 9 }, { barSeconds: 2, duration: 16 }), null);
  assert.equal(loopPart({ start: 1, end: 1 }, { firstBar: 2, barSeconds: 2, duration: 16 }), null);
  assert.equal(loopPart({ start: 1, end: 1 }, { barSeconds: 2, duration: 0 }), null);
});
