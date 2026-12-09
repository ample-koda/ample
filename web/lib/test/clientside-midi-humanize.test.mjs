import assert from 'node:assert/strict';
import test from 'node:test';
import { humanizeMidiEvents } from '../clientside-midi-humanize.mjs';

test('humanize is deterministic from the exact effective seed and stays within ranges', () => {
  const input = { notes: Array.from({ length: 8 }, (_, index) => ({ bar: 1, beat: index / 4, pitch: 60, velocity: 96, tick: index })) };
  const params = { velocity: '10', timing: '20' }, first = humanizeMidiEvents(input, params, '1739377557');
  assert.deepEqual(humanizeMidiEvents(input, params, '1739377557'), first);
  assert.ok(first.notes.every((note, index) => Math.abs(note.velocity - 96) <= 10 && Math.abs(note.beat - input.notes[index].beat) <= 0.02 && !('tick' in note)));
  assert.notDeepEqual(humanizeMidiEvents(input, params, '1739377558'), first);
});

test('humanize bypass preserves the notes and metadata', () => {
  const input = { marker: 1, notes: [{ beat: 0.5, velocity: 90, tick: 12 }] };
  assert.deepEqual(humanizeMidiEvents(input, { enabled: 'off', velocity: '10', timing: '20' }, '1'), input);
});

test('a humanize leaves the piece of a tied note in place and the note keeps its end unless ties restrike', async () => {
  const { stepParams } = await import('../ample-steps.mjs');
  const pieces = [60, 64, 67].flatMap((pitch) => [{ bar: 1, beat: 2, beats: 2, pitch, velocity: 100 }, { bar: 2, beat: 0, beats: 2, pitch, velocity: 100, tie: true }]);
  const held = humanizeMidiEvents({ notes: pieces }, { timing: '150' }, '7').notes;
  assert.ok(held.filter((n) => n.bar === 2).every((n) => n.beat === 0 && n.velocity === 100));
  assert.ok(held.filter((n) => n.bar === 1).every((n) => Math.abs(n.beat + n.beats - 4) < 1e-9));
  assert.ok(held.some((n) => n.bar === 1 && n.beat !== 2));
  const old = stepParams('midi-humanize', { timing: '150' }, { version: 1 });
  assert.equal(old.ties, 'restrike');
  assert.ok(humanizeMidiEvents({ notes: pieces }, old, '7').notes.some((n) => n.bar === 2 && (n.beat !== 0 || n.velocity !== 100)));
});
