import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { bendCurve } from '../pitch-bend.mjs';
import { BENDS_LEGACY } from '../tied-bends.mjs';

// placements restart and the one glide of a tied bend together (spec-tests/nectar/placed-bends.json, also read by PlacedBendTests.cs): the bend of the notes that the browser
// preview hears, at places in beats from bar 1 of the song.
const BEAT = 1000;   // samples in a beat
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/placed-bends.json', import.meta.url), 'utf8'));

for (const c of cases) {
  for (const [bends, places] of [['joined', c.joined], [BENDS_LEGACY, c.legacy]]) {
    test(`the bend of a placed clip, ${bends}: ${c.name}`, () => {
      const clip = { notes: c.notes, bends, ...(c.placements ? { placements: c.placements } : {}), ...(c.bend ? { bend: c.bend } : {}), parts: c.parts.map(([at, length]) => ({ at, length })) };
      const curve = bendCurve(clip, 48000, 4 * BEAT, 1, 24 * BEAT, 4);
      for (const [beat, cents] of places) assert.ok(Math.abs((curve?.[beat * BEAT] ?? 0) * 100 - cents) < 0.001, `beat ${beat}: ${(curve?.[beat * BEAT] ?? 0) * 100}, not ${cents}`);
    });
  }
}

test('the placements of a clip are read only with the word: a clip that goes on has the bend once', () => {
  const [first] = cases, parts = first.parts.map(([at, length]) => ({ at, length }));
  const again = bendCurve({ notes: first.notes, placements: 'restart', parts }, 48000, 4 * BEAT, 1, 24 * BEAT, 4);
  const once = bendCurve({ notes: first.notes, parts }, 48000, 4 * BEAT, 1, 24 * BEAT, 4);
  assert.ok(again.slice(8 * BEAT).some((v) => v !== 0));
  assert.ok(once.slice(8 * BEAT).every((v) => v === 0));
  assert.deepEqual(again.slice(0, 8 * BEAT), once.slice(0, 8 * BEAT));   // the first placement is the clip as it always played
});
