// The live physical block (physical-worklet.mjs) in Node: the AudioWorklet globals are stood in for, the processor is made and its process() runs block
// by block. The gate of an AudioWorklet (#2744): once warm, held notes of every model play with no garbage. The globals belong to this file alone.
import test from 'node:test';
import assert from 'node:assert/strict';
import { heapGrowth } from './heap-growth.mjs';
import { MODELS } from '../stk/stk-models.mjs';

const RATE = 44100, BLOCK = 128;
let Processor = null;
globalThis.sampleRate = RATE;
globalThis.currentTime = 0;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = { onmessage: null, postMessage() {} }; } };
globalThis.registerProcessor = (name, made) => { assert.equal(name, 'physical'); Processor = made; };
await import('../physical-worklet.mjs');

const inputs = [], outputs = [[new Float32Array(BLOCK), new Float32Array(BLOCK)]];
// the clock stands still while the gate measures: the notes are all on, and a number written to a global (as `currentTime += ...` here) is boxed by
// the test itself, 16 bytes a block, where the browser sets the clock outside the processor
const playSecond = (processor) => {
  for (let at = 0; at < RATE; at += BLOCK) processor.process(inputs, outputs);   // a [] here would be 32 bytes of the test for each block
};

test('physical worklet: held notes of every model play with no garbage once warm (the gate of an AudioWorklet)', async () => {
  const quiet = [];
  for (const model of Object.keys(MODELS)) {
    const processor = new Processor();
    processor.port.onmessage({ data: { type: 'settings', params: { model, voices: '4' }, seed: 1 } });
    for (const pitch of [48, 55, 60, 64]) processor.port.onmessage({ data: { type: 'on', pitch, velocity: 100, at: currentTime } });
    const { grown, collections } = await heapGrowth(() => playSecond(processor), 2, 2, 4096);
    if (collections !== 0 || grown >= 4096) quiet.push(`${model}: ${grown} bytes, ${collections} collections`);
  }
  assert.deepEqual(quiet, [], 'models that made garbage in 2 s of 4 held notes');
});

test('physical worklet: a held note sounds in both channels alike', () => {
  const processor = new Processor();
  processor.port.onmessage({ data: { type: 'settings', params: { model: 'clarinet' }, seed: 1 } });
  processor.port.onmessage({ data: { type: 'on', pitch: 60, velocity: 100, at: currentTime } });
  let heard = false;
  for (let b = 0; b < 40; b++) { processor.process([], outputs); globalThis.currentTime += BLOCK / RATE; heard ||= outputs[0][0].some((v) => v !== 0); }
  assert.ok(heard, 'the clarinet is heard');
  assert.deepEqual(outputs[0][1], outputs[0][0]);
});
