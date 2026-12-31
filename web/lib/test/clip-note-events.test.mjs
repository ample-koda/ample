// The notes of a midi-clip as the browser preview reads them must be the notes the engine reads (StructuredMidiNotes.TryParse and the midi-clip renderer):
// a quoted text (`notes "1:0:1:60:100"`, how every composition writes it) and tied pieces (`;tie=N`) fell back to the built take before.
import test from 'node:test';
import assert from 'node:assert/strict';
import { tiesByPitch } from '../sound-words.mjs';
import { readFileSync } from 'node:fs';
import { clipNoteEvents, hasTiedNotes } from '../preview-note-sources.mjs';
import { renderSynth2Channels, synth2PreRollBar } from '../clientside-synth2.mjs';
import { readSynthPatch } from '../voice-synth-patch.mjs';
import { blockSections } from '../synth-editing.mjs';

test('a quoted notes text is read without its quotes, as the engine trims them', () => {
  const quoted = clipNoteEvents('"1:0:4:57:76 1:0.5:0.25:60:90"'), plain = clipNoteEvents('1:0:4:57:76 1:0.5:0.25:60:90');
  assert.deepEqual(quoted, plain);
  assert.deepEqual(quoted, [
    { bar: 1, beat: 0, beats: 4, pitch: 57, velocity: 76, pan: 0 },
    { bar: 1, beat: 0.5, beats: 0.25, pitch: 60, velocity: 90, pan: 0 },
  ]);
  assert.deepEqual(clipNoteEvents('  "2:1:1:64:100"  '), [{ bar: 2, beat: 1, beats: 1, pitch: 64, velocity: 100, pan: 0 }]);
});

test('tied pieces: the first piece is struck, every later piece with the same tie id goes on with it', () => {
  const notes = clipNoteEvents('"1:2:2:60:100;tie=7 2:0:4:60:100;tie=7 3:0:1:60:100;tie=7 3:2:1:64:90;tie=8"');
  assert.deepEqual(notes.map((n) => n.tie === true), [false, true, true, false]);
  assert.ok(hasTiedNotes(notes));
  assert.ok(!hasTiedNotes(clipNoteEvents('1:0:1:60:100;tie=3')), 'one piece of a tie id is a plain note');
});

test('a clip with its own ppq is read in ticks, as the engine reads it', () => {
  assert.deepEqual(clipNoteEvents('1:480:960:60:100', { ppq: 960 }), [{ bar: 1, beat: 0.5, beats: 1, pitch: 60, velocity: 100, pan: 0 }]);
  assert.deepEqual(clipNoteEvents('1:1:1:60:100', { ppq: 3 }), [{ bar: 1, beat: 0.333333, beats: 0.333333, pitch: 60, velocity: 100, pan: 0 }]);
});

test('a text the engine refuses or the browser does not play is not read', () => {
  for (const text of ['1:0:1:60:0', '1:0:1:128:100', '0:0:1:60:100', '1:4:1:60:100', '1:3.5:1:60:100', '1:01:1:60:100', '1:0:1.1234567:60:100',
    '1:0:1:60:100;pan=20', '1:0:1:60:100:0:0:0', '1:0:1:60:100;tie=x', 'melody', '"1:0:1:60:100" extra']) {
    assert.equal(clipNoteEvents(text), null, text);
  }
  assert.equal(clipNoteEvents('1:2:1:60:100', { beatsPerBar: 3 }).length, 1);
  assert.equal(clipNoteEvents('1:2.5:1:60:100', { beatsPerBar: 3 }), null, 'past the bar of a 3/4 song');
});

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const song = 'composition "s" { ample 1  tempo 120 }\n\nsynth lead {\n  gain -6 dB\n  osc 1 { wave saw }\n  amp { attack 5 ms  decay 100 ms  sustain 60 %  release 200 ms }\n'
  + '  filter 1 { type lowpass  cutoff 1200 Hz }\n}\n';
const lines = song.split('\n'), header = 2, rate = 8000, samplesPerBar = 16000;
const render = (notes, firstBar, bars) => renderSynth2Channels({
  lines, header, block: 'lead', specs: template.sections, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: 4, bpm: 120,
});
const worst = (a, b, offset = 0) => {
  let most = 0;
  for (let i = 0; i < a.left.length; i++) most = Math.max(most, Math.abs(a.left[i] - b.left[i + offset]), Math.abs(a.right[i] - b.right[i + offset]));
  return most;
};
const tied = clipNoteEvents('1:2:2:60:100;tie=1 2:0:4:60:100;tie=1 3:0:1:60:100;tie=1 3:2:1:67:90');

test('the synth 2.0 twin plays tied pieces as one note (twin of SynthRenderer.VoicesOf)', () => {
  const joined = render(tied, 1, 4);
  const long = render([{ bar: 1, beat: 2, beats: 7, pitch: 60, velocity: 100 }, { bar: 3, beat: 2, beats: 1, pitch: 67, velocity: 90 }], 1, 4);
  assert.ok(worst(joined, long) < 1e-6, `tied pieces against one long note: ${worst(joined, long)}`);
  const struck = render(tied.map(({ tie, ...n }) => n), 1, 4);
  assert.ok(worst(joined, struck) > 1e-3, 'without the join the pieces are struck again');
});

test('a range inside a tied note starts its render at the first piece', () => {
  const patch = readSynthPatch('lead', blockSections(lines, header), template.sections, rate, -6, false).patch;
  assert.equal(synth2PreRollBar(patch, tied, { rate, firstBar: 3, samplesPerBar, beatsPerBar: 4 }), 1);
  const whole = render(tied, 1, 4), range = render(tied, 3, 2);
  assert.ok(worst(range, whole, 2 * samplesPerBar) < 1e-6, `range bars 3-4 against the whole render: ${worst(range, whole, 2 * samplesPerBar)}`);
});

test('two merged clips with the same tie number: a piece goes on with its own pitch from ample 4, by the number in an older song (twin of TiedNotes.GoOn)', () => {
  const merged = '1:2:2:72:100;tie=0 1:3:1:60:100;tie=0 2:0:1:60:100;tie=0 2:0:2:72:100;tie=0', tails = (options) => clipNoteEvents(merged, options).map((n) => n.tie === true);
  assert.deepEqual(tails(), [false, false, true, true]);
  assert.deepEqual(tails({ byNumber: true }), [false, true, true, true]);
  assert.deepEqual(clipNoteEvents('2:0:1:60:100;tie=1 1:3:1:60:100;tie=1').map((n) => n.tie === true), [true, false], 'written the other way round');
  assert.ok(hasTiedNotes(clipNoteEvents('1:3.33333:0.66666:60:100;tie=1 2:0:1:60:100;tie=1')), 'five decimals are one note');
  for (const [length, joined] of [['0.9995', true], ['0.999499', false]]) assert.equal(hasTiedNotes(clipNoteEvents(`1:3:${length}:60:100;tie=1 2:0:1:60:100;tie=1`)), joined, length);
  assert.deepEqual(clipNoteEvents('1:0:0.0001:60:100;tie=1 1:0.0001:0.0001:60:100;tie=1').map((n) => n.tie === true), [false, true], 'two very short pieces');
  assert.ok(!hasTiedNotes(clipNoteEvents('1:0:1:60:100;tie=1 3:0:1:60:100;tie=1')), 'a rest between them: two notes');
});

test('an old song without the word keeps the ties by number, the word and ample 4 decide else', () => {
  for (const version of [1, 2, 3]) assert.equal(tiesByPitch({}, version), false, `ample ${version}`);
  assert.equal(tiesByPitch({}, 4), true);
  assert.equal(tiesByPitch({ 'tied-notes': 'ample-legacy-v0.3.2' }, 4), false);
  assert.equal(tiesByPitch({ 'tied-notes': 'same-pitch' }, 3), true);
});
