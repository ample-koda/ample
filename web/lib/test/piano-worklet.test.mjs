// The live felt piano (piano-worklet.mjs) in Node: the AudioWorklet globals are stood in for, the processor is made and its process() runs block by block.
// The gate of an AudioWorklet: once warm, held notes play with no garbage (#2744). The globals belong to this file alone (one process per test file).
import test from 'node:test';
import assert from 'node:assert/strict';
import { heapGrowth } from './heap-growth.mjs';
import { EXACT } from '../sample-math.mjs';

const RATE = 44100, BLOCK = 128;
let Processor = null;
globalThis.sampleRate = RATE;
globalThis.currentFrame = 0;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = { onmessage: null, postMessage() {} }; } };
globalThis.registerProcessor = (name, made) => { assert.equal(name, 'ample-piano'); Processor = made; };
await import('../piano-worklet.mjs');

function processorWith(notes, exact) {
  const processor = new Processor();
  for (const note of notes) processor.port.onmessage({ data: { type: 'on', at: currentFrame / RATE, exact, ...note } });
  return processor;
}

// made once: a [] in the measured loop is an array of 32 bytes for each block unless V8 happens to compile process() into the loop (33360 bytes in 3 s)
const inputs = [], outputs = [[new Float32Array(BLOCK), new Float32Array(BLOCK)]];
const playSecond = (processor) => {
  for (let at = 0; at < RATE; at += BLOCK) { processor.process(inputs, outputs); globalThis.currentFrame += BLOCK; }
};

test('piano worklet: 16 held notes play with no garbage once warm, under exact and platform maths (the gate of an AudioWorklet)', async () => {
  for (const exact of [true, false]) {
    const notes = Array.from({ length: 16 }, (_, v) => ({ pitch: 36 + ((v * 5) % 60), duration: 30 }));
    const processor = processorWith(notes, exact);
    const { grown, collections } = await heapGrowth(() => playSecond(processor), 2, 3, 4096);
    assert.equal(collections, 0, `exact ${exact}: no collection while it plays`);
    assert.ok(grown < 4096, `exact ${exact}: the heap grew ${grown} bytes in 3 s of 16 notes (only the measuring may allocate)`);
    assert.equal(processor.voices.length, 16, 'all 16 notes still sound');
  }
});

test('piano worklet: the notes sound, an ended one is let go, and both channels get the same samples', () => {
  const processor = processorWith([{ pitch: 60, duration: 0.01 }, { pitch: 67, duration: 1 }], true);
  processor.process([], outputs);
  globalThis.currentFrame += BLOCK;
  assert.ok(outputs[0][0].some((v) => v !== 0), 'a block of the notes is not silent');
  assert.deepEqual(outputs[0][1], outputs[0][0]);
  for (let b = 0; b < 4; b++) { processor.process([], outputs); globalThis.currentFrame += BLOCK; }
  assert.equal(processor.voices.length, 1, 'the note of 10 ms has ended and is gone, the other one sounds');
  assert.equal(processor.voices[0].voice.frequency, 440 * EXACT.exp2(-2 / 12), 'the pitch of the note in the maths of the block');
});
