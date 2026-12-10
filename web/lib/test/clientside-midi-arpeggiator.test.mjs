import assert from 'node:assert/strict';
import test from 'node:test';
import { arpeggiateMidiEvents } from '../clientside-midi-arpeggiator.mjs';

test('arpeggiator orders, gates and expands chord pitches like the engine', () => {
  const notes = [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 90, ticks: 480 }, { bar: 1, beat: 0, beats: 1, pitch: 64, velocity: 92 }];
  const output = arpeggiateMidiEvents({ notes }, { rate: '1/8', pattern: 'updown', octaves: '2', gate: '50' }, '1').notes;
  assert.deepEqual(output.map((note) => [note.pitch, note.beat, note.beats]), [[60, 0, 0.25], [64, 0.5, 0.25]]);
  assert.ok(output.every((note) => !('tick' in note) && !('ticks' in note)));
});

test('random arpeggiator follows the exact seed and bypass passes through untouched', () => {
  const input = { notes: [{ bar: 1, beat: 0, beats: 2, pitch: 60 }, { bar: 1, beat: 0, beats: 2, pitch: 64 }] }, params = { rate: '1/8', pattern: 'random', octaves: '2', gate: '80' };
  assert.deepEqual(arpeggiateMidiEvents(input, params, '1739377557'), arpeggiateMidiEvents(input, params, '1739377557'));
  assert.notDeepEqual(arpeggiateMidiEvents(input, params, '1739377557'), arpeggiateMidiEvents(input, params, '1739377558'));
  assert.deepEqual(arpeggiateMidiEvents(input, { ...params, enabled: 'off' }, '1'), input);
});

test('a tied chord: the run goes on over the bar line by default, ties join keeps 0.1.32 (twin of MidiEffects.Arpeggio, TieSourceTests)', async () => {
  const { playedParams } = await import('../ample-steps.mjs');
  const notes = [60, 64, 67].flatMap((pitch) => [{ bar: 1, beat: 2, beats: 2, pitch, velocity: 100 }, { bar: 2, beat: 0, beats: 2, pitch, velocity: 100, tie: true }]);
  const shape = (out) => out.map((n) => [n.bar, n.beat, n.pitch, n.tie === true]);
  assert.deepEqual(shape(arpeggiateMidiEvents({ notes }, { rate: '1/8' }, '0', 4).notes),
    [[1, 2, 60, false], [1, 2.5, 64, false], [1, 3, 67, false], [1, 3.5, 60, false], [2, 0, 64, false], [2, 0.5, 67, false], [2, 1, 60, false], [2, 1.5, 64, false]]);
  const old = [[1, 2, 60, false], [1, 2.5, 64, false], [1, 3, 67, false], [1, 3.5, 60, false], [2, 0, 60, true], [2, 0.5, 64, true], [2, 1, 67, true], [2, 1.5, 60, true]];
  assert.deepEqual(shape(arpeggiateMidiEvents({ notes }, { rate: '1/8', ties: 'join' }, '0', 4).notes), old);
  const node = { tpl: 'arpeggiator', params: { rate: '1/8' } };   // an ample 1 arpeggiator gets ties join from the steps
  assert.deepEqual(shape(arpeggiateMidiEvents({ notes }, playedParams(node, {}, 1), '0', 4).notes), old);
});
