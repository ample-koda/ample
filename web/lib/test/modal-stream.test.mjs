// The live stream of the modal block (modal-stream.mjs, twin of ModalStream.cs): fed the notes of a take it gives the samples of the browser render
// (renderModal + toInt16, bit for bit with ModalRenderer.cs by the shared corpus of modal-twin.test.mjs), at any buffer size; a live note is the note
// struck at the next module block; a knob of the same shape reaches the sounding voice, another shape makes a new module.
import test from 'node:test';
import assert from 'node:assert/strict';
import { knobsOf, gainFactor, renderModal, toInt16, loadNodeSamples, DEFAULT_KNOBS } from '../modal-core.mjs';
import { ModalStream } from '../modal-stream.mjs';

const RATE = 44100, LENGTH = 3 * RATE;
const NOTES = [
  { start: 0, held: 30000, pitch: 57, velocity: 70 },
  { start: 22050, held: 22050, pitch: 64, velocity: 110 },
  { start: 55125, held: 16538, pitch: Math.fround(60.25), velocity: 40 },
  { start: 99225, held: 11025, pitch: 52, velocity: 90 },
];
const text = (o) => (name) => String(o[name] ?? '');

function take(k, gain, seed, notes = NOTES, rate = RATE, length = LENGTH) {
  const { left, right } = renderModal(k, notes, rate, seed, length);
  return [toInt16(left, gain), toInt16(right, gain)];
}

function play(stream, length, buffer) {
  const l = new Float32Array(length), r = new Float32Array(length);
  for (let at = 0; at < length; at += buffer) {
    const n = Math.min(buffer, length - at);
    stream.render(l.subarray(at, at + n), r.subarray(at, at + n), n);
  }
  return [Int16Array.from(l, (v) => v * 32768), Int16Array.from(r, (v) => v * 32768)];
}

const differ = (a, b) => { let d = 0; for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) d++; return d; };

const SHAPES = [
  {},
  { model: 'string', voices: '3', brightness: '80%', space: '120%', gain: '-6 dB' },
  { model: 'strings', voices: '2', legato: 'on', bow: '60%', strike: '20%', 'low-cut': '80 Hz' },
  { model: 'ominous', voices: '4', blow: '50%', serial: '1234', 'bow-speak': '40%', velocity: '30%' },
];

test('fed the notes of a take, the stream gives the take bit for bit at any buffer size', async () => {
  await loadNodeSamples();
  for (const shape of SHAPES) {
    const k = knobsOf(text(shape)), gain = gainFactor(shape.gain ?? '0'), seed = 1234567n;
    const [wl, wr] = take(k, gain, seed);
    assert.ok(wl.some((v) => v !== 0), JSON.stringify(shape));
    for (const buffer of [128, 777]) {
      const [l, r] = play(new ModalStream(RATE, k, seed, gain, NOTES, LENGTH), LENGTH, buffer);
      assert.equal(differ(l, wl), 0, `left ${JSON.stringify(shape)} ${buffer}`);
      assert.equal(differ(r, wr), 0, `right ${JSON.stringify(shape)} ${buffer}`);
    }
  }
});

test('at 48 kHz and at the module rate too', async () => {
  await loadNodeSamples();
  for (const rate of [48000, 32000]) {
    const k = knobsOf(text({ voices: '2', 'low-cut': '40 Hz' })), gain = gainFactor('0'), length = rate;
    const notes = [{ start: 100, held: rate / 2, pitch: 62, velocity: 100 }];
    const [wl, wr] = take(k, gain, 7, notes, rate, length);
    const [l, r] = play(new ModalStream(rate, k, 7, gain, notes, length), length, 128);
    assert.equal(differ(l, wl) + differ(r, wr), 0, String(rate));
  }
});

test('a live note is the note struck at the next module block', async () => {
  await loadNodeSamples();
  const k = { ...DEFAULT_KNOBS, voices: 2 }, gain = gainFactor('0'), length = RATE;
  // the note-on waits for the module's next block: after 2205 frames the module has run up to the last tap of frame 2204
  const live = new ModalStream(RATE, k, 3, gain);
  const l = new Float32Array(length), r = new Float32Array(length);
  live.render(l.subarray(0, 2205), r.subarray(0, 2205), 2205);
  const block = live.module.position / 16;
  live.noteOn(60, 100);
  live.render(l.subarray(2205), r.subarray(2205), length - 2205);
  assert.ok(l.some((v) => v !== 0));
  // the same note in a take, at the first frame whose module block is that block
  const at = Math.ceil((block * 16 * RATE) / 32000);
  assert.equal(Math.floor(Math.floor((at * 32000) / RATE) / 16), block);
  const [wl] = take(k, gain, 3, [{ start: at, held: length * 2, pitch: 60, velocity: 100 }], RATE, length);
  const got = Int16Array.from(l, (v) => v * 32768);
  assert.equal(differ(got, wl), 0);
});

test('a knob of the same shape reaches the sounding voice; another voice count starts a new module', async () => {
  await loadNodeSamples();
  const k = knobsOf(text({ voices: '2', brightness: '40%' })), gain = gainFactor('0');
  const stream = new ModalStream(RATE, k, 9, gain, NOTES, LENGTH);
  const l = new Float32Array(LENGTH), r = new Float32Array(LENGTH);
  stream.render(l.subarray(0, 10000), r.subarray(0, 10000), 10000);
  const module = stream.module;
  stream.settings(knobsOf(text({ voices: '2', brightness: '90%' })), gain);
  assert.equal(stream.module, module);
  stream.render(l.subarray(10000, 14000), r.subarray(10000, 14000), 4000);
  const [wl] = take(k, gain, 9);
  const got = Int16Array.from(l.subarray(0, 14000), (v) => v * 32768);
  assert.equal(differ(got.subarray(0, 10000), wl.subarray(0, 10000)), 0);
  assert.ok(differ(got.subarray(10000), wl.subarray(10000, 14000)) > 0);
  stream.settings(knobsOf(text({ voices: '3' })), gain);
  assert.notEqual(stream.module, module);
});
