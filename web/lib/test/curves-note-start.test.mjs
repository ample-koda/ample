// Curves group 3 in the browser twins (CurvesNoteStartTests in the build): synth attack, decay, sustain and release and duck release are read at each
// note's start, limiter release per block of 512 samples. Two bars of 2 s at 16 kHz (tempo 120); auto(1:a, 3:b) is (a + b) / 2 at bar 2.
import assert from 'node:assert/strict';
import test from 'node:test';
import { renderSynthNotes } from '../synth-core.mjs';
import { duckAudio } from '../clientside-duck.mjs';
import { limiterAudio } from '../clientside-limiter.mjs';
import { sameSamples } from './sample-compare.mjs';

const rate = 16000, bar = 2 * rate;
const notes = [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 100 }, { bar: 2, beat: 0, beats: 1, pitch: 60, velocity: 100 }];
const part = (a, from, count) => Array.from(a.subarray(from, from + count));
const synth = (params) => renderSynthNotes(notes, { wave: 'sine', ...params }, rate, 1, 2, bar)[0];
const mono = (f) => { const x = new Float32Array(2 * bar); for (let i = 0; i < x.length; i++) x[i] = f(i); return { sampleRate: rate, channels: [x] }; };

for (const [name, first, last, middle] of [['attack', 10, 1000, 505], ['decay', 20, 600, 310], ['sustain', 90, 10, 50], ['release', 100, 700, 400]]) {
  test(`a synth ${name} curve is read at each note start`, () => {
    const base = name === 'release' ? {} : { release: '1 ms' };
    const curved = synth({ ...base, [name]: `auto(1:${first}, 3:${last})` }), atFirst = synth({ ...base, [name]: String(first) }), atMiddle = synth({ ...base, [name]: String(middle) });
    assert.notDeepEqual(part(atFirst, bar, bar), part(atMiddle, bar, bar));
    assert.deepEqual(part(curved, bar, bar), part(atMiddle, bar, bar));
    assert.deepEqual(part(curved, 0, bar / 2), part(atFirst, 0, bar / 2));
  });
}

test('a synth curve that holds the default plays as the parameter left out', () => {
  sameSamples(Array.from(synth({ attack: 'auto(1:10, 3:10)' })), Array.from(synth({})));
});

test('a duck release curve is read where each dip starts', async () => {
  const tone = mono((i) => 0.25 * Math.sin(2 * Math.PI * 440 * i / rate));
  const duck = async (release) => (await duckAudio(tone, { pattern: 'x...............', depth: '20 dB', release }, 120, null, 1)).channels[0];
  const curved = await duck('auto(1:100, 3:1900)'), atFirst = await duck('100 ms'), atMiddle = await duck('1000 ms');
  sameSamples(Array.from(await duck('auto(1:160, 3:160)')), Array.from(await duck(undefined)));
  assert.notDeepEqual(part(atFirst, bar, bar), part(atMiddle, bar, bar));
  assert.deepEqual(part(curved, bar, bar), part(atMiddle, bar, bar));
  assert.deepEqual(part(curved, 0, bar), part(atFirst, 0, bar));
});

test('a limiter release curve is read per block', async () => {
  const input = mono((i) => (i < rate / 10 ? 0.9 : 0.06) * Math.sin(2 * Math.PI * 300 * i / rate));
  const limit = async (release) => (await limiterAudio(input, { ceiling: '-12 dB', ...(release ? { release } : {}) }, null, null, 120, 1)).channels[0];
  sameSamples(Array.from(await limit('auto(1:100, 3:100)')), Array.from(await limit(undefined)));
  const level = (s) => { const from = rate / 10 + rate * 6 / 100, n = rate / 50; let e = 0; for (let i = from; i < from + n; i++) e += s[i] * s[i]; return Math.sqrt(e / n); };
  const fast = level(await limit('10 ms')), slow = level(await limit('50 ms')), curved = level(await limit('auto(1:10, 3:1000)'));
  assert.ok(fast > slow * 1.05, `the test can tell 10 ms (${fast}) from 50 ms (${slow})`);
  assert.ok(curved <= fast && curved > slow, `curve ${curved}: between 10 ms (${fast}) and 50 ms (${slow})`);
});
