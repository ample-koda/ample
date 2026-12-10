import test from 'node:test';
import assert from 'node:assert/strict';
import { masterAudioBuffer, mixAudioBuffers, sendAudioBuffers } from '../clientside-mix.mjs';
import { limiterAudio } from '../clientside-limiter.mjs';
import { sameSamples, sameChannels } from './sample-compare.mjs';

const audio = (left, right, sampleRate) => ({ sampleRate, channels: [Float32Array.from(left), ...(right ? [Float32Array.from(right)] : [])] });
const close = (actual, expected, tolerance) => assert.ok(Math.abs(actual - expected) <= tolerance, `${actual} is not within ${tolerance} of ${expected}`);

test('local mixer orders lanes, applies dB gain and keeps a complete stereo sum', async () => {
  const mixed = await mixAudioBuffers([{ audio: audio([0.25], [0.5], 48000), index: 0 }, { audio: audio([0.5], null, 48000), index: 1 }], { gains: '0 -6', pan: 'c c', channels: 'auto' });
  assert.equal(mixed.channels.length, 2);
  close(mixed.channels[0][0], 0.25 + 0.5 * 10 ** (-6 / 20), 0.002);
  close(mixed.channels[1][0], 0.5 + 0.5 * 10 ** (-6 / 20), 0.002);
});

test('mixer accepts all sixteen lanes and applies left/right lane placement', async () => {
  const inputs = Array.from({ length: 16 }, (_, index) => ({ audio: audio([index === 0 ? 0.2 : 0], null, 48000), index }));
  const mixed = await mixAudioBuffers(inputs, { gains: '0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0', pan: 'l r c c c c c c c c c c c c c c', channels: 'stereo' });
  close(mixed.channels[0][0], 0.2, 0.002);
  assert.equal(mixed.channels[1][0], 0);
});

test('bus applies its final gain and mute without dropping the input', async () => {
  const source = [{ audio: audio([0.5], null, 48000), index: 0 }];
  close((await mixAudioBuffers(source, { gains: '0', busGain: '-6', mute: false })).channels[0][0], 0.5 * 10 ** (-6 / 20), 0.002);
  assert.equal((await mixAudioBuffers(source, { gains: '0', busGain: '0', mute: true })).channels[0][0], 0);
});

test('bus gain follows a curve as the build reads it (Q15 gains joined in a straight line) and a flat curve is the fixed gain', async () => {
  const flat = Array.from({ length: 2000 }, () => 8000 / 32768), timing = { samplesPerBar: 1000, firstBar: 1 };
  const run = async (busGain, extra = {}) => (await mixAudioBuffers([{ audio: audio(flat, null, 1000), index: 0 }], { gains: '0', busGain, timing, ...extra })).channels[0];
  const plain = await run(undefined);
  assert.deepEqual(await run('0'), plain);
  assert.deepEqual(await run('auto(1:0, 3:0)'), plain);
  assert.deepEqual(await run('auto(1:-6, 3:-6)'), await run('-6'));
  // a quarter of the way from 0 to -6 dB: 32768 + trunc((16423 - 32768) * 250 / 1000) = 28682, so 8000 * 28682 / 32768 = 7002.44 (the build truncates to 7002)
  const moving = await run('auto(1:0, 2:-6)');
  close(moving[250] * 32768, 8000 * 28682 / 32768, 0.01);
  close(moving[1500] * 32768, 8000 * 16423 / 32768, 0.01);
  close((await run('auto(1:0, 2:-6)', { timing: { samplesPerBar: 1000, firstBar: 2 } }))[0] * 32768, 8000 * 16423 / 32768, 0.01);
  assert.ok((await run('auto(1:0, 2:-6)', { mute: true })).every((v) => v === 0));
});

test('send returns separate dry through and attenuated send outputs', async () => {
  const result = await sendAudioBuffers([{ audio: audio([0.5], null, 48000), index: 0 }, { audio: audio([0.25], null, 48000), index: 1 }], { levels: '-6 -12', channels: 'mono' });
  close(result.through.channels[0][0], 0.75, 0.002);
  close(result.send.channels[0][0], 0.5 * 10 ** (-6 / 20) + 0.25 * 10 ** (-12 / 20), 0.002);
});

test('master applies a ceiling and selects its requested bars', async () => {
  const source = audio([0, 0.9, -0.9, 0.2, 0.3, 0.4, 0.5, 0.6], null, 1);
  const result = await masterAudioBuffer(source, { limiter: '-6 dB', slice_from: '2', slice_to: '2' }, 60);
  assert.equal(result.channels[0].length, 4);
  assert.ok(result.channels[0].every((sample) => Math.abs(sample) <= 10 ** (-6 / 20)));
});

test('local mix refuses incompatible sample rates instead of silently resampling', async () => {
  await assert.rejects(mixAudioBuffers([{ audio: audio([0], null, 44100), index: 0 }, { audio: audio([0], null, 48000), index: 1 }], {}), /different sample rates/);
});

test('local mix observes cancellation between audio chunks', async () => {
  const controller = new AbortController();
  controller.abort();
  await assert.rejects(mixAudioBuffers([{ audio: audio(new Array(70000).fill(0.2), null, 48000), index: 0 }], {}, controller.signal), { name: 'AbortError' });
});

test('master limits the full mix before slicing and keeps target advisory', async () => {
  const source = audio(Float32Array.from({ length: 16000 }, (_, i) => Math.sin(i * 0.2) * 0.9), null, 8000);
  const expected = await limiterAudio(source, { ceiling: -6, release: 100, lookahead: 5 });
  const options = { limiter: '-6 dB', slice_from: '2', slice_to: '2', target: '-14 LUFS' };
  const result = await masterAudioBuffer(source, options, 240);
  sameSamples(result.channels[0], expected.channels[0].slice(8000, 16000));
  sameChannels((await masterAudioBuffer(source, { ...options, target: '-23 LUFS' }, 240)).channels, result.channels);
  assert.equal(await masterAudioBuffer(source, { enabled: 'off' }, 240), source);
  const controller = new AbortController(); controller.abort();
  await assert.rejects(masterAudioBuffer(source, options, 240, controller.signal), { name: 'AbortError' });
});

// tail on (MasterTail): the master is cut where it stays quiet after tailEnd; without tailEnd it keeps every frame it is given
test('the master cuts its tail after tailEnd and keeps the audio without it', async () => {
  const left = new Float32Array(3000);
  for (let i = 0; i < 1200; i++) left[i] = 0.2;   // the song (1000 frames at 1000 Hz, 240 BPM: one bar) and 200 frames of ring
  const ring = { sampleRate: 1000, channels: [left] };
  const cut = await masterAudioBuffer(ring, { limiter: '-1', tailEnd: 1000 }, 240);
  assert.ok(cut.channels[0].length > 1000 && cut.channels[0].length < 1400, `cut at ${cut.channels[0].length}`);
  assert.equal((await masterAudioBuffer(ring, { limiter: '-1' }, 240)).channels[0].length, 3000);
});
