import test from 'node:test';
import assert from 'node:assert/strict';
import { tremoloAudio, syncedPeriod } from '../clientside-tremolo.mjs';
import { sameSamples } from './sample-compare.mjs';

test('tremolo supports synchronized sine gain and keeps the expected mono output', async () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(1, 1, 1, 1)] };
  const result = await tremoloAudio(audio, { mode: 'tremolo', sync: '1/4', depth: '100', phase: '0', shape: 'sine' }, 60, 1, new AbortController().signal);
  assert.equal(result.channels.length, 1);
  assert.deepEqual([...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6), [0.5, 1, 0.5, 0]);
});

test('autopan turns mono into stereo and follows a square wave without mutating the input', async () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(1, 1, 1, 1)] };
  const result = await tremoloAudio(audio, { mode: 'autopan', rate: '1', depth: '100', phase: '0', shape: 'square', sync: 'off' }, 60, 1, new AbortController().signal);
  assert.equal(result.channels.length, 2);
  assert.deepEqual([...result.channels[0]], [1, 1, 0, 0]);
  assert.deepEqual([...result.channels[1]], [0, 0, 1, 1]);
  assert.deepEqual([...audio.channels[0]], [1, 1, 1, 1]);
});

test('the trance gate follows the step pattern in time with the tempo and the default shapes are unchanged', async () => {
  // 60 bpm, rate 1600: a bar is 6400 samples, sync 1/16 gives steps of 400 samples; the fade is 3 samples
  const rate = 1600, flat = { sampleRate: rate, channels: [new Float32Array(6400).fill(1)] };
  const result = await tremoloAudio(flat, { mode: 'tremolo', sync: '1/16', depth: '100', shape: 'gate', pattern: '"x.xx"' }, 60, 1, new AbortController().signal);
  const out = result.channels[0];
  assert.equal(out[200], 1);      // step 0 open
  assert.equal(out[600], 0);      // step 1 closed
  assert.equal(out[1000], 1);     // step 2 open
  assert.equal(out[1400], 1);     // step 3 open
  assert.equal(out[1800], 1);     // the pattern repeats: step 4 is open
  assert.equal(out[2200], 0);     // step 5 closed
  assert.ok(out[401] > 0 && out[401] < 1);   // a fade, not a click
  const depth = await tremoloAudio(flat, { mode: 'tremolo', sync: '1/16', depth: '50', shape: 'gate', pattern: 'x.' }, 60, 1, new AbortController().signal);
  assert.equal(depth.channels[0][600], 0.5);
});

test('gate levels: a to i are 10 to 90 percent open, x and 1 stay full, anything else is closed', async () => {
  const rate = 1600, flat = { sampleRate: rate, channels: [new Float32Array(6400).fill(1)] };
  const result = await tremoloAudio(flat, { mode: 'tremolo', sync: '1/16', depth: '100', shape: 'gate', pattern: 'xe1.' }, 60, 1, new AbortController().signal);
  const out = result.channels[0];
  assert.equal(out[200], 1);
  assert.ok(Math.abs(out[600] - 0.5) < 1e-6);
  assert.equal(out[1000], 1);
  assert.equal(out[1400], 0);
});

// the autopan settings of tremolo 2 (as tests/Ample.Engine.Tests/AutopanTests.cs): 240 bpm at 16000 Hz is a bar of one second
const flat = (n, channels = 1) => ({ sampleRate: 16000, channels: Array.from({ length: channels }, (_, k) => new Float32Array(n).fill(k === 0 ? 1 : 0)) });
const run = (audio, params, firstBar = 1, tempo = 240) => tremoloAudio(audio, params, tempo, firstBar, new AbortController().signal);
const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-6, `${a} is not ${b}`);

test('the saw shapes move the sound along a ramp and a dotted or triplet sync lengthens or shortens the cycle', async () => {
  const up = await run(flat(16000), { mode: 'autopan', depth: '100', rate: '1', shape: 'saw-up' });
  near(up.channels[0][4000], 0.25); near(up.channels[1][4000], 0.75);
  const down = await run(flat(16000), { mode: 'autopan', depth: '100', rate: '1', shape: 'saw-down' });
  near(down.channels[0][4000], 0.75);
  const dotted = await run(flat(16000), { mode: 'autopan', depth: '100', sync: '1/4d', shape: 'saw-up' });
  near(dotted.channels[0][1500], 0.25); near(dotted.channels[0][7500], 0.25); near(dotted.channels[0][4500], 0.75);
  assert.equal(syncedPeriod('1/8t', 16000), 2000 * 2 / 3);
  assert.equal(syncedPeriod('3/8', 16000), 2000);
  assert.equal(syncedPeriod('1/x', 16000), null);
});

test('equal-power keeps the power over the cycle, linear keeps the sum', async () => {
  const lin = await run(flat(16000), { mode: 'autopan', depth: '100', rate: '3.3' });
  const pow = await run(flat(16000), { mode: 'autopan', depth: '100', rate: '3.3', law: 'equal-power' });
  near(pow.channels[0][0], Math.SQRT1_2); near(lin.channels[0][0], 0.5);
  for (let i = 0; i < 16000; i += 97) {
    near(lin.channels[0][i] + lin.channels[1][i], 1);
    assert.ok(Math.abs(pow.channels[0][i] ** 2 + pow.channels[1][i] ** 2 - 1) < 1e-5);
  }
});

test('width narrows a stereo input before it moves, also along a curve', async () => {
  const at = async (params) => { const o = await run(flat(16000, 2), { mode: 'autopan', depth: '0', ...params }); return [o.channels[0][100], o.channels[1][100], o.channels[0][8000]]; };
  assert.deepEqual((await at({})).slice(0, 2), [1, 0]);
  assert.deepEqual((await at({ width: '0' })).slice(0, 2), [0.5, 0.5]);
  assert.deepEqual((await at({ width: '50' })).slice(0, 2), [0.75, 0.25]);
  near((await at({ width: 'auto(1:100, 2:0)' }))[2], 0.75);
});

test('a range has the phase of the whole song at its first bar', async () => {
  // 45 bpm at 16000 Hz: a bar is 85333 samples, so no synced cycle lines up with a bar line; bars 2 to 4 as a range against bars 1 to 4 (a dotted eighth is 5 1/3 cycles a bar)
  for (const params of [{ mode: 'autopan', depth: '100', sync: '1/8d', shape: 'saw-down', law: 'equal-power', width: '37', phase: '33.3' },
    { mode: 'autopan', depth: '71', sync: '1/8t', shape: 'saw-up', width: '0' }, { mode: 'autopan', depth: '55', rate: '0.7', shape: 'square', phase: '71' }]) {
    const n = 85333, noise = Array.from({ length: 2 }, (_, k) => Float32Array.from({ length: 4 * n }, (_, i) => Math.sin(i * (0.37 + k) + k)));
    const whole = await run({ sampleRate: 16000, channels: noise }, params, 1, 45);
    const tail = { sampleRate: 16000, channels: noise.map((c) => c.slice(n)) };
    const range = await run(tail, params, 2, 45);
    if (params.sync !== '1/8t') assert.notDeepEqual([...(await run(tail, params, 1, 45)).channels[0]], [...range.channels[0]]);   // the test can tell
    sameSamples([...range.channels[0]], [...whole.channels[0].slice(n)]);
    sameSamples([...range.channels[1]], [...whole.channels[1].slice(n)]);
  }
});

test('a tremolo without depth plays the template default (50), as the server does (#2625)', async () => {
  const flat = () => ({ sampleRate: 1600, channels: [new Float32Array(3200).fill(0.5)] });
  const omitted = await tremoloAudio(flat(), { sync: '1/4' }, 60, 1, new AbortController().signal);
  const written = await tremoloAudio(flat(), { sync: '1/4', depth: '50' }, 60, 1, new AbortController().signal);
  sameSamples(omitted.channels[0], written.channels[0]);
  assert.ok(Math.min(...omitted.channels[0]) < 0.4, 'the default depth moves the level');
});
