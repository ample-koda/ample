import test from 'node:test';
import assert from 'node:assert/strict';
import { normalizeAudio, normalizeGain } from '../clientside-normalize.mjs';
import { sameSamples } from './sample-compare.mjs';

test('peak normalization reaches the target and respects the maximum gain', async () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(0.25, -0.5)] };
  const target = await normalizeAudio(audio, { mode: 'peak', peak: '-6 dBFS', max_gain: '48' }, new AbortController().signal);
  assert.ok(Math.abs(target.channels[0][1] + 10 ** (-6 / 20)) < 1e-6);
  const limited = await normalizeAudio(audio, { mode: 'peak', peak: '0', max_gain: '3' }, new AbortController().signal);
  assert.ok(Math.abs(limited.channels[0][1] + 0.5 * 10 ** (3 / 20)) < 1e-6);
});

test('silent input stays unchanged in both modes', async () => {
  const silence = { sampleRate: 4, channels: [Float32Array.of(0, 0)] };
  assert.equal(await normalizeAudio(silence, { mode: 'peak', peak: '-1' }, new AbortController().signal), silence);
  assert.equal(await normalizeAudio(silence, { mode: 'loudness' }, new AbortController().signal), silence);
});

const sine = (hz, amplitude, seconds, rate) => Float32Array.from({ length: Math.round(seconds * rate) }, (_, i) => amplitude * Math.sin(2 * Math.PI * hz * i / rate));

test('loudness mode gains the sound to the target loudness, never past -0.1 dBFS, like the server', async () => {
  const rate = 48000, quiet = { sampleRate: rate, channels: [sine(997, 0.05, 3, rate)] };   // -26 dBFS peak, mono
  const { gainDb, lufs, peakDb } = await normalizeGain(quiet, { mode: 'loudness', loudness: '-18' });
  assert.ok(Math.abs(lufs - (-26 - 3.01)) < 0.1, 'lufs ' + lufs);   // a mono sine of amplitude A: 10 log10(A^2 / 2) = -29 LUFS
  assert.ok(Math.abs(gainDb - (-18 - lufs)) < 1e-9 && gainDb > 10);
  const out = await normalizeAudio(quiet, { mode: 'loudness', loudness: '-18' });
  const peak = out.channels[0].reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  assert.ok(Math.abs(20 * Math.log10(peak) - (peakDb + gainDb)) < 1e-3);
  const hot = await normalizeGain(quiet, { mode: 'loudness', loudness: '-3' });   // a target that would clip is held at -0.1 dBFS
  assert.ok(Math.abs(hot.peakDb + hot.gainDb - -0.1) < 1e-9);
  assert.equal((await normalizeGain(quiet, { mode: 'loudness', loudness: '-18', max_gain: '6' })).gainDb, 6);
  assert.equal((await normalizeGain({ sampleRate: rate, channels: [sine(997, .1, .2, rate)] }, { mode: 'loudness', loudness: '-18' })).gainDb, 0);   // shorter than 400 ms
});

test('limit on reaches the loudness target where the peak would stop it, and stays under -0.1 dBFS', async () => {
  const rate = 48000, wave = sine(997, 0.02, 4, rate);
  for (let second = 0; second < 4; second++) wave[second * rate + 100] = 0.9;   // a click per second: the peak is -0.9 dBFS, the sound is quiet
  const peaky = { sampleRate: rate, channels: [wave] };
  const signal = new AbortController().signal;
  const stopped = await normalizeGain(peaky, { mode: 'loudness', loudness: '-24' });
  assert.equal(stopped.stop, 'peak');
  assert.ok(stopped.gainDb < 1, 'gain ' + stopped.gainDb);
  const off = await normalizeAudio(peaky, { mode: 'loudness', loudness: '-24', limit: 'off' }, signal);
  const on = await normalizeAudio(peaky, { mode: 'loudness', loudness: '-24', limit: 'on' }, signal);
  const lufsOf = async (audio) => (await normalizeGain(audio, { mode: 'loudness', loudness: '-24' })).lufs;
  assert.ok(Math.abs((await lufsOf(on)) + 24) < 0.5, 'on ' + await lufsOf(on));
  assert.ok((await lufsOf(off)) < -30, 'off ' + await lufsOf(off));
  assert.ok(on.channels[0].reduce((m, v) => Math.max(m, Math.abs(v)), 0) <= 0.9999);
});

test('limit is ignored in peak mode', async () => {
  const audio = { sampleRate: 4, channels: [Float32Array.of(0.25, -0.5)] };
  const plain = await normalizeAudio(audio, { mode: 'peak', peak: '-6' }, new AbortController().signal);
  const same = await normalizeAudio(audio, { mode: 'peak', peak: '-6', limit: 'on' }, new AbortController().signal);
  sameSamples(same.channels[0], plain.channels[0]);
});
