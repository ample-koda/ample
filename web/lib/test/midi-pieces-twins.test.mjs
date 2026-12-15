// #1830: a note of a MIDI file held over bar lines reaches the browser as one long note (midiSourceEvents); the engine's midi block gives a piece per bar, the later
// ones marked tie. The engine's piano and bass of a sample folder, guitar and delay llama read no tie: each piece is a note of its own (KeysInto and BassInto read
// NoteEventsOf per bar, Guitar the notes of each bar, DelayLlama every note). Their browser twins must sound the same for the long note as for the pieces.
import test from 'node:test';
import assert from 'node:assert/strict';
import { renderLlamaRange } from '../clientside-delay-llama.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-pitched-samples-worker.js');
const pitchedWorker = self.onmessage;
await import('../clientside-guitar-worker.js');
const guitarWorker = self.onmessage;
await import('../clientside-bass-worker.js');
const bassWorker = self.onmessage;

const rate = 8000, samplesPerBar = 16000;
const long = [{ bar: 1, beat: 2, beats: 7, pitch: 60, velocity: 100 }, { bar: 1, beat: 2, beats: 7, pitch: 64, velocity: 100 }, { bar: 1, beat: 2, beats: 7, pitch: 67, velocity: 100 }];
const pieces = long.flatMap((n) => [
  { ...n, beats: 2 }, { ...n, bar: 2, beat: 0, beats: 4, tie: true }, { ...n, bar: 3, beat: 0, beats: 1, tie: true },
]).sort((a, b) => a.bar - b.bar || a.beat - b.beat || a.pitch - b.pitch);   // in the order the midi block writes them
const firstDifference = (a, b) => a.length !== b.length ? 0 : a.findIndex((v, i) => v !== b[i]);
const sample = Float32Array.from({ length: 12000 }, (_, i) => Math.sin(i * 0.05) * 0.5 * (1 - i / 12000));

for (const mode of ['piano', 'bass']) {
  test(`sample folder ${mode}: a long note plays as the engine's pieces`, () => {
    const play = (notes) => {
      pitchedWorker({ data: { exact: true, samples: [{ pitch: 60, sourceRate: rate, data: sample.slice().buffer }], notes, mode, gainDb: 0, sampleRate: rate, firstBar: 1, bars: 3, samplesPerBar } });
      assert.equal(self.message.error, undefined);   // a worker that refused the message posts no channel, and two empty ones are equal
      return new Float32Array(self.message.channel);
    };
    assert.equal(firstDifference(play(long), play(pieces)), -1);
  });
}

test('built-in bass: a long note plays in every bar it is held, as the pieces do', () => {
  const play = (notes) => { bassWorker({ data: { notes, sampleRate: rate, firstBar: 1, bars: 3, samplesPerBar } }); return new Float32Array(self.message.channel); };
  assert.equal(firstDifference(play(long), play(pieces)), -1);
  assert.ok(play(long).subarray(2 * samplesPerBar).some((v) => v !== 0), 'bar 3 sounds');
});

test('guitar: the chord of a long note is strummed in every bar it is held', () => {
  const samples = [40, 47, 52, 55, 59, 64].map((pitch) => ({ pitch, sourceRate: rate, samples: sample.slice().buffer }));
  const play = (notes) => {
    guitarWorker({ data: { samples, notes, params: { voicing: 'open', stagger: 10, gain: 0 }, sampleRate: rate, firstBar: 1, bars: 3, samplesPerBar, strums: ['D.......D...D.uD'],
      activeBars: [1, 2, 3], stepsPerBar: 16 } });
    return new Float32Array(self.message.channels[0]);
  };
  assert.equal(firstDifference(play(long), play(pieces)), -1);
});

// the voice is one legato line: pieces of the same pitch that follow each other sing on as one note, also without cutting
test('delay llama: a long note is sung as the pieces are', () => {
  const sing = (notes) => renderLlamaRange(notes.filter((n) => n.pitch === 60), {}, rate, 1, 3, samplesPerBar, 1, Infinity, 3).left;
  assert.equal(firstDifference(sing(long), sing(pieces)), -1);
});
