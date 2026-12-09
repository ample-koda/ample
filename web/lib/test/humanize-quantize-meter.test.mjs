import test from 'node:test';
import assert from 'node:assert/strict';
import { humanizeMidiEvents } from '../clientside-midi-humanize.mjs';
import { quantizeMidiEvents } from '../clientside-midi-quantize.mjs';
import { stepParams } from '../ample-steps.mjs';

// MidiEffects.LastBeat: a moved note stays inside the song's bar; meter ample-legacy-v0.1.32 (an ample 1 song) keeps four beats
const late = { notes: [{ bar: 1, beat: 5.98, beats: 0.5, pitch: 60, velocity: 96 }] };

test('quantize keeps a moved note inside a 6-beat bar, and inside four beats with the legacy meter', () => {
  assert.equal(quantizeMidiEvents(late, { grid: '1/4' }, 6).notes[0].beat, 5.999);
  assert.equal(quantizeMidiEvents(late, { grid: '1/4', meter: 'ample-legacy-v0.1.32' }, 6).notes[0].beat, 3.999);
  assert.equal(quantizeMidiEvents(late, { grid: '1/4' }, 4).notes[0].beat, 3.999);   // 4/4: as before
});

test('humanize keeps a note inside a 6-beat bar, and inside four beats with the legacy meter', () => {
  assert.ok(humanizeMidiEvents(late, { timing: '0' }, '1', 6).notes[0].beat > 5.9);
  assert.equal(humanizeMidiEvents(late, { timing: '0', meter: 'ample-legacy-v0.1.32' }, '1', 6).notes[0].beat, 3.99);
});

test('an ample 1 song reads humanize and quantize with the legacy meter', () => {
  assert.equal(stepParams('quantize', {}, { version: 1 }).meter, 'ample-legacy-v0.1.32');
  assert.equal(stepParams('midi-humanize', { meter: 'song' }, { version: 1 }).meter, 'song');
  assert.equal(stepParams('quantize', {}, { version: 2 }).meter, undefined);
});
