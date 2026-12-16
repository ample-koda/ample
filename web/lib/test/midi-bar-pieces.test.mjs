// #1830 follow-up: the notes of a MIDI file as the browser hears them are the notes the engine's midi block gives (spec-tests/midi-bar-pieces, also read by
// MidiBarPiecesCorpusTests): cut at the bar lines, the later pieces tied, in order of bar, beat and pitch (round robins and random picks count notes in that order).
// A note that fits its bar is never cut: in 5/4 a note may run past beat 4, so the workers cut at the bar of the song, not at 4 beats.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { midiSourceEvents } from '../clientside-midi-source.mjs';
import { splitAtBars } from '../note-frames.mjs';
import { midiBarBeats } from '../midi-meter.mjs';
import { CURRENT_VERSION } from '../drum-grid.mjs';

// The workers load before the first test is registered: a test registered after a top-level await can be cancelled under --test-force-exit
// once the tests registered before it have finished ("Promise resolution is still pending but the event loop has already resolved").
const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-sampler-worker.js');
const samplerWorker = self.onmessage;
await import('../clientside-pitched-samples-worker.js');
const pitchedWorker = self.onmessage;
await import('../clientside-bass-worker.js');
const bassWorker = self.onmessage;
await import('../clientside-guitar-worker.js');
const guitarWorker = self.onmessage;

const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/midi-bar-pieces/cases.json', import.meta.url), 'utf8'));
for (const c of corpus.cases) {
  test(`midi bar pieces: ${c.id}`, () => {
    // the bar of the notes as the build reads a midi block of that version (MidiMeter): the song's meter in ample 3, four quarters in ample 2
    const beats = midiBarBeats(undefined, c.ample ?? CURRENT_VERSION, c.beatsPerBar ?? 4);
    const events = midiSourceEvents({ ppq: c.ppq, notes: c.notes.map(([start, end, pitch, velocity]) => ({ start, end, pitch, velocity })) }, [], c.bars, beats);
    assert.deepEqual(splitAtBars(events, beats).map((n) => [n.bar, n.beat, n.beats, n.pitch, n.tie === true]), c.pieces);
  });
}

test('notes that fit their bars keep their order and are not copied', () => {
  const notes = [{ bar: 2, beat: 0, beats: 1, pitch: 60 }, { bar: 1, beat: 3, beats: 1, pitch: 50 }];
  assert.equal(splitAtBars(notes, 4)[0], notes[0]);
  assert.deepEqual(splitAtBars(notes, 4), notes);
});

const rate = 8000, samplesPerBar = 20000, fiveFour = [{ bar: 1, beat: 3, beats: 2, pitch: 60, velocity: 100 }];
const sample = Float32Array.from({ length: 3000 }, (_, i) => Math.sin(i * 0.05) * 0.5);
const silentAfter = (channel, from) => channel.subarray(from).every((v) => v === 0);
const range = { sampleRate: rate, firstBar: 1, bars: 2, samplesPerBar, beatsPerBar: 5 };

test('5/4: the 1.x sampler does not cut a note that ends on the bar line', () => {
  const play = (ties) => {
    const params = { root: '60', mode: 'hold', ties };
    samplerWorker({ data: { channels: [sample.slice().buffer], sourceRate: rate, notes: fiveFour, params, ...range } });
    return new Float32Array(self.message.channels[0]);
  };
  assert.deepEqual(play('restrike'), play('join'));
});

test('5/4: the bass of a sample folder plays the note in its own bar only', () => {
  pitchedWorker({ data: { exact: true, samples: [{ pitch: 48, sourceRate: rate, data: sample.slice().buffer }], notes: fiveFour, mode: 'bass', gainDb: 0, ...range } });
  assert.equal(self.message.error, undefined);   // a refused message has no channel, and an empty one is silent
  assert.ok(silentAfter(new Float32Array(self.message.channel), samplesPerBar + rate / 4));
});

test('5/4: the built-in bass plays the note in its own bar only', () => {
  bassWorker({ data: { notes: fiveFour, sampleRate: rate, firstBar: 1, bars: 2, samplesPerBar, beatsPerBar: 5 } });
  assert.ok(silentAfter(new Float32Array(self.message.channel), samplesPerBar + rate / 2));
});

test('5/4: the guitar strums the chord in its own bar only', () => {
  const samples = [40, 47, 52, 55, 59, 64].map((pitch) => ({ pitch, sourceRate: rate, samples: sample.slice(0, 2000).buffer }));
  guitarWorker({ data: { samples, notes: fiveFour, params: { voicing: 'open', stagger: 10, gain: 0 }, sampleRate: rate, firstBar: 1, bars: 2, samplesPerBar, strums: ['D...................'],
    activeBars: [1, 2], stepsPerBar: 20, beatsPerBar: 5 } });
  assert.ok(silentAfter(new Float32Array(self.message.channels[0]), samplesPerBar));
});
