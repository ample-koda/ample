import test from 'node:test';
import assert from 'node:assert/strict';
import { crossfadeAudio, cutAudio, fadeAudio, joinAudio, reverseAudio, shiftAudio, splitAudio } from '../clientside-sample-ops.mjs';
import { sameSamples } from './sample-compare.mjs';

test('reverse preserves sample rate and reverses each channel independently', async () => {
  const result = await reverseAudio({ sampleRate: 48000, channels: [Float32Array.of(0.1, 0.2, 0.3), Float32Array.of(-0.4, 0.5, -0.6)] }, new AbortController().signal);
  assert.equal(result.sampleRate, 48000);
  assert.deepEqual([...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6), [0.3, 0.2, 0.1]);
  assert.deepEqual([...result.channels[1]].map((value) => Math.round(value * 1e6) / 1e6), [-0.6, 0.5, -0.4]);
});

test('cut applies seconds bounds and preserves duration with silence after a non-looping crop', async () => {
  const result = await cutAudio({ sampleRate: 1, channels: [Float32Array.of(0.1, 0.2, 0.3, 0.4)] }, { start: '1s', end: '3s', loop: 'off' }, new AbortController().signal);
  assert.deepEqual([...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6), [0.2, 0.3, 0, 0]);
});

test('cut first/last selection and loop behavior match the block rules', async () => {
  const audio = { sampleRate: 1, channels: [Float32Array.of(0.1, 0.2, 0.3, 0.4)] };
  const first = await cutAudio(audio, { first: '2s', last: '1s', loop: 'on' }, new AbortController().signal);
  const last = await cutAudio(audio, { last: '2s', loop: 'on' }, new AbortController().signal);
  const values = (result) => [...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6);
  assert.deepEqual(values(first), [0.1, 0.2, 0.1, 0.2]);
  assert.deepEqual(values(last), [0.3, 0.4, 0.3, 0.4]);
});

test('fade applies linear in/out curves at second-based boundaries', async () => {
  const audio = { sampleRate: 1, channels: [Float32Array.of(1, 1, 1, 1, 1)] }, signal = new AbortController().signal;
  const fadeIn = await fadeAudio(audio, { direction: 'in', start: '0s', length: '4s', shape: 'linear' }, 60, 1, signal);
  const fadeOut = await fadeAudio(audio, { direction: 'out', start: '0s', length: '4s', shape: 'linear' }, 60, 1, signal);
  const values = (result) => [...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6);
  assert.deepEqual(values(fadeIn), [0, 0.25, 0.5, 0.75, 1]);
  assert.deepEqual(values(fadeOut), [1, 0.75, 0.5, 0.25, 0]);
});

test('a fade length in bars is that many whole bars, as in the build (Fades.Amount)', async () => {
  // Tempo 60, 4/4, sample rate 1: a bar is 4 samples. Start "1" is the start of bar 1; a length of n bars is n * 4 samples.
  const audio = { sampleRate: 1, channels: [new Float32Array(9).fill(1)] }, signal = new AbortController().signal;
  const values = (result) => [...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6);
  const out = (length) => fadeAudio(audio, { direction: 'out', start: '1', length, shape: 'linear' }, 60, 1, signal);
  assert.deepEqual(values(await out('1')), [1, 0.75, 0.5, 0.25, 0, 0, 0, 0, 0]);
  assert.deepEqual(values(await out('2')), [1, 0.875, 0.75, 0.625, 0.5, 0.375, 0.25, 0.125, 0]);
  assert.deepEqual(values(await out('0.5')), [1, 0.5, 0, 0, 0, 0, 0, 0, 0]);
  const fadeIn = await fadeAudio(audio, { direction: 'in', start: '2', length: '1', shape: 'linear' }, 60, 1, signal);
  assert.deepEqual(values(fadeIn), [0, 0, 0, 0, 0, 0.25, 0.5, 0.75, 1]);
  await assert.rejects(() => out('0'));
  await assert.rejects(() => fadeAudio(audio, { direction: 'out', start: '0.5', length: '1', shape: 'linear' }, 60, 1, signal));
});

test('shift moves audio in either direction and zero-fills the block boundary', async () => {
  const audio = { sampleRate: 1, channels: [Float32Array.of(0.1, 0.2, 0.3, 0.4)] }, signal = new AbortController().signal;
  const later = await shiftAudio(audio, { seconds: '1s', beats: '0' }, 60, 0, signal);
  const earlier = await shiftAudio(audio, { seconds: '-1s', beats: '0' }, 60, 0, signal);
  const values = (result) => [...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6);
  assert.deepEqual(values(later), [0, 0.1, 0.2, 0.3]);
  assert.deepEqual(values(earlier), [0.2, 0.3, 0.4, 0]);
});

test('crossfade joins two sources with matching fade-out and fade-in envelopes', async () => {
  const a = { sampleRate: 1, channels: [Float32Array.of(1, 1, 1, 1)] }, b = { sampleRate: 1, channels: [Float32Array.of(0.5, 0.5, 0.5, 0.5)] };
  const result = await crossfadeAudio(a, b, { start: '0s', length: '4s', shape: 'linear' }, 60, 1, 0, 1, new AbortController().signal);
  assert.deepEqual([...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6), [1, 0.875, 0.75, 0.625]);
});

test('join follows input order and inserts the combined seconds and beat gap', async () => {
  const inputs = [{ audio: { sampleRate: 4, channels: [Float32Array.of(0.1, 0.2)] }, index: 1 }, { audio: { sampleRate: 4, channels: [Float32Array.of(0.7, 0.8)] }, index: 2 }];
  const result = await joinAudio(inputs, { seconds: '0.5s', beats: '1' }, 60, 0, 4, new AbortController().signal);
  assert.deepEqual([...result.channels[0]].map((value) => Math.round(value * 1e6) / 1e6), [0.1, 0.2, 0, 0, 0, 0, 0, 0, 0.7, 0.8]);
});

test('splitter exposes independent mono channels and duplicates mono input', () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(0.1, 0.2), Float32Array.of(0.7, 0.8)] }, result = splitAudio(audio);
  sameSamples([...result.left.channels[0]], [...audio.channels[0]]);
  sameSamples([...result.right.channels[0]], [...audio.channels[1]]);
  const mono = splitAudio({ sampleRate: 4, channels: [Float32Array.of(0.3, 0.4)] });
  sameSamples([...mono.left.channels[0]], [...mono.right.channels[0]]);
});

test('shift beats is a plain number of beats (a quarter of a bar), as the server reads it: "38.5" is 38.5 beats, not seconds', async () => {
  const audio = { sampleRate: 1000, channels: [new Float32Array(10000).fill(0.5)] }, signal = new AbortController().signal;
  const moved = await shiftAudio(audio, { seconds: '0s', beats: '2' }, 60, 0, signal);   // 60 bpm in 4/4: a bar is 4000 samples, a beat 1000
  assert.equal(moved.channels[0][1999], 0); assert.equal(moved.channels[0][2000], 0.5);
  const both = await shiftAudio(audio, { seconds: '0.5s', beats: '1' }, 60, 0, signal);
  assert.equal(both.channels[0][1499], 0); assert.equal(both.channels[0][1500], 0.5);
});

// the earlier crossfade: two aligned copies, two faded copies and a summed output (five buffers); kept here as the reference the single pass must equal
async function crossfadeFiveBuffers(a, b, params, tempo, firstBar, bars, sampleRate) {
  const samplesPerBar = Math.floor(sampleRate * 240 / tempo), length = Math.max(a?.channels[0]?.length || 0, b?.channels[0]?.length || 0, Math.max(0, bars * samplesPerBar));
  const count = Math.max(a?.channels.length || 0, b?.channels.length || 0, 1), align = (source) => ({ sampleRate, channels: Array.from({ length: count }, (_, channel) => {
    const output = new Float32Array(length), input = source?.channels[Math.min(channel, (source.channels.length || 1) - 1)];
    if (input) output.set(input.subarray(0, length));
    return output;
  }) });
  const fadeParams = { ...params, enabled: 'on' };
  const outgoing = await fadeAudio(align(a), { ...fadeParams, direction: 'out' }, tempo, firstBar);
  const incoming = await fadeAudio(align(b), { ...fadeParams, direction: 'in' }, tempo, firstBar);
  return { sampleRate, channels: outgoing.channels.map((channel, index) => Float32Array.from(channel, (sample, frame) => Math.max(-1, Math.min(1, sample + incoming.channels[index][frame])))) };
}

function firstDifference(x, y) {
  if (x.channels.length !== y.channels.length) return `channels ${x.channels.length} vs ${y.channels.length}`;
  for (let c = 0; c < x.channels.length; c++) {
    if (x.channels[c].length !== y.channels[c].length) return `length ${x.channels[c].length} vs ${y.channels[c].length}`;
    for (let i = 0; i < x.channels[c].length; i++) if (!Object.is(x.channels[c][i], y.channels[c][i])) return `channel ${c} sample ${i}: ${x.channels[c][i]} vs ${y.channels[c][i]}`;
  }
  return null;
}

test('the single-pass crossfade equals the five-buffer version for every shape, length mix, missing input and channel mapping', async () => {
  const rate = 1000, tone = (n, k) => Float32Array.from({ length: n }, (_, i) => Math.sin(i * k) * 1.3);   // past 1 so the clamp is met
  const cases = [
    ['equal lengths mono', { channels: [tone(5000, 0.01)] }, { channels: [tone(5000, 0.02)] }],
    ['unequal, b longer', { channels: [tone(3000, 0.01)] }, { channels: [tone(6000, 0.02)] }],
    ['unequal, a longer', { channels: [tone(7000, 0.01)] }, { channels: [tone(2000, 0.02)] }],
    ['a stereo, b mono', { channels: [tone(4000, 0.01), tone(4000, 0.03)] }, { channels: [tone(4000, 0.02)] }],
    ['a mono, b stereo', { channels: [tone(4000, 0.01)] }, { channels: [tone(4000, 0.02), tone(4000, 0.05)] }],
    ['a missing', null, { channels: [tone(4000, 0.02)] }],
    ['b missing', { channels: [tone(4000, 0.02)] }, null],
    ['past 65536 samples', { channels: [tone(70000, 0.01)] }, { channels: [tone(70000, 0.02)] }],
  ];
  for (const shape of ['linear', 'lin', 'equal', 'exp']) for (const [name, a, b] of cases) {
    const inputA = a && { sampleRate: rate, ...a }, inputB = b && { sampleRate: rate, ...b };
    for (const params of [{ start: '1s', length: '2s', shape }, { start: '0s', length: '4s', shape }]) {
      const wanted = await crossfadeFiveBuffers(inputA, inputB, params, 60, 1, 0, rate), got = await crossfadeAudio(inputA, inputB, params, 60, 1, 0, rate, new AbortController().signal);
      assert.equal(firstDifference(got, wanted), null, `${shape} ${name} ${params.start}`);
    }
  }
});

test('the crossfade starts at the first sample, ends at the last, and honours a cancelled signal', async () => {
  const a = { sampleRate: 1, channels: [Float32Array.of(1, 1, 1, 1)] }, b = { sampleRate: 1, channels: [Float32Array.of(1, 1, 1, 1)] };
  const result = await crossfadeAudio(a, b, { start: '0s', length: '4s', shape: 'linear' }, 60, 1, 0, 1, new AbortController().signal);
  assert.equal(result.channels[0][0], 1);
  assert.equal(result.channels[0][3], 1);
  const stop = new AbortController(); stop.abort();
  await assert.rejects(crossfadeAudio(a, b, { start: '0s', length: '4s' }, 60, 1, 0, 1, stop.signal));
});
