import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { widthAudio } from '../clientside-width.mjs';
import { sameSamples } from './sample-compare.mjs';

test('width preserves the center image, folds to mono and leaves mono input unchanged', async () => {
  const signal = new AbortController().signal, audio = { sampleRate: 1, channels: [Float32Array.of(1), Float32Array.of(-1)] };
  const center = await widthAudio(audio, { width: '100' }, signal), mono = await widthAudio(audio, { width: '0' }, signal);
  sameSamples([...center.channels[0]], [...audio.channels[0]]);
  sameSamples([...center.channels[1]], [...audio.channels[1]]);
  assert.deepEqual([...mono.channels[0]], [0]);
  assert.deepEqual([...mono.channels[1]], [0]);
  const single = { sampleRate: 1, channels: [Float32Array.of(0.5)] };
  assert.equal(await widthAudio(single, { width: '200' }, signal), single);
});

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/width.json', import.meta.url), 'utf8')).sections;
const wide = (frames, fn) => ({ sampleRate: 44100, channels: [Float32Array.from({ length: frames }, (_, i) => fn(i)[0]), Float32Array.from({ length: frames }, (_, i) => fn(i)[1])] });

test('width 2.0: width up to 1000, a mid level and a side level (exact values)', async () => {
  const audio = wide(4, () => [0.3, 0.1]), run = (sections) => widthAudio(audio, { $sections: sections }, undefined, 120, 1, { specs });
  const [l, r] = (await run('image { width 300  mid 50  side 200 }')).channels;
  // mid 0.2 * 0.5, side 0.1 * 3 * 2
  assert.ok(Math.abs(l[0] - (0.1 + 0.6)) < 1e-6 && Math.abs(r[0] - (0.1 - 0.6)) < 1e-6);
  const folded = await run('image { width 0 }');
  assert.ok(Math.abs(folded.channels[0][0] - 0.2) < 1e-6 && Math.abs(folded.channels[1][0] - 0.2) < 1e-6);
  await assert.rejects(run('image { width 1200 }'), /outside 0 to 1000|is a number from 0 to 1000/);
});

test('width 2.0: mono-below takes the side signal out of the lows and leaves the highs', async () => {
  const side = (hz) => wide(44100, (i) => { const v = Math.sin(2 * Math.PI * hz * i / 44100) * 0.3; return [v, -v]; });
  const level = async (hz, sections) => {
    const out = (await widthAudio(side(hz), { $sections: sections }, undefined, 120, 1, { specs })).channels[0];
    return Math.max(...out.slice(20000).map(Math.abs));
  };
  assert.ok(await level(50, 'image { mono-below 400 Hz }') < 0.1);   // two one-pole low-passes subtracted: about 12 dB per octave
  assert.ok(await level(5000, 'image { mono-below 400 Hz }') > 0.29);
  assert.ok(await level(50, 'image { width 100 }') > 0.29);
});
