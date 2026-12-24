import test from 'node:test';
import assert from 'node:assert/strict';
import { pitchedSampleNotes, pitchedSampleWorkingSetBytes } from '../clientside-pitched-samples.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-pitched-samples-worker.js');

test('sample-folder preview accepts one plain note-named WAV per pitch only', () => {
  assert.deepEqual([...pitchedSampleNotes([{ name: 'c4.wav' }, { name: 'f#3.wav' }]).keys()], [60, 54]);
  assert.equal(pitchedSampleNotes([{ name: 'c4.wav' }, { name: 'c4_r2.wav' }]), null);
  assert.equal(pitchedSampleNotes([{ name: 'c4.wav' }, { name: 'C4.wav' }]), null);
});

test('sample preview working-set estimate includes input and output buffers', () => {
  assert.equal(pitchedSampleWorkingSetBytes(100, 200), 2400);
});

test('sample worker renders piano note timing and bass one-octave-down pulses', () => {
  const sample = new Float32Array(400).fill(0.2);
  const base = { samples: [{ pitch: 60, sourceRate: 8000, data: sample.buffer }], notes: [{ bar: 1, beat: 1, beats: 1, pitch: 60, velocity: 96 }], gainDb: 0,
    sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000, exact: true };
  self.onmessage({ data: { ...base, mode: 'piano' } });
  const piano = new Float32Array(self.message.channel);
  assert.equal(piano[1999], 0);
  assert.ok(piano[2000] > 0.05);
  self.onmessage({ data: { ...base, mode: 'bass' } });
  const bass = new Float32Array(self.message.channel);
  assert.ok(bass[0] > 0.05);
  assert.equal(bass[1000], 0);
  assert.ok(bass[2000] > 0.05);
});

test('the real shifted packs are never played by the browser preview: their files carry layers and round robins (SetTuning.cs)', () => {
  assert.equal(pitchedSampleNotes([{ name: 'a2.wav' }, { name: 'a2_v2.wav' }, { name: 'a2_r2.wav' }, { name: 'e2.wav' }]), null);
  assert.equal(pitchedSampleNotes([{ name: 'a2_v2_r3.wav' }]), null);
});

test('sample worker: the sample loop makes no garbage, under exact and platform maths: notes 56 times as long grow the heap no more (#2744)', async () => {
  const { heapGrowth } = await import('./heap-growth.mjs');
  const sample = new Float32Array(44100).map((_, i) => ((i % 100) - 50) / 200);
  const render = (beats, mode, exact) => () => self.onmessage({ data: {
    samples: [{ pitch: 60, sourceRate: 44100, data: sample.buffer }], mode, gainDb: 0, sampleRate: 44100, firstBar: 1, bars: 15, samplesPerBar: 88200, exact,
    joined: true, notes: Array.from({ length: 16 }, (_, v) => ({ bar: 1, beat: 0, beats, pitch: 40 + v * 2, velocity: 100 })),
  } });
  // a collection inside a measurement makes the heap shrink, and the number then says nothing: measure again (garbage in the loop would keep it below zero)
  const measure = async (work) => {
    let result = await heapGrowth(work, 3, 3, 0);
    for (let again = 0; again < 5 && result.grown < 0; again++) result = await heapGrowth(work, 3, 3, 0);
    return result;
  };
  for (const exact of [true, false]) {
    for (const mode of ['piano', 'bass']) {
      const short = await measure(render(1, mode, exact));
      const long = await measure(render(56, mode, exact));
      assert.ok(short.grown >= 0 && long.grown >= 0, `${mode}, exact ${exact}: a collection fell in every measurement (${short.grown}, ${long.grown})`);
      assert.ok(self.message.channel.byteLength === 15 * 88200 * 4, 'the render is whole');
      // a render allocates its messages and buffers (about 8 KB here, the same for every length); a sample loop that made garbage would grow with the notes
      // (the same render takes 22 KB or 37 KB, whichever way V8 holds its messages; one number in a box for each sample would be 21 MB)
      assert.ok(long.grown - short.grown < 32768, `${mode}, exact ${exact}: 3 renders of long notes grew the heap ${long.grown} bytes, of short ones ${short.grown}`);
      assert.ok(long.grown < 65536, `${mode}, exact ${exact}: 3 renders grew the heap ${long.grown} bytes`);
    }
  }
});
