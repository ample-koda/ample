// The clock of a song in the browser against the shared cases (spec-tests/song-clock/cases.json, also read by tests/Ample.Language.Tests/SongClockTests.cs):
// T-01 to T-08 of the tracker plan, and the readings of the text.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { SongClock } from '../song-clock.mjs';
import { entryText, readSongTimeline } from '../song-timeline.mjs';
import { barBeats, setBarBeats, setBarBeatsFromText } from '../meter.mjs';

const cases = JSON.parse(readFileSync(new URL('../../../spec-tests/song-clock/cases.json', import.meta.url), 'utf8'));
const song = (settings) => `composition "x" { ample 4  ${settings}  master-seed 1 }`;

for (const c of cases.clocks) {
  test(`clock: ${c.name}`, () => {
    const clock = SongClock.ofText(c.song, c.rate);
    assert.equal(clock.isConstant, false);
    assert.deepEqual(c.bars.map(([bar]) => [bar, clock.barStart(bar)]), c.bars);
    assert.deepEqual(c.places.map(([bar, micro]) => [bar, micro, clock.frameOf(bar, micro)]), c.places);
  });
}

for (const c of cases.readings) {
  test(`reading: ${c.name}`, () => {
    const read = readSongTimeline(c.song);
    assert.deepEqual(read.entries.map(entryText), c.entries);
    assert.deepEqual(read.problems.map((p) => p.code), c.codes);
  });
}

test('a song without later entries keeps the formula of before', () => {
  for (const [settings, bar] of [['tempo 125', 84672], ['tempo 133.7', 79162], ['tempo 120  meter 7/8', 77175]]) {
    const clock = SongClock.ofText(song(settings), 44100);
    assert.equal(clock.isConstant, true);
    assert.equal(clock.identity, '');
    assert.equal(clock.barFrames(1), bar);
    assert.equal(clock.barStart(1000), 999 * bar);
    assert.deepEqual(clock.placeOf(2 * bar), { bar: 3, microbeats: 0 });
    assert.equal(clock.from(9), clock);
  }
});

test('a clock from a later bar is the same clock moved, and its quarter notes run on', () => {
  const all = SongClock.ofText(song('tempo 120  tempo 140 at 9  meter 7/8 at 9  tempo 90 at 12 over 2'), 48000), part = all.from(8);
  for (let bar = 1; bar < 9; bar++) {
    assert.equal(part.barStart(bar), all.barStart(bar + 7) - all.barStart(8));
    assert.deepEqual(part.meterAt(bar), all.meterAt(bar + 7));
    assert.ok(Math.abs(part.barsAt(part.frameAt(bar + 0.25)) - bar - 0.25) < 1e-9);
  }
  let before = -1;
  for (let frame = 0; frame < all.barStart(16); frame += 997) {
    const now = all.quartersAt(frame);
    assert.ok(now > before);
    before = now;
  }
  assert.ok(Math.abs(all.quartersAt(all.barStart(9)) - 32) < 1e-3);
});

test('the columns of an entry are those of the text, and the meter of bar 1 is not a later one', () => {
  const text = '# a song\ncomposition "x" { ample 4  meter 7/8 at 9  tempo 120  tempo 140 at 17  meter 3/4  master-seed 1 }';
  const read = readSongTimeline(text), row = text.split('\n')[1];
  assert.equal(read.line, 1);
  for (const e of read.entries) assert.equal(`${e.kind} ${row.slice(e.column, e.column + e.length)}`, entryText(e));
  const kept = barBeats();
  try {
    assert.equal(setBarBeatsFromText(text), 3);
  } finally {
    setBarBeats(kept);
  }
});
