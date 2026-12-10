import test from 'node:test';
import assert from 'node:assert/strict';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-bass-worker.js');

test('built-in bass makes four short notes at one octave below the lowest MIDI note', () => {
  self.onmessage({ data: { notes: [{ bar: 1, pitch: 48 }, { bar: 1, pitch: 55 }], sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 } });
  const output = new Float32Array(self.message.channel);
  assert.ok(Math.max(...output.slice(0, 500)) > 0.1);
  assert.ok(Math.max(...output.slice(2100, 2500)) > 0.1);
  assert.equal(Math.max(...output.slice(8000)), -Infinity);
});

test('bass working-set estimate is bounded in proportion to duration', async () => {
  const { bassWorkingSetBytes } = await import('../clientside-bass.mjs');
  assert.equal(bassWorkingSetBytes(100), 800);
});

test('the bass core is the worker: the conformance render plays the same frames', async () => {
  const { renderBassFrames } = await import('../bass-core.mjs');
  const notes = [{ bar: 1, beat: 0, beats: 2, pitch: 48 }, { bar: 1, beat: 2, beats: 2, pitch: 43 }];
  self.onmessage({ data: { notes, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 } });
  const worker = new Float32Array(self.message.channel), core = renderBassFrames(notes, { sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 });
  assert.equal(core.length, worker.length);
  assert.ok(core.every((v, i) => v === worker[i]));
  // the lowest note (43, G2) an octave down: a square of 20000 that falls over the beat (2000 frames), whole numbers as BassHit
  assert.equal(core[0] * 32768, 20000);
  assert.equal(core[1] * 32768, Math.trunc(20000 * 1999 / 2000));
});

test('the phase goes on from beat to beat in the bar, as the build', async () => {
  const { renderBassFrames } = await import('../bass-core.mjs');
  // 31 is 48.999 Hz: at frame 2080 (step 80 of beat 2) the phase has run 2081 steps, 12.746 turns: the low half of the square, at 20000 * 1920 / 2000
  // (a phase that starts again each beat would be at 81 steps, 0.496 turns: the high half)
  const core = renderBassFrames([{ bar: 1, beat: 0, beats: 4, pitch: 43 }], { sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 });
  assert.equal(core[2080] * 32768, -19200);
});

test("the gain scales the take after the sum, as the build's ToneGain (truncated)", async () => {
  const { renderBassFrames, bassToneGain } = await import('../bass-core.mjs');
  assert.equal(bassToneGain('-6 dB'), 16423);   // round(32768 * 10 ** (-6 / 20))
  assert.equal(bassToneGain('0 dB'), 0);
  const notes = [{ bar: 1, beat: 0, beats: 4, pitch: 43 }], at = { sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 };
  assert.equal(renderBassFrames(notes, { ...at, gain: '-6 dB' })[0] * 32768, Math.trunc(20000 * 16423 / 32768));
  assert.equal(renderBassFrames(notes, { ...at, gain: '' })[0] * 32768, 20000);
});
