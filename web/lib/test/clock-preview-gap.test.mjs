// The preview of a song with later tempos is silent in a bar in which the instrument has no clip, as the build is (ClockNotes; GapNotes for a sequencer).
import test from 'node:test';
import assert from 'node:assert/strict';
import { previewOnClock } from '../clock-preview.mjs';
import { SongClock } from '../song-clock.mjs';
import { SOUND_LEGACY } from '../sound-words.mjs';
import { graphOf, sequencerSong, tempoMapSong } from '../tempo-map-references.mjs';

const rate = 44100, notes = [1, 2, 3].map((bar) => ({ bar, beat: 0, beats: 1, pitch: 60, velocity: 100, pan: 0 }));

async function barsHeard(song, params = {}) {
  const clock = SongClock.ofText(song, rate), graph = graphOf(song), node = graph.nodes.get('fx');
  node.parts = [{ at: 1, length: 1 }, { at: 3, length: 1 }];
  Object.assign(node.params, params);
  const made = await previewOnClock({ target: graph.nodes.get('master'), ...graph, notesOf: async () => notes, versionOf: () => 4, clock, rate, songBars: 3, tail: false });
  assert.ok(made, 'it is made on the clock');
  // the second half of a bar: what rang from the bar before is out, and a note of the bar itself is still heard at its start
  const peak = (from, to) => made.channels[0].slice(from, to).reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  return [1, 2, 3].map((bar) => peak(clock.barStart(bar) + Math.floor(clock.barFrames(bar) / 5), clock.barStart(bar + 1)) > 0.001);
}

test('a synth and a sequencer on the clock begin nothing in the gap', async () => {
  assert.deepEqual(await barsHeard(tempoMapSong('synth', 'tempo 150 at 2', 1, 3, '  release 20 ms\n')), [true, false, true]);
  assert.deepEqual(await barsHeard(sequencerSong('tempo 150 at 2', 1, 3), { release: '20 ms' }), [true, false, true]);
});

test('the older word keeps the sequencer there and no other instrument, as in the build', async () => {
  const word = { 'gap-notes': SOUND_LEGACY };
  assert.deepEqual(await barsHeard(tempoMapSong('synth', 'tempo 150 at 2', 1, 3, '  release 20 ms\n'), word), [true, false, true]);
  assert.deepEqual(await barsHeard(sequencerSong('tempo 150 at 2', 1, 3), { release: '20 ms', ...word }), [true, true, true]);
});
