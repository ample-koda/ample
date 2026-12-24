// What the Playlist and the Performance workspace show and play of a tracker block (the twin of src/Ample.Engine/Tracker/TrackerArrangement.cs and TrackerAudition.cs).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { patternOptions } from '../performance-layout.mjs';
import { notesPath, padNames, trackerArrangement } from '../tracker-host/arrangement.mjs';
import { trackerPadSound } from '../tracker-host/sound-file.mjs';
import { sameSamples } from './sample-compare.mjs';
import { BAR, clockOf, loadSong } from './tracker-songs.mjs';

const state = (name, params = {}, parts = []) => {
  const { module, names } = loadSong(name);
  return { loaded: { module, names, missing: [] }, block: { params, written: params, sections: [], parts, notes: false }, clock: clockOf() };
};
const spans = (made) => made.spans.map((s) => [s.order, s.pattern, s.at, s.bars]);

test('W-UI-13 W-UI-49 the patterns stand where they play, with the notes of every channel that plays', () => {
  const made = trackerArrangement(state('two'));
  assert.deepEqual(spans(made), [[0, 0, 0, 1], [1, 1, 1, 1]]);
  assert.deepEqual(made.spans.map((s) => s.name), ['A', 'B']);
  assert.deepEqual(made.channels.map((c) => c.name), ['1 Lead', '2 Bass', '3 Drum']);
  assert.deepEqual(made.channels[0].notes.map((n) => n.at), [0, 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75]);
  assert.deepEqual(made.channels[2].notes.map((n) => n.at), [0.5, 1.5]);
});

test('W-UI-13 bars, a loop, and a placement that begins again', () => {
  assert.deepEqual(spans(trackerArrangement(state('two', { bars: '1' }))), [[0, 0, 0, 1]]);
  assert.deepEqual(spans(trackerArrangement(state('two', { bars: '3', end: 'loop' }))).map((s) => s[1]), [0, 1, 0]);
  assert.deepEqual(trackerArrangement(state('two', { end: 'loop' })).spans.length, 2, 'a loop without bars is drawn once');
  const parts = [{ at: 1, length: 1 }, { at: 4, length: 2 }];
  assert.deepEqual(spans(trackerArrangement(state('two', { placements: 'restart' }, parts))), [[0, 0, 0, 1], [0, 0, 3, 1], [1, 1, 4, 1]]);
  assert.deepEqual(spans(trackerArrangement(state('two', {}, parts))), [[0, 0, 0, 1]], 'with "continue" the module went on in the gap and is over');
});

test('W-UI-13 the notes are one line for a picture', () => {
  assert.equal(notesPath([], 10, 20), '');
  assert.equal(notesPath([{ at: 0, bars: 0.5, pitch: 60 }, { at: 1, bars: 0.01, pitch: 72 }], 10, 20), 'M0 18h5M10 2h1');
  assert.equal(notesPath([{ at: 0, bars: 1, pitch: 60 }], 10, 20), 'M0 10h10');
});

test('W-UI-49 the pads are the lanes with the names of their channels, and the patterns', () => {
  assert.deepEqual(padNames(state('two')), ['0 A', '1 B']);
  const names = padNames(state('two', { lanes: 'lane1=1+2 lane3=3' }));
  assert.deepEqual(names, ['lane1 Lead, Bass', 'lane3 Drum', '0 A', '1 B']);
  const options = patternOptions([{ id: 't', tpl: 'tracker', title: 'tune' }], new Map([['t', names]]));
  assert.deepEqual(options.map((o) => o.label), ['tune · 0 A (pattern)', 'tune · 1 B (pattern)', 'tune · lane1 Lead, Bass', 'tune · lane3 Drum']);
  assert.equal(options[2].id, 'pattern:t:lane1 Lead, Bass');
});

test('W-UI-49 a pad plays one pattern or one lane, and says when it is gone', async () => {
  const b = await trackerPadSound(state('two'), '1 B'), song = await trackerPadSound(state('two', { lanes: 'lane1=1' }), 'lane1 Lead');
  assert.equal(b.left.length, BAR);
  assert.equal(b.seconds, BAR / 44100);
  assert.ok(b.left.some((s) => Math.abs(s) > 0.01));
  assert.equal(song.left.length, 2 * BAR);
  assert.ok(song.left.some((s) => Math.abs(s) > 0.01));
  const other = await trackerPadSound(state('two', { lanes: 'lane1=2' }), 'lane1 Bass');
  assert.throws(() => sameSamples(song.left, other.left), 'another channel is another sound');
  await assert.rejects(trackerPadSound(state('two'), '7 Gone'), /no pattern or lane "7 Gone"/);
  await assert.rejects(trackerPadSound(state('two'), 'lane2 Gone'), /no lane2 any more/);
});
