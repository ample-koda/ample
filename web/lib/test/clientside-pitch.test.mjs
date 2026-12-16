import test from 'node:test';
import assert from 'node:assert/strict';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-pitch-worker.js');

for (const method of ['granular', 'wsola']) {
  test(`local ${method} pitch shift preserves duration and raises a tone by an octave`, () => {
    const rate = 24000, input = new Int16Array(rate);
    for (let i = 0; i < input.length; i++) input[i] = Math.round(Math.sin(2 * Math.PI * 440 * i / rate) * 20000);
    self.onmessage({ data: { channels: [input.buffer], cents: 1200, method, sampleRate: rate } });
    const output = new Float32Array(self.message.channels[0]);
    assert.equal(output.length, input.length);
    let crossings = 0;
    for (let i = 1; i < output.length; i++) if (i > 1200 && i < output.length - 1200 && output[i - 1] <= 0 && output[i] > 0) crossings++;
    const hz = crossings / ((output.length - 2400) / rate);
    assert.ok(Math.abs(hz - 880) < 20, `expected about 880 Hz, got ${hz}`);
    assert.ok(output.every((sample) => Number.isFinite(sample) && Math.abs(sample) <= 1));
  });
}

test('voice method reports its server fallback and worker budget grows with duration', async () => {
  self.onmessage({ data: { channels: [new Int16Array(100).buffer], cents: 100, method: 'voice', sampleRate: 24000 } });
  assert.match(self.message.error, /server-rendered/);
  const { pitchWorkingSetBytes } = await import('../clientside-pitch.mjs');
  assert.ok(pitchWorkingSetBytes(48000, 2, 'wsola') > pitchWorkingSetBytes(24000, 2, 'wsola'));
});

test('the conformance path is the worker: pitchChannelsHere gives the worker\'s samples for the same float input', async () => {
  const { pitchChannelsHere } = await import('../clientside-pitch.mjs');
  const rate = 8000, float = Float32Array.from({ length: rate }, (_, i) => 0.6 * Math.sin(2 * Math.PI * 330 * i / rate) + (i % 7 === 0 ? -0.2 : 0.1));
  const pcm = Int16Array.from(float, (v) => Math.round(v * (v < 0 ? 32768 : 32767)));
  for (const method of ['granular', 'wsola']) {
    self.onmessage({ data: { channels: [pcm.slice().buffer], cents: -500, method, sampleRate: rate } });
    const worker = new Float32Array(self.message.channels[0]), [here] = pitchChannelsHere([float], rate, { semitones: '-5', method });
    assert.equal(here.length, worker.length);
    assert.ok(here.every((v, i) => v === worker[i]), method);
  }
});

test('a pitch curve is read as the build reads it: whole hundredths, a truncated step, a range in hundredths', async () => {
  const { pitchCurve } = await import('../clientside-pitch.mjs');
  // 1 kHz, 120 bpm: 2000 frames a bar
  const at = (text, range, frame) => pitchCurve(text, range, 1000, 120, 1, 2001)[frame];
  // a falling segment: 100 + trunc(-100 * 123 / 2000) = 100 - 6 = 94 hundredths (truncating the sum gave 93)
  assert.equal(at('auto(1:1, 2:0)', '', 123), 0.94);
  // 0.555 semitones is 56 hundredths, half away from zero as the decimal Point
  assert.equal(at('auto(1:0.555, 2:0.555)', '', 5), 0.56);
  // range 1.5 is 150 hundredths: 50 % of it is 75 (a whole-number range read 1)
  assert.equal(at('auto(1:50, 2:50)', '1.5', 5), 0.75);
  // 33.333 % of 12 semitones: 3333 * 1200 / 10000 = 399.96, truncated to 399
  assert.equal(at('auto(1:33.333, 2:33.333)', '12', 5), 3.99);
});

test('the points of a curve round as the engine: a level half away from zero, a position half to even', async () => {
  const { panPoints } = await import('../live-pan-auto.mjs');
  // -1.005 dB is -101 hundredths in the engine's decimal Point (Math.round gave -1)
  assert.equal(panPoints('auto(1:-1.005, 2:0)', 2000, 1000, true)[0].value, -1.01);
  // 1.5 bars of a 2001-frame bar is 1000.5 frames: Math.Round gives 1000 (half to even)
  assert.equal(panPoints('auto(1:0, 1.5:1)', 2001, 1000, true)[1].sample, 1000);
});

test('a phase step of exactly half a turn stays where the build leaves it (half to even)', async () => {
  const { wrapTurn } = await import('../clientside-autotune.mjs');
  // the DC and top bins of the spectral bend land on half a turn; Math.round sent +pi to -pi, which moved their phase wherever the ratio is not 1
  assert.equal(wrapTurn(Math.PI), Math.PI);
  assert.equal(wrapTurn(-Math.PI), -Math.PI);
  assert.equal(wrapTurn(3 * Math.PI), -Math.PI);
  assert.ok(Math.abs(wrapTurn(2.5) - 2.5) < 1e-12);
});

test('an octave down puts every odd bin on a half: it goes to the even bin, as the build', async () => {
  const { binTarget } = await import('../clientside-autotune.mjs');
  // ratio 0.5: bin 1 is 0.5 (to 0), bin 3 is 1.5 (to 2), bin 5 is 2.5 (to 2); Math.round gave 1, 2 and 3
  assert.deepEqual([1, 3, 5, 7, 4].map((k) => binTarget(k, 0.5)), [0, 2, 2, 4, 2]);
});

test('the worker takes the float flag: float samples in, the float core out, the same as the conformance path in float mode', async () => {
  const { pitchChannelsHere } = await import('../clientside-pitch.mjs');
  const { setFloatAll } = await import('../float-all.mjs');
  const rate = 8000, float = Float32Array.from({ length: rate }, (_, i) => 3.16e-5 * Math.sin(2 * Math.PI * 330 * i / rate) + 0.3 * Math.sin(2 * Math.PI * 120 * i / rate));
  try {
    self.onmessage({ data: { channels: [float.slice().buffer], cents: -500, method: 'wsola', sampleRate: rate, floatAll: true } });
    const worker = new Float32Array(self.message.channels[0]);
    setFloatAll(true);
    const [here] = pitchChannelsHere([float], rate, { semitones: '-5', method: 'wsola' });
    assert.ok(here.every((v, i) => v === worker[i]));
  } finally { setFloatAll(false); }
});
