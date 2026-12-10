// The browser twin of the mda-piano block: the shared corpus of MdaPianoCorpusTests.cs bit for bit, and the live stream (mda-piano-stream.mjs) against the
// render: the notes of a take give its samples at any buffer size, a live note sounds, new knobs keep the piano that sounds.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { corpus, renderCase, textOf, notesOf } from './mda-piano-corpus.mjs';
import { knobsOf, outputGain, toSample, ln, renderMdaPiano, loadNodeWaves } from '../mda-piano-core.mjs';
import { MdaPianoStream } from '../mda-piano-stream.mjs';
import { sameSamples } from './sample-compare.mjs';

test('every case of the shared corpus gives the hash of C#', async () => {
  for (const c of corpus().cases) {
    const { hash } = await renderCase(c);
    assert.equal('0x' + hash.toString(16).padStart(8, '0'), c.hash, c.name);
  }
});

test('the logarithm is the logarithm', () => {
  for (const x of [0.0078, 0.5, 1, 0.99, 2.718281828459045, 1e-6]) assert.ok(Math.abs(ln(x) - Math.log(x)) < 1e-14 * Math.max(1, Math.abs(Math.log(x))), String(x));
});

// the take's 16-bit samples / 32768, as the stream gives them
function take(c) {
  const text = textOf(c.text), gain = outputGain(text), { left, right } = renderMdaPiano(knobsOf(text), notesOf(c), c.rate, c.length);
  return [Float32Array.from(left, (v) => toSample(v, gain) / 32768), Float32Array.from(right, (v) => toSample(v, gain) / 32768)];
}

function play(stream, frames, buffer) {
  const left = new Float32Array(frames), right = new Float32Array(frames);
  for (let at = 0; at < frames; at += buffer) {
    const n = Math.min(buffer, frames - at);
    stream.render(left.subarray(at, at + n), right.subarray(at, at + n), n);
  }
  return [left, right];
}

test('the live stream fed the notes of a take gives its samples at any buffer size', async () => {
  await loadNodeWaves();
  for (const c of corpus().cases.filter((x) => !x.same)) {
    const want = take(c), text = textOf(c.text);
    for (const buffer of [128, 777]) {
      const [left, right] = play(new MdaPianoStream(c.rate, knobsOf(text), outputGain(text), notesOf(c), c.length), c.length, buffer);
      sameSamples(left, want[0], `${c.name} left at ${buffer}`);
      sameSamples(right, want[1], `${c.name} right at ${buffer}`);
    }
  }
});

test('a live note is the note of a take struck at the same frame', async () => {
  await loadNodeWaves();
  const text = textOf({}), knobs = knobsOf(text), gain = outputGain(text), at = 1000;
  const want = play(new MdaPianoStream(44100, knobs, gain, [{ start: at, held: 6000, pitch: 64, velocity: 100 }], 12000), 12000, 12000);
  const live = new MdaPianoStream(44100, knobs, gain);
  const [l1, r1] = play(live, at, at);
  live.noteOn(64, 100);
  const [l2, r2] = play(live, 6000, 128);
  live.noteOff(64);
  const [l3, r3] = play(live, 5000, 128);
  sameSamples(Float32Array.of(...l1, ...l2, ...l3), want[0], 'left');
  sameSamples(Float32Array.of(...r1, ...r2, ...r3), want[1], 'right');
  assert.ok(want[0].some((v) => Math.abs(v) > 0.05));
});

test('new knobs keep the piano that sounds and reach the next release', async () => {
  await loadNodeWaves();
  const c = { rate: 44100, length: 20000, text: { release: '20 %' }, notes: [[0, 8000, 60, 100]] };
  const text = textOf(c.text), want = take(c);
  const stream = new MdaPianoStream(44100, knobsOf(text), outputGain(text), notesOf(c), c.length);
  const [l1] = play(stream, 4000, 128);
  stream.settings(knobsOf(textOf({ release: '95 %' })), outputGain(text));
  const [l2] = play(stream, 16000, 128);
  sameSamples(Float32Array.of(...l1, ...l2.subarray(0, 4000)), want[0].subarray(0, 8000), 'the same until the release');
  assert.notDeepEqual([...l2.subarray(4000)], [...want[0].subarray(8000)]);   // sample-compare-ok: proves that the tails differ, not that they match
});
