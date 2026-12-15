// The live mda SubSynth (mda-subsynth-worklet.mjs) in Node: the AudioWorklet globals are stood in for, the processor is made and its process() runs
// block by block. Its oscillator type takes deterministic-math's sin per sample: the gate of an AudioWorklet (#2744) holds it to no garbage once warm.
// The globals belong to this file alone (one process per test file).
import test from 'node:test';
import assert from 'node:assert/strict';
import { heapGrowth } from './heap-growth.mjs';

const RATE = 44100, BLOCK = 128;
let Processor = null;
globalThis.sampleRate = RATE;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = { onmessage: null, postMessage() {} }; } };
globalThis.registerProcessor = (name, made) => { assert.equal(name, 'ample-mda-subsynth'); Processor = made; };
await import('../mda-subsynth-worklet.mjs');

// a loud 55 Hz tone in, so the oscillator follows it (above the threshold) and sounds
const tone = Array.from({ length: RATE }, (_, i) => 0.8 * Math.sin(2 * Math.PI * 55 * i / RATE));
const inputs = [[new Float32Array(BLOCK), new Float32Array(BLOCK)]], outputs = [[new Float32Array(BLOCK), new Float32Array(BLOCK)]];
const playSecond = (processor) => {
  for (let at = 0; at + BLOCK <= RATE; at += BLOCK) {
    for (let i = 0; i < BLOCK; i++) { inputs[0][0][i] = tone[at + i]; inputs[0][1][i] = tone[at + i]; }
    processor.process(inputs, outputs);
  }
};

for (const type of ['oscillator', 'distort', 'divide', 'invert']) {
  test(`mda SubSynth worklet, type ${type}: plays with no garbage once warm (the gate of an AudioWorklet)`, async () => {
    const processor = new Processor({ processorOptions: { params: { type, level: '80 %', dry: '0 %' } } });
    playSecond(processor);
    assert.ok(outputs[0][0].some((v) => v !== 0), 'the sub sounds');
    const { grown, collections } = await heapGrowth(() => playSecond(processor), 2, 3, 4096);
    assert.equal(collections, 0, `${type}: no collection while it plays`);
    assert.ok(grown < 4096, `${type}: the heap grew ${grown} bytes in 3 s`);
  });
}
