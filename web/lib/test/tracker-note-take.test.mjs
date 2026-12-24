// The notes of a tracker block in the browser, against the corpus the C# code has too (tests/Ample.Engine.Tests/TrackerNoteTakeTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { decodeNotes, encodeNotes, noteGrid, notesOf } from '../tracker-host/note-take.mjs';
import { TrackerRouting } from '../tracker-host/routing.mjs';
import { trackerPlaces } from '../tracker-host/run.mjs';
import { readTrackerSettings } from '../tracker-host/settings.mjs';
import { corpus, loadSong } from './tracker-songs.mjs';

const data = corpus('note-take.json');
const placesOf = (c) => trackerPlaces(c.parts.map(([at, length]) => ({ at, length })), c.clock.samplesPerBar, c.bars, c.restart);

test('N-01 N-02 N-12 every frame is a whole tick or the nearest one', () => {
  for (const g of data.grids) {
    const grid = noteGrid(g.samplesPerBar, g.beatsPerBar);
    assert.equal(grid.ppq, g.ppq);
    for (const [frame, tick] of g.points) assert.equal(grid.tick(frame), tick);
    for (let frame = 0; frame < g.samplesPerBar; frame += 97) assert.equal(grid.frame(grid.tick(frame)), frame);
  }
});

for (const c of data.encode) {
  test(`N-03 N-04 ${c.name}`, () => {
    const routing = new TrackerRouting({ channels: [], instruments: [] });
    const take = encodeNotes(notesOf(c.events, placesOf(c)), c.clock, (i) => routing.midiChannelOf(i));
    // sample-compare-ok: a few notes
    assert.deepEqual(take.notes, c.notes);
  });
}

for (const c of data.decode) {
  test(`N-06 N-07 ${c.name}`, () => {
    const params = { instrument: String(c.instrument), play: 'notes', ...(c.noteChannels ? { 'note-channels': c.noteChannels } : {}) };
    const settings = readTrackerSettings({ params, sections: [], notes: true }, loadSong('tiny'), c.clock, 0, TrackerLimitsK.Default);
    assert.deepEqual(settings.problems, []);
    const warnings = [], got = decodeNotes(c.take, settings, placesOf(c), c.clock, loadSong('tiny').module.format, warnings);
    // sample-compare-ok: a few notes
    assert.deepEqual(got.map((n) => [n.frame, n.channel, n.cell.note, n.cell.instrument, n.cell.volume, n.off, n.cents, n.cell.param]), c.notes.map((n) => [...n.slice(0, 6), n[6] ?? 0, n[7] ?? 0]));
    assert.equal(warnings.length, c.warnings);
    for (const w of warnings) assert.match(w, /AMP7124/);
  });
}
