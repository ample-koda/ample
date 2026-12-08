// #1830: what a sampler 2.0 hears of a note held over a bar line. Every way the browser gets notes was traced: a midi-clip or a pipeline whose notes carry a tie
// (`;tie=`, the ninth field) is refused by fetchClipNotes, so the built take plays it; a melody or chords never ties; a MIDI file (midiSourceEvents) gives one
// long note. The engine cuts that note at each bar line and marks the pieces after the first as tied (MidiSource in Renderers.cs), so the browser cuts it the same.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSampler2Channels, splitAtBars } from '../clientside-sampler-two.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const rate = 8000, samplesPerBar = 16000;
const wav = (values) => {
  const bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer), put = (at, t) => [...t].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
  values.forEach((v, i) => view.setInt16(44 + i * 2, v, true));
  return bytes;
};
const files = { 'tone.wav': wav(Array.from({ length: 40000 }, (_, i) => Math.round(Math.sin(i * 0.07) * 12000))) };
const render = (ties, mode, notes) => {
  const lines = ['sampler fx {', '  file tone.wav', '  root 60', `  mode ${mode}`, `  ties ${ties}`, '  amp { attack 1 ms  release 50 ms }', '}'];
  const out = renderSampler2Channels({ lines, header: 0, block: 'fx', specs, notes, files, rate, firstBar: 1, bars: 3, samplesPerBar, beatsPerBar: 4 });
  return out.left;
};
/** The first frame where two renders differ, or -1. */
const firstDifference = (a, b) => a.length !== b.length ? 0 : a.findIndex((v, i) => v !== b[i]);
// a note of a MIDI file held from beat 2 of bar 1 to beat 1 of bar 3, and the pieces the engine's midi block makes of it
const long = [{ bar: 1, beat: 2, beats: 7, pitch: 60, velocity: 100 }];
const pieces = [
  { bar: 1, beat: 2, beats: 2, pitch: 60, velocity: 100 }, { bar: 2, beat: 0, beats: 4, pitch: 60, velocity: 100, tie: true },
  { bar: 3, beat: 0, beats: 1, pitch: 60, velocity: 100, tie: true },
];

test('a note over bar lines is cut into tied pieces as the engine does', () => {
  assert.deepEqual(splitAtBars(long, 4), pieces);
  assert.deepEqual(splitAtBars(pieces, 4), pieces, 'pieces stay as they are');
});

for (const [ties, mode] of [['restrike', 'hold'], ['restrike', 'oneshot'], ['join', 'hold'], ['join', 'oneshot']]) {
  test(`ties ${ties}, mode ${mode}: a long note sounds as the engine's tied pieces`, () => {
    assert.equal(firstDifference(render(ties, mode, long), render(ties, mode, pieces)), -1);
  });
}

test('restrike strikes the note again at each bar line', () => {
  assert.notEqual(firstDifference(render('restrike', 'hold', long), render('join', 'hold', long)), -1);
});

test('the 1.x sampler cuts a long note the same way: restrike strikes each piece, join plays one note', async () => {
  const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
  await import('../clientside-sampler-worker.js');
  const tone = Float32Array.from({ length: 40000 }, (_, i) => Math.sin(i * 0.07) * 0.4);
  const play = (ties, notes) => {
    self.onmessage({ data: { channels: [tone.slice().buffer], sourceRate: rate, notes, params: { root: '60', mode: 'hold', ties }, sampleRate: rate, firstBar: 1, bars: 3, samplesPerBar } });
    return new Float32Array(self.message.channels[0]);
  };
  for (const ties of ['restrike', 'join']) assert.equal(firstDifference(play(ties, long), play(ties, pieces)), -1, ties);
  assert.notEqual(firstDifference(play('restrike', long), play('join', long)), -1);
  // a range: the same bars of the render from bar 1
  const range = (() => {
    self.onmessage({ data: { channels: [tone.slice().buffer], sourceRate: rate, notes: long, params: { root: '60', mode: 'oneshot' }, sampleRate: rate, firstBar: 2, bars: 2, samplesPerBar } });
    return new Float32Array(self.message.channels[0]);
  })();
  self.onmessage({ data: { channels: [tone.slice().buffer], sourceRate: rate, notes: long, params: { root: '60', mode: 'oneshot' }, sampleRate: rate, firstBar: 1, bars: 3, samplesPerBar } });
  const whole = new Float32Array(self.message.channels[0]);
  assert.ok(range.some((v) => v !== 0));
  assert.equal(firstDifference(range, whole.slice(samplesPerBar)), -1);
});
