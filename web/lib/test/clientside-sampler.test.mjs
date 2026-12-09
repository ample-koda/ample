import test from 'node:test';
import assert from 'node:assert/strict';
import { sameSamples } from './sample-compare.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-sampler-worker.js');

test('sampler plays a sample at root pitch and transposes it by playback rate', () => {
  const sample = new Float32Array(8000);
  for (let i = 0; i < sample.length; i++) sample[i] = Math.sin(2 * Math.PI * 440 * i / 8000) * 0.5;
  self.onmessage({ data: { channels: [sample.buffer], sourceRate: 8000, notes: [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 127 }], params: { root: '60', mode: 'oneshot', gain: '0' }, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 } });
  const output = new Float32Array(self.message.channels[0]);
  assert.ok(Math.abs(output[4] - sample[4]) < 0.001);
  assert.ok(Math.max(...output.slice(0, 1000)) > 0.4);
});

test('hold mode stops and fades at the note end', () => {
  const sample = new Float32Array(8000).fill(0.5);
  self.onmessage({ data: { channels: [sample.buffer], sourceRate: 8000, notes: [{ bar: 1, beat: 0, beats: 0.25, pitch: 60, velocity: 127 }], params: { root: '60', mode: 'hold', release: '10', gain: '0' }, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 } });
  const output = new Float32Array(self.message.channels[0]);
  assert.ok(output[450] < output[250]);
  assert.equal(output[600], 0);
});

// the same notes as tests/Ample.Engine.Tests/SamplerTieTests.cs: a piece marked tie continues the note before it (one strike, one held length)
const render = (mode, notes, ties) => {
  const sample = Float32Array.from({ length: 24000 }, (_, i) => ((i * 37 % 4000) - 2000) / 4000);
  const params = { root: '60', mode, release: '20', gain: '0', ...(ties ? { ties } : {}) };
  self.onmessage({ data: { channels: [sample.buffer], sourceRate: 8000, notes, params, sampleRate: 8000, firstBar: 1, bars: 3, samplesPerBar: 16000 } });
  return Array.from(new Float32Array(self.message.channels[0]));
};
const piece = (bar, beat, beats, tie) => ({ bar, beat, beats, pitch: 60, velocity: 100, ...(tie ? { tie: true } : {}) });

for (const mode of ['oneshot', 'hold']) {
  test(`a note tied over a bar line is one strike and one continuous sound (${mode})`, () => {
    const whole = render(mode, [piece(1, 2, 4)]);
    sameSamples(render(mode, [piece(1, 2, 2), piece(2, 0, 2, true)]), whole);
    assert.notDeepEqual(render(mode, [piece(1, 2, 2), piece(2, 0, 2)]), whole);   // without the tie the second piece strikes again
  });
}

test('a tied note over two bar lines is joined in hold mode', () => {
  sameSamples(render('hold', [piece(1, 3, 1), piece(2, 0, 4, true), piece(3, 0, 1, true)]), render('hold', [piece(1, 3, 6)]));
});

for (const mode of ['oneshot', 'hold']) {
  test(`ties restrike strikes every piece again as before, ties join is the default (${mode})`, () => {
    const tied = [piece(1, 2, 2), piece(2, 0, 2, true)];
    sameSamples(render(mode, tied, 'join'), render(mode, tied));
    sameSamples(render(mode, tied, 'restrike'), render(mode, [piece(1, 2, 2), piece(2, 0, 2)]));
    assert.notDeepEqual(render(mode, tied, 'restrike'), render(mode, tied, 'join'));
  });
}
