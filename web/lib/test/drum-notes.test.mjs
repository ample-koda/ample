import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gmDrumVoice, parseNoteMap, voiceOfNote } from '../drum-notes.mjs';

// The shared corpus; tests/Ample.Language.Tests/DrumNoteMapTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-voice/notes.json', import.meta.url), 'utf8'));

test('the General MIDI numbers play the voices of the corpus', () => {
  for (const [pitch, voice] of Object.entries(corpus.gm)) assert.equal(gmDrumVoice(Number(pitch)), voice, pitch);
});

test('every map of the corpus reads like the server', () => {
  for (const c of corpus.maps) {
    const r = parseNoteMap(c.text);
    if (c.error) assert.ok(r.error, c.text);
    else assert.deepEqual(Object.fromEntries(r.entries), Object.fromEntries(Object.entries(c.entries).map(([k, v]) => [k, v])), c.text);
  }
});

test('a map wins over the General MIDI number', () => {
  const { entries } = parseNoteMap('36=snare');
  assert.equal(voiceOfNote(36, entries), 'snare');
  assert.equal(voiceOfNote(38, entries), 'snare');
  assert.equal(voiceOfNote(42, entries), 'hat');
});

// Where the notes of a drum-voice block land and how loud: the shared corpus; tests/Ample.Engine.Tests/DrumVoiceNotesTests.cs plays it through the build's AddNotes.
const place = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-voice/place.json', import.meta.url), 'utf8'));

test('the notes land where and as loud as the build puts them', async () => {
  const { addNotes } = await import('../drum-notes.mjs');
  for (const c of place.cases) {
    const into = new Array(c.length).fill(0);
    addNotes({ ...c, map: parseNoteMap(c.map).entries, sounds: place.sounds }, into);
    assert.deepEqual(into, c.expected, c.id);
  }
});

// Three loud hits on one frame: the level must not depend on the order of the notes.
test('the level of overlapping hits does not depend on their order', async () => {
  const { addNotes } = await import('../drum-notes.mjs');
  const sounds = { kick: [32000], snare: [-32000] };
  const hit = (pitch) => ({ bar: 1, beat: 0, pitch, velocity: 127 });
  const run = (pitches) => addNotes({ notes: pitches.map(hit), map: new Map(), sounds, samplesPerBar: 4, beatsPerBar: 4 }, [0, 0, 0, 0])[0];
  // kick 36 and snare 38; each hit adds round(32000 x 26000 / 32768) = 25391
  for (const order of [[36, 36, 38], [38, 36, 36], [36, 38, 36]]) assert.equal(run(order), 25391, order.join());
});
