import assert from 'node:assert/strict';
import test from 'node:test';
import { SynthVoice, renderSynthNotes, synthSettings } from '../synth-core.mjs';
import { renderSynthOne, SynthOneOutput } from '../synth-one.mjs';

const rate = 44100, samplesPerBar = 88200;
// the first index where two sample arrays differ (-1: none); a full array diff of a failing assert would build a text of many GB
const firstDiff = (a, b) => a.length !== b.length ? Math.min(a.length, b.length) : a.findIndex((v, i) => v !== b[i]);
const notes = [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 100 }, { bar: 1, beat: 2, beats: 0.5, pitch: 67, velocity: 80, pan: 40 }];

test('the preview render is the exact take over 32768, the same on both sides when no note is panned', () => {
  const params = { wave: 'saw', cutoff: '3000 Hz' }, [left, right] = renderSynthNotes([notes[0]], params, rate, 1, 1, samplesPerBar);
  const exact = renderSynthOne([notes[0]], params, { rate, samplesPerBar });
  assert.equal(firstDiff(left, Float32Array.from(exact.left, (v) => v / 32768)), -1);
  assert.equal(firstDiff(right, left), -1);
});

test('a note streamed in blocks of 128 samples gives the render\'s samples', () => {
  for (const params of [{ wave: 'saw', cutoff: '3000 Hz' }, { wave: 'square', cutoff: '20000 Hz', gain: '6 dB' }]) {
    const settings = synthSettings(params, rate), [left, right] = renderSynthNotes(notes, params, rate, 1, 1, samplesPerBar);
    const voices = notes.map((n) => ({ start: n.beat * 22050, voice: new SynthVoice(settings, { pitch: n.pitch, velocity: n.velocity, held: n.beats * 22050, pan: n.pan }) }));
    const output = new SynthOneOutput(settings), outL = new Float32Array(samplesPerBar), outR = new Float32Array(samplesPerBar);
    for (let at = 0; at < samplesPerBar; at += 128) {
      const n = Math.min(128, samplesPerBar - at), sumL = new Float64Array(n), sumR = new Float64Array(n), l = new Float32Array(n), r = new Float32Array(n);
      for (const v of voices) if (v.start < at + n && !v.voice.done) v.voice.process(sumL, sumR, Math.max(0, v.start - at), n, true);
      output.finish(sumL, sumR, l, r, n);
      outL.set(l, at); outR.set(r, at);
    }
    assert.equal(firstDiff(outL, left), -1);
    assert.equal(firstDiff(outR, right), -1);
  }
});

test('a note ends by itself after held + release samples', () => {
  const settings = synthSettings({ release: '200 ms' }, rate), voice = new SynthVoice(settings, { pitch: 60, velocity: 100, held: 1000 });
  assert.equal(voice.length, 1000 + Math.floor(200 * rate / 1000));
  const sumL = new Float64Array(voice.length + 10), sumR = new Float64Array(voice.length + 10);
  voice.process(sumL, sumR, 0, sumL.length);
  assert.ok(voice.done);
  assert.ok(sumL.slice(voice.length).every((v) => v === 0));
});

test('a range is the same bars of the render from bar 1, also with a tail over the range start', () => {
  const tail = [{ bar: 1, beat: 3, beats: 1, pitch: 57, velocity: 110 }, { bar: 2, beat: 1, beats: 1, pitch: 64, velocity: 90 }], params = { release: '400 ms' };
  const whole = renderSynthNotes(tail, params, rate, 1, 3, samplesPerBar), range = renderSynthNotes(tail, params, rate, 2, 2, samplesPerBar);
  assert.equal(firstDiff(range[0], whole[0].slice(samplesPerBar)), -1);
});

test('the preview reads the meter: in 3/4 a note on beat 2 starts at two thirds of the bar (58800; its first sample is 0, the attack starts there)', () => {
  const [left] = renderSynthNotes([{ bar: 1, beat: 2, beats: 0.5, pitch: 69, velocity: 127 }], { wave: 'square' }, rate, 1, 1, samplesPerBar, 3);
  const first = left.findIndex((v) => v !== 0);
  assert.equal(first, 58801);
});
