// Places of a song in seconds, quarter notes and bars (T-24) against the shared cases (spec-tests/song-clock/places.json, also read by SongPlacesTests.cs).
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { ClipBars } from '../clip-bars.mjs';
import { SongPlaces } from '../song-places.mjs';
import { readSongTimeline } from '../song-timeline.mjs';

const { songs } = JSON.parse(readFileSync(new URL('../../../spec-tests/song-clock/places.json', import.meta.url), 'utf8'));
const projectOf = (settings) => {
  const read = readSongTimeline(`composition "x" { ample 4  ${settings}  master-seed 1 }`);
  assert.deepEqual(read.problems, []);
  return { ...read.project, timeline: read.entries };
};
const near = (a, b, what) => assert.ok(Math.abs(a - b) < 1e-6, `${what}: ${a} is not ${b}`);

for (const song of songs) {
  test(`places: ${song.settings}`, () => {
    const project = projectOf(song.settings), places = new SongPlaces(project);
    for (const [bars, seconds, quarters] of song.places) {
      near(places.secondsAt(bars), seconds, `seconds at ${bars}`);
      near(places.barsAt(seconds), bars, `bars at ${seconds} s`);
      near(places.quartersAt(bars), quarters, `quarter notes at ${bars}`);
      near(places.barsOfQuarters(quarters), bars, `bars of ${quarters} quarter notes`);
    }
    for (const [bars, tempo] of song.tempos) near(places.tempoAt(bars), tempo, `tempo at ${bars}`);
    for (const [bar, top, bottom] of song.meters) assert.deepEqual(places.meterAt(bar), [top, bottom]);
    for (const [origin, starts] of song.clips) {
      const bars = ClipBars.of(project, origin);
      assert.deepEqual(starts.map((_, i) => bars.start(i + 1)), starts.map((q) => q * 1_000_000));
      starts.forEach((q, i) => {
        assert.deepEqual(bars.place(q * 1_000_000 + 250_000), { bar: i + 1, into: 250_000 });
        if (i > 0) assert.equal(bars.count(q * 1_000_000), i);
      });
    }
  });
}

test('a song without a composition line is 4/4 at 120', () => {
  const places = new SongPlaces(null);
  assert.equal(places.changes, false);
  assert.equal(places.secondsAt(3), 4);
  assert.equal(places.quartersAt(2), 4);
});
