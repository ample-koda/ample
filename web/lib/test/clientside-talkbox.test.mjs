import test from 'node:test';
import assert from 'node:assert/strict';
import { talkboxAudio, talkboxSettings, talkboxProcess, matchVoice, limitVoice, TALKBOX_TARGET_RMS } from '../clientside-talkbox.mjs';
import { PLATFORM } from '../sample-math.mjs';

const RATE = 16000, N = 4000;   // window 261 samples, order 8
const voice = Float32Array.from({ length: N }, (_, i) => 0.4 * Math.sin(2 * Math.PI * 140 * i / RATE) * (0.6 + 0.4 * Math.sin(2 * Math.PI * 3 * i / RATE)) + 0.2 * Math.sin(2 * Math.PI * 900 * i / RATE));
const saw = Float32Array.from({ length: N }, (_, i) => 0.5 * (2 * ((110 * i / RATE) % 1) - 1));
const rms = (a) => Math.sqrt(a.reduce((s, v) => s + v * v, 0) / a.length);
const energy = (a, from, to) => a.slice(from, to).reduce((s, v) => s + v * v, 0);

test('every default equals leaving the option out', () => {
  const written = talkboxSettings({ wet: '100 %', dry: '0 %', swap: 'off', quality: '100 %', gain: '0 dB', level: 'matched', limit: 'off', ceiling: '9 dB', enabled: 'on' });
  assert.deepEqual(talkboxSettings({}), written);
});

test('dry only is half the voice, swap makes it half the carrier', async () => {
  const s = talkboxSettings({ wet: '0', dry: '100 %' });
  const dry = await talkboxProcess(voice, saw, RATE, s);
  assert.ok(dry.every((v, i) => Math.abs(v - 0.5 * voice[i]) < 1e-6));
  const swapped = await talkboxProcess(voice, saw, RATE, talkboxSettings({ wet: '0', dry: '100 %', swap: 'on' }));
  assert.ok(swapped.every((v, i) => Math.abs(v - 0.5 * saw[i]) < 1e-6));
});

test('wet and dry are linear in amplitude and gain is in dB', async () => {
  const full = await talkboxProcess(voice, saw, RATE, talkboxSettings({}));
  const half = await talkboxProcess(voice, saw, RATE, talkboxSettings({ wet: '50 %' }));
  assert.ok(full.every((v, i) => Math.abs(half[i] - 0.5 * v) < 1e-6));
  const soft = await talkboxProcess(voice, saw, RATE, talkboxSettings({ wet: '0', dry: '20 %' }));
  assert.ok(soft.every((v, i) => Math.abs(v - 0.1 * voice[i]) < 1e-6));
  const loud = await talkboxProcess(voice, saw, RATE, talkboxSettings({ gain: '6 dB' }));
  assert.ok(full.every((v, i) => Math.abs(loud[i] - v * 10 ** (6 / 20)) < 1e-6));
});

test('nothing is heard before the first window is done, and the carrier speaks afterwards', async () => {
  const silent = await talkboxProcess(new Float32Array(N), saw, RATE, talkboxSettings({}));
  assert.ok(silent.every((v) => v === 0));
  const out = await talkboxProcess(voice, saw, RATE, talkboxSettings({}));
  assert.ok(out.slice(0, 260).every((v) => v === 0));
  assert.ok(energy(out, 1000, 4000) > 1e-6);
});

test('quality changes the sound', async () => {
  const a = await talkboxProcess(voice, saw, RATE, talkboxSettings({})), b = await talkboxProcess(voice, saw, RATE, talkboxSettings({ quality: '0 %' }));
  assert.ok(a.some((v, i) => v !== b[i]));
});

test('a matched voice has the target level whatever it started at, and a burst is held to the ceiling', () => {
  for (const amplitude of [0.002, 0.05, 0.9]) {
    const sine = Float32Array.from({ length: RATE }, (_, i) => amplitude * Math.sin(2 * Math.PI * 200 * i / RATE));
    assert.ok(Math.abs(rms(matchVoice(sine, RATE)) - TALKBOX_TARGET_RMS) < 0.002);
  }
  const steady = Float32Array.from({ length: RATE }, (_, i) => 0.1 * Math.sin(2 * Math.PI * 200 * i / RATE));
  for (let i = 4000; i < 4100; i++) steady[i] = 0.9;
  const limited = limitVoice(matchVoice(steady, RATE), RATE, 9, PLATFORM), ceiling = TALKBOX_TARGET_RMS * 10 ** (9 / 20);
  assert.ok(Math.max(...limited.map(Math.abs)) <= ceiling * 1.0001);
});

test('a quiet voice gives the same result as a loud one unless the level is raw; off passes the carrier', async () => {
  const carrier = { sampleRate: RATE, channels: [saw] };
  const at = async (scale, params) => talkboxAudio({ sampleRate: RATE, channels: [voice.map((v) => v * scale)] }, carrier, params);
  const peak = (r) => Math.max(...r.channels[0].map(Math.abs));
  const ratio = peak(await at(0.02, {})) / peak(await at(1, {}));
  assert.ok(ratio > 0.98 && ratio < 1.02, String(ratio));
  assert.ok(peak(await at(0.02, { level: 'raw' })) < 0.2 * peak(await at(1, { level: 'raw' })));
  assert.equal(await talkboxAudio({ sampleRate: RATE, channels: [voice] }, carrier, { enabled: 'off' }), carrier);
});
