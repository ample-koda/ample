// The streaming twin of the macro block (MacroStage, the twin of MacroStream.cs): the samples of the live stage equal the take of renderMacro + toInt16,
// in any chunk size, from a start in the middle, and after a reset.
import test from 'node:test';
import assert from 'node:assert/strict';
import { knobsOf, renderMacro, toInt16, gainFactor, MacroStage } from '../macro-core.mjs';
import { loadNodeTables } from '../macro-tables.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATES = [44100, 48000];
const notes = (rate) => [
  { start: 0, held: Math.round(rate * 0.4), pitch: 57, velocity: 90 },
  { start: Math.round(rate * 0.25), held: Math.round(rate * 0.5), pitch: 64, velocity: 100 },
  { start: Math.round(rate * 0.9), held: Math.round(rate * 0.3), pitch: 60.35, velocity: 70 },
];
const textOf = (o) => (name) => String(o[name] ?? '');
const SHAPES = [{}, { engine: 'fm', mode: 'gate', gain: '-6 dB' }, { engine: 'chords', voices: '4', mode: 'ping' }, { engine: 'swarm', voices: '3', mode: 'gate', tune: '25 cents' },
  { engine: 'string-machine', voices: '8', mode: 'drone' }, { engine: 'analog', mode: 'free', voices: '2' }];

function take(options, rate, length) {
  const k = knobsOf(textOf(options));
  const gain = gainFactor(options.gain ?? '0 dB');
  const { left, right } = renderMacro(k, notes(rate), rate, 7n, length, null, null);
  return { k, gain, left: toInt16(left, gain), right: toInt16(right, gain) };
}

function play(stage, length, chunk) {
  const l = new Int16Array(length), r = new Int16Array(length);
  for (let at = 0; at < length;) {
    const n = stage.render(Math.min(chunk, length - at));
    l.set(stage.outLeft.subarray(0, n), at); r.set(stage.outRight.subarray(0, n), at);
    at += n;
  }
  return { l, r };
}

test('the stage plays the take of renderMacro bit for bit in any chunk size', async () => {
  await loadNodeTables();
  for (const rate of RATES) {
    for (const options of SHAPES) {
      const length = Math.round(rate * 1.4);
      const want = take(options, rate, length);
      for (const chunk of [256, 77, 1]) {
        const n = chunk === 1 ? 2000 : length;
        const stage = new MacroStage(want.k, notes(rate), rate, 7n, length, want.gain);
        const got = play(stage, n, chunk);
        sameSamples(got.l, want.left.subarray(0, n), `${rate} ${JSON.stringify(options)} chunk ${chunk} left`);
        sameSamples(got.r, want.right.subarray(0, n), `${rate} ${JSON.stringify(options)} chunk ${chunk} right`);
      }
    }
  }
});

test('a start in the middle and a reset play the take', async () => {
  await loadNodeTables();
  const rate = 44100, length = Math.round(rate * 1.4), options = { engine: 'chords', voices: '4', mode: 'gate' };
  const want = take(options, rate, length);
  const stage = new MacroStage(want.k, notes(rate), rate, 7n, length, want.gain);
  const from = 20123;
  stage.skipTo(from);
  const got = play(stage, length - from, 100);
  sameSamples(got.l, want.left.subarray(from), 'from the middle');
  stage.reset();
  sameSamples(play(stage, 5000, 256).l, want.left.subarray(0, 5000), 'after a reset');
  assert.ok(want.left.some((v) => v !== 0));
});

test('the worklet plays the stage in blocks of 128 frames', async () => {
  const { readFileSync } = await import('node:fs');
  const { fileURLToPath } = await import('node:url');
  const rate = 44100, length = 20000, options = { engine: 'fm', mode: 'gate' };
  const want = take(options, rate, length);
  let processor = null;
  globalThis.sampleRate = rate;
  globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
  globalThis.registerProcessor = (name, cls) => { assert.equal(name, 'ample-macro'); processor = new cls(); };
  await import('../macro-worklet.mjs');
  const tables = readFileSync(fileURLToPath(new URL('../../../src/Ample.Audio/Mutable/Plaits/PlaitsTables.bin', import.meta.url)));
  processor.message({ type: 'init', tables: tables.buffer.slice(tables.byteOffset, tables.byteOffset + tables.byteLength), knobs: want.k, notes: notes(rate), seed: '7', length, gain: want.gain });
  processor.message({ type: 'play', on: true });
  const got = new Int16Array(length);
  const out = [new Float32Array(128), new Float32Array(128)];
  for (let at = 0; at + 128 <= length; at += 128) {
    processor.process([], [out]);
    for (let i = 0; i < 128; i++) got[at + i] = Math.round(out[0][i] * 32768);
  }
  const n = length - (length % 128);
  sameSamples(got.subarray(0, n), want.left.subarray(0, n), 'the worklet');
});
