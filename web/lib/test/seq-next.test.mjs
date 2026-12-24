import test from 'node:test';
import assert from 'node:assert/strict';
import { parseSeq, rowsOf, sourceBar } from '../seq-model.mjs';

const BASE = 'sequencer 1\nchannel kick drum sample=samples/kick.wav\nchannel hat drum sample=samples/hat.wav\nchannel gtr guitar set=samples/gtr\npattern verse bars=2\n  kick x...x...x...x...|x...x...x...x...\n  hat x.x.x.x.x.x.x.x.\n  gtr D...D.u.D.u.D.u. chords Am F\nplaylist\n  clip verse track=1 at=1 for=4\n';

test('guitar channels, markers, the loop and variations are read', () => {
  const text = `${BASE}  marker Drop at=3\n  loop at=2 for=2\n`.replace('playlist\n  clip verse track=1 at=1 for=4\n', 'pattern verse-b bars=2 from=verse\n  kick -\nplaylist\n  clip verse track=1 at=1 for=4\n');
  const { seq, error } = parseSeq(text);
  assert.equal(error, undefined);
  assert.equal(seq.channels[2].type, 'guitar');
  assert.deepEqual(seq.markers, [{ name: 'Drop', at: 3 }]);
  assert.deepEqual(seq.loop, { at: 2, bars: 2 });
  assert.equal(seq.patterns[1].from, 'verse');
  assert.equal(seq.patterns[1].bars, 2);
});

test('a variation starts from its base, may silence a row and cannot come from nothing or from a variation', () => {
  const { seq } = parseSeq(`${BASE.split('playlist')[0]}pattern verse-b from=verse\n  hat xxxxxxxxxxxxxxxx\n  kick -\nplaylist\n`);
  const rows = rowsOf(seq, seq.patterns[1]);
  assert.equal(rows.hat, 'xxxxxxxxxxxxxxxx');
  assert.equal('kick' in rows, false);
  assert.match(rows.gtr, /chords Am F/);
  assert.match(parseSeq(`${BASE}pattern x from=nope\n`).error, /defined before it/);
  assert.match(parseSeq(`${BASE.split('playlist')[0]}pattern b from=verse\npattern c from=b\n`).error, /itself a variation/);
});

test('the loop maps bars: after the loop range the range repeats', () => {
  const looped = parseSeq(`${BASE}  loop at=2 for=2\n`).seq;
  assert.deepEqual([1, 2, 3, 4, 5, 6].map((b) => sourceBar(looped, b)), [1, 2, 3, 2, 3, 2]);
  assert.equal(sourceBar(parseSeq(BASE).seq, 7), 7);
});
