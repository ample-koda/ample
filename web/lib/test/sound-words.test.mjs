// The readings of ample 4 that the browser plays too (SoundWordTests in C#).
import test from 'node:test';
import assert from 'node:assert/strict';
import { SOUND_LEGACY, exactNoteSteps, hasNewReading, listensToKey, saysOldReading } from '../sound-words.mjs';
import { delayTimeSamples, keepDelayTimeLegacy, readsOldDelayTime } from '../delay-time.mjs';
import { stepParams } from '../ample-steps.mjs';
import { chopAudio } from '../clientside-chop.mjs';
import { gateAudio } from '../clientside-gate.mjs';
import { limiterAudio } from '../clientside-limiter.mjs';
import { widthAudio } from '../clientside-width.mjs';
import { ClipBars } from '../clip-bars.mjs';
import { blockSpan, melodyMarks } from '../listen-highlight.mjs';

const none = new AbortController().signal;

test('the word of a block decides, else its version', () => {
  assert.equal(hasNewReading('note-steps', {}, 3), false);
  assert.equal(hasNewReading('note-steps', {}, 4), true);
  assert.equal(exactNoteSteps({ 'note-steps': 'exact' }, 3), true);
  assert.equal(exactNoteSteps({ 'note-steps': `"${SOUND_LEGACY}" # kept` }, 4), false);
  assert.equal(saysOldReading('tone-level', {}), false);
});

test('a block of ample 3 gets the older words, a block of ample 4 stays as written', () => {
  const said = (type, params = {}, sections = false) => stepParams(type, params, { version: 3, sections });
  assert.equal(said('gate')['key-input'], SOUND_LEGACY);
  assert.equal(said('gate', {}, true)['key-input'], undefined);
  assert.equal(said('chop')['step-grid'], SOUND_LEGACY);
  assert.equal(said('width')['width-control'], SOUND_LEGACY);
  assert.equal(said('modal')['bow-loop'], SOUND_LEGACY);
  assert.equal(said('physical')['high-notes'], SOUND_LEGACY);
  assert.equal(said('sequencer')['tone-level'], SOUND_LEGACY);
  assert.equal(said('delay', { time: '600 ms' }, true)['long-time'], SOUND_LEGACY);
  assert.equal(said('delay', { time: '400 ms' }, true)['long-time'], undefined);
  assert.equal(said('delay', { time: '600 ms' })['long-time'], undefined);
  assert.equal(said('chop', { 'step-grid': 'beat' })['step-grid'], 'beat');
  const four = { slices: 'auto' };
  assert.equal(stepParams('chop', four, { version: 4 }), four);
});

test('the time of a delay in samples, as DelayTime.Samples', () => {
  assert.equal(delayTimeSamples(60000, 44100, false), 26460);
  assert.equal(delayTimeSamples(60000, 44100, true), -16490);
  assert.equal(delayTimeSamples(48695, 44100, true), 21474);
  assert.equal(readsOldDelayTime({ 'long-time': SOUND_LEGACY }), true);
  const params = { time: '600 ms', sync: '1/4' };
  assert.equal(keepDelayTimeLegacy('delay', params, true, () => 60000), params);
});

test('every step of a chop starts on its own beat', async () => {
  // 120 bpm, a quarter of a beat: 5512.5 samples. The steps of ample 3 were 5512 long, so step 16 came 8 samples early
  const rate = 44100, pulse = new Float32Array(rate).fill(0.5), step = { slices: '0', pattern: '1 - - - - - - - - - - - - - - 1', step: '0.25' };
  const first = (x, from) => { for (let i = from; i < x.length; i++) if (x[i] !== 0) return i; return -1; };
  const now = (await chopAudio({ sampleRate: rate, channels: [pulse] }, step, 120, none)).channels[0];
  const old = (await chopAudio({ sampleRate: rate, channels: [pulse] }, { ...step, 'step-grid': SOUND_LEGACY }, 120, none)).channels[0];
  assert.equal(now.length, 88200);
  assert.equal(old.length, 16 * 5512);
  assert.equal(first(now, 20000) - first(old, 20000), Math.round(15 * 5512.5) - 15 * 5512);
});

test('a gate and a limiter listen to their key', async () => {
  const rate = 1000, sound = new Float32Array(2000).fill(0.5), key = new Float32Array(2000);
  key.fill(1, 500, 1000);
  const audio = { sampleRate: rate, channels: [sound] }, keyed = { sampleRate: rate, channels: [key] };
  const gate = { threshold: '-20 dB', attack: '5 ms', hold: '20 ms', release: '50 ms' };
  const now = (await gateAudio(audio, gate, none, keyed)).channels[0], old = (await gateAudio(audio, { ...gate, 'key-input': SOUND_LEGACY }, none, keyed)).channels[0];
  assert.ok(Math.abs(now[300]) < 0.01 && now[800] > 0.45 && Math.abs(now[1800]) < 0.01);
  assert.ok(old[300] > 0.45 && old[1800] > 0.45);
  const limit = { ceiling: '-20 dB', release: '50 ms' }, quiet = { sampleRate: rate, channels: [sound.map((v) => v * 0.1)] };
  const held = (await limiterAudio(quiet, limit, none, keyed)).channels[0], free = (await limiterAudio(quiet, { ...limit, 'key-input': SOUND_LEGACY }, none, keyed)).channels[0];
  assert.ok(held[800] < 0.01 && Math.abs(free[800] - 0.05) < 0.001 && Math.abs(held[300] - 0.05) < 0.001);
  assert.equal(listensToKey({}), true);
});

test('a width follows the points of its control', async () => {
  const left = new Float32Array(4000).fill(0.4), right = new Float32Array(4000).fill(0.2), audio = { sampleRate: 1000, channels: [left, right] };
  const out = await widthAudio(audio, { width: [{ sample: 0, value: 0 }, { sample: 4000, value: 200 }] }, none, 120, 1);
  assert.ok(Math.abs(out.channels[0][0] - out.channels[1][0]) < 0.001);          // width 0: both sides the same
  assert.ok(out.channels[0][3900] - out.channels[1][3900] > 0.35);               // near 200: twice as far apart
});

test('a melody note is marked as long as it sounds', () => {
  // c4 for 3 beats, e4 for 2: over the bar line
  const words = 'midi-clip a at 1 for 2 {\n  melody c4:3 e4:2 g4:3\n}\n', span = blockSpan(words, 'a');
  const at = (bar, cut) => melodyMarks(words, span, bar, 1, 4, false, ClipBars.ofBeats(4), cut).map((m) => words.slice(m.from, m.to));
  assert.deepEqual(at(2.1, false), ['e4:2']);
  assert.deepEqual(at(2.1, true), []);
});
