// #2018 review of #1813: the pre-roll of a range render follows the notes that really sound into the range, is checked against the working-set limit before it
// renders (a long chain falls back to the built take), and finds its bar in one pass.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { preRollBar } from '../pre-roll.mjs';
import { beatFrames } from '../note-frames.mjs';
import { renderSynthNotes } from '../synth-core.mjs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';

const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
await import('../clientside-pitched-samples-worker.js');
const pitchedWorker = self.onmessage;
await import('../clientside-guitar-worker.js');
const guitarWorker = self.onmessage;
await import('../clientside-sampler-worker.js');
const samplerWorker = self.onmessage;

const worstDifference = (whole, range, offset) => {
  let most = 0;
  for (let c = 0; c < whole.length; c++) for (let i = 0; i < range[c].length; i++) most = Math.max(most, Math.abs(range[c][i] - whole[c][i + offset]));
  return most;
};

// a note every bar, held the whole bar and ringing on: one chain from bar 1 to a one-bar range at the end of a long song
const longSong = 200, rate = 44100, samplesPerBar = 88200;
const chain = Array.from({ length: longSong }, (_, i) => ({ bar: i + 1, beat: 0, beats: 4, pitch: 48 + (i % 12), velocity: 100, pan: 0 }));

test('plain synth: a pre-roll over the working-set limit falls back before it renders', () => {
  assert.throws(() => renderSynthNotes(chain, { wave: 'saw', release: '200', gain: '0' }, rate, longSong, 1, samplesPerBar), /working-set limit/);
});

test('pitched sample set: a pre-roll over the working-set limit falls back before it renders', () => {
  self.message = null;
  pitchedWorker({ data: { exact: true, samples: [{ pitch: 60, sourceRate: rate, data: new Float32Array(4410).fill(0.1).buffer }], notes: chain, mode: 'piano', gainDb: 0,
    sampleRate: rate, firstBar: longSong, bars: 1, samplesPerBar } });
  assert.match(self.message?.error ?? '', /working-set limit/);
});

test('sampler: a pre-roll over the working-set limit falls back before it renders', () => {
  self.message = null;
  samplerWorker({ data: { channels: [new Float32Array(4410).fill(0.1).buffer], sourceRate: rate, notes: chain, params: { root: '60', mode: 'hold', release: '30' },
    sampleRate: rate, firstBar: longSong, bars: 1, samplesPerBar } });
  assert.match(self.message?.error ?? '', /working-set limit/);
});

const small = 8000, bar = 16000, ringing = Float32Array.from({ length: 40000 }, (_, i) => Math.sin(i * 0.05) * 0.5);
const strum = (strums, firstBar, bars, extra = {}) => {
  guitarWorker({ data: { samples: [40, 47, 52, 55, 59, 64].map((pitch) => ({ pitch, sourceRate: small, samples: ringing.slice().buffer })),
    notes: [1, 2, 3, 4].map((b) => [60, 64, 67].map((pitch) => ({ bar: b, beat: 0, pitch }))).flat(), params: { voicing: 'open', stagger: 10, gain: 0, ...extra },
    sampleRate: small, firstBar, bars, samplesPerBar: bar, strums, activeBars: [1, 2, 3, 4], stepsPerBar: 16 } });
  assert.ok(!self.message.error, self.message.error);
  return [new Float32Array(self.message.channels[0])];
};

test('guitar: a stroke rings over a chord bar with an empty pattern into the range', () => {
  const strums = ['D...............', '................', 'D...............', '................'];
  const whole = strum(strums, 1, 4), range = strum(strums, 3, 2);
  assert.ok(range[0].subarray(0, 400).some((v) => Math.abs(v) > 1e-3), 'the ring of bar 1 is heard at the range start');
  assert.equal(worstDifference(whole, range, 2 * bar), 0);
});

test('guitar: every string of a staggered stroke sounds (the stagger is in whole frames)', () => {
  // 22 ms at 8000 Hz is 176 frames; 22.05 ms is 176.4 frames, truncated to 176 as the engine does: the late strings were silent with a fractional start
  const strums = ['D...............'], one = strum(strums, 1, 1, { stagger: 22.05 }), two = strum(strums, 1, 1, { stagger: 22 });
  assert.equal(worstDifference(one, two, 0), 0);
});

test('guitar: a long ring before the range is checked against the working-set limit', () => {
  // a low chord from a high sample rings 32 times the sample: a pre-roll of most of the song
  const high = Float32Array.from({ length: 600000 }, (_, i) => Math.sin(i * 0.01) * 0.5), bars = 200;
  self.message = null;
  guitarWorker({ data: { samples: [{ pitch: 100, sourceRate: rate, samples: high.buffer }], notes: [{ bar: 1, beat: 0, pitch: 40 }, { bar: bars, beat: 0, pitch: 40 }],
    params: { voicing: 'power', stagger: 0, gain: 0 }, sampleRate: rate, firstBar: bars, bars: 1, samplesPerBar, strums: ['D...............', ...Array(bars).fill('................')],
    activeBars: Array.from({ length: bars }, (_, i) => i + 1), stepsPerBar: 16 } });
  assert.match(self.message?.error ?? '', /working-set limit/);
});

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const synth2 = (body, notes, firstBar, bars, extra = {}) => renderSynth2Channels({ lines: ['synth lead {', ...body, '}'], header: 0, block: 'lead', specs: template.sections,
  notes, rate: small, firstBar, bars, samplesPerBar: bar, beatsPerBar: 4, bpm: 120, ...extra });
const sameBars = (body, notes, firstBar, total, extra) => {
  const whole = synth2(body, notes, 1, total, extra), range = synth2(body, notes, firstBar, total - firstBar + 1, extra);
  return worstDifference([whole.left, whole.right], [range.left, range.right], (firstBar - 1) * bar);
};

test('synth 2.0: the start offset moves a note before the range into it', () => {
  // the note ends 2400 frames before bar 3, past the estimated tail (10 ms x 4 + 250 ms); the offset of 3000 frames starts it later, so it sounds in bar 3
  const notes = [{ bar: 2, beat: 3, beats: 0.4, pitch: 50, velocity: 100 }, { bar: 3, beat: 2, beats: 1, pitch: 60, velocity: 100 }];
  assert.equal(sameBars(['  voice { start-offset 3000 }', '  osc 1 { wave saw }', '  amp { release 10 ms }'], notes, 3, 4), 0);
});

test('synth 2.0: rounding on the song clock moves a late note into the range', () => {
  // on the song clock bar 40 starts 39 x 0.9 frames after the grid of whole frames: a nectar tail that ends on the grid just before bar 41 still sounds in it
  const exact = bar + 0.9, tail = Math.ceil((10 * 4 + 250) * small / 1000) + 1, beats = 0.5;
  const beat = 4 - beats - (tail + 10) / (bar / 4);
  const notes = [{ bar: 40, beat, beats, pitch: 50, velocity: 100 }, { bar: 41, beat: 2, beats: 1, pitch: 60, velocity: 100 }];
  assert.ok(39 * bar + beatFrames(beat, bar, 4) + beatFrames(beats, bar, 4) + tail <= 40 * bar, 'the grid estimate ends before the range');
  assert.equal(sameBars(['  voice { start-rounding nearest }', '  osc 1 { wave saw }', '  amp { release 10 ms  note-end nectar }'], notes, 41, 41, { exactSamplesPerBar: exact }), 0);
});

/** The pre-roll as #1813 first found it: pass after pass over every note until the start stops moving. */
const reference = (notes, firstBar, spb, tailFrames) => {
  let from = (firstBar - 1) * spb;
  const spans = notes.filter((n) => n.bar < firstBar).map((n) => { const s = (n.bar - 1) * spb + beatFrames(n.beat, spb, 4); return [s, s + Math.max(1, beatFrames(n.beats, spb, 4)) + tailFrames]; });
  for (let moved = true; moved;) { moved = false; for (const [s, e] of spans) if (s < from && e > from) { from = s; moved = true; } }
  return Math.max(1, Math.min(firstBar, Math.floor(from / spb) + 1));
};

test('the one-pass pre-roll finds the same bar as pass after pass', () => {
  let seed = 7;
  const random = () => { seed = (seed * 1103515245 + 12345) % 2147483648; return seed / 2147483648; };
  for (let round = 0; round < 300; round++) {
    const note = () => ({ bar: 1 + Math.floor(random() * 12), beat: Math.floor(random() * 16) / 4, beats: Math.floor(1 + random() * 24) / 4, pitch: 60 });
    const notes = Array.from({ length: 1 + Math.floor(random() * 30) }, note);
    const firstBar = 1 + Math.floor(random() * 13), tailFrames = Math.floor(random() * 3) * 3000;
    assert.equal(preRollBar(notes, { firstBar, samplesPerBar: 16000, tailFrames }), reference(notes, firstBar, 16000, tailFrames), JSON.stringify({ notes, firstBar, tailFrames }));
  }
});

test('20,000 notes in one rising chain: the pre-roll takes one pass', () => {
  const notes = Array.from({ length: 20000 }, (_, i) => ({ bar: 1 + Math.floor(i / 16), beat: (i % 16) / 4, beats: 1, pitch: 60 }));
  const started = performance.now(), from = preRollBar(notes, { firstBar: 1251, samplesPerBar, tailFrames: 1000 }), took = performance.now() - started;
  assert.equal(from, 1);
  // test-pattern-ok: about 36 ms alone, the pass-after-pass reading it guards took 1,400 ms: 1 s is a 28x margin over the fix
  assert.ok(took < 1000, `${took.toFixed(0)} ms (pass after pass took about 1,400 ms)`);
});

test('guitar: a stroke in the range rings over the range end as in the take (no fade at the end of the range)', () => {
  // the last stroke of bar 2 rings into bar 3: a render of bars 1 to 2 faded it at the end of bar 2, the take does not
  const strums = ['D.......D.......'];
  const whole = strum(strums, 1, 4), range = strum(strums, 2, 1);
  assert.equal(worstDifference(whole.map((channel) => channel.subarray(0, 2 * bar)), range, bar), 0);
});
