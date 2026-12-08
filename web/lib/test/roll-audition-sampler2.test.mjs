// The piano roll auditions a note of a sampler 2.0 with what that note really plays (owner 2026-12-07): its slice or its zone, through the twin of the 2.0
// engine, not the whole file through the 1.x sampler and not the sketch voice.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { selectPreviewVoice } from '../clientside-note-preview.mjs';
import { auditionSampler2, renderSampler2Channels } from '../clientside-sampler-two.mjs';
import { rollVoiceKey } from '../roll-instrument.mjs';
import { sameSamples } from './sample-compare.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const rate = 8000, samplesPerBar = 16000;
const wav = (values) => {
  const bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer), put = (at, t) => [...t].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
  values.forEach((v, i) => view.setInt16(44 + i * 2, v, true));
  return bytes;
};
// four parts of 2000 frames, each a tone of its own frequency: a slice is told apart by its frequency
const freqs = [200, 400, 800, 1600];
const parts = wav(Array.from({ length: 8000 }, (_, i) => Math.round(Math.sin(2 * Math.PI * freqs[Math.floor(i / 2000)] * i / rate) * 12000)));
const low = wav(Array.from({ length: 8000 }, (_, i) => Math.round(Math.sin(2 * Math.PI * 300 * i / rate) * 12000)));
const high = wav(Array.from({ length: 8000 }, (_, i) => Math.round(Math.sin(2 * Math.PI * 1000 * i / rate) * 9000)));
const files = { 'parts.wav': parts, 'low.wav': low, 'high.wav': high };
const load = async (name) => { if (!files[name]) throw new Error(`no ${name}`); return files[name]; };

const sliced = ['sampler chop {', '  file parts.wav', '  root 60', '  slices { count 4  first-key 60 }', '  amp { attack 0 ms  release 10 ms }', '}'];
const zoned = ['sampler keys {', '  zone 1 { file low.wav  keys 0-63  root 60 }', '  zone 2 { file high.wav  keys 64-127  root 64 }', '  amp { attack 0 ms  release 10 ms }', '}'];

// the dominant frequency of a stretch, by counting rising zero crossings
const frequency = (samples, from, count) => {
  let crossings = 0;
  for (let i = from + 1; i < from + count; i++) if (samples[i - 1] < 0 && samples[i] >= 0) crossings++;
  return crossings * rate / count;
};

test('a sampler with sections is auditioned by the 2.0 twin, a plain sampler by the 1.x renderer', () => {
  assert.equal(selectPreviewVoice({ node: { tpl: 'sampler', params: { file: 'a.wav' }, hasSections: true } }).kind, 'sampler2');
  assert.equal(selectPreviewVoice({ node: { tpl: 'sampler', params: { file: 'a.wav' } } }).kind, 'sampler');
});

test('a note of a sliced sampler auditions its own slice, the same frames the song plays for it', async () => {
  for (const [k, hz] of freqs.entries()) {
    const note = { pitch: 60 + k, velocity: 100 };
    const heard = await auditionSampler2({ load, lines: sliced, header: 0, block: 'chop', specs, note, beats: 0.25, rate, samplesPerBar, beatsPerBar: 4, bars: 1 });
    assert.ok(Math.abs(frequency(heard.left, 100, 1600) - hz) < hz * 0.1, `slice ${k + 1} at ${hz} Hz`);
    // the song's render of the same note at bar 1
    const song = renderSampler2Channels({
      lines: sliced, header: 0, block: 'chop', specs, notes: [{ bar: 1, beat: 0, beats: 0.25, ...note }],
      files: { 'parts.wav': parts }, rate, firstBar: 1, bars: 1, samplesPerBar, beatsPerBar: 4,
    });
    sameSamples(heard.left, song.left);
  }
});

test('a note of a sampler with zones auditions the zone its key falls in', async () => {
  const lowNote = await auditionSampler2({ load, lines: zoned, header: 0, block: 'keys', specs, note: { pitch: 60, velocity: 100 }, beats: 0.5, rate, samplesPerBar, beatsPerBar: 4, bars: 1 });
  const highNote = await auditionSampler2({ load, lines: zoned, header: 0, block: 'keys', specs, note: { pitch: 64, velocity: 100 }, beats: 0.5, rate, samplesPerBar, beatsPerBar: 4, bars: 1 });
  assert.ok(Math.abs(frequency(lowNote.left, 100, 1600) - 300) < 30);
  assert.ok(Math.abs(frequency(highNote.left, 100, 1600) - 1000) < 100);
});

test('the cached voice of a note changes when the sections of the block change', () => {
  const route = { node: { id: 'chop', tpl: 'sampler', params: { file: 'parts.wav' }, hasSections: true }, chain: [] }, note = { pitch: 60, velocity: 100, length: 96 };
  const a = rollVoiceKey(route, {}, note, 120, 44100, sliced.join('\n'));
  const b = rollVoiceKey(route, {}, note, 120, 44100, sliced.join('\n').replace('count 4', 'count 8'));
  assert.notEqual(a, b);
});

test('the roll audition of a sampler 2.0 folds to mono for `channels mono`, as the song preview does (reviewer P3)', async () => {
  const { rollSampler2 } = await import('../clientside-sampler-two.mjs');
  const args = { load, lines: sliced, header: 0, block: 'chop', specs, note: { pitch: 61, velocity: 100 }, beats: 0.25, rate, samplesPerBar, beatsPerBar: 4, bars: 1 };
  const stereo = await auditionSampler2(args);
  const plain = await rollSampler2(args);
  assert.equal(plain.length, 2);
  assert.deepEqual([plain[0], plain[1]], [stereo.left, stereo.right]);
  const mono = await rollSampler2({ ...args, channels: 'mono' });
  assert.equal(mono.length, 1);
  sameSamples(mono[0], Float32Array.from(stereo.left, (v, i) => (v + stereo.right[i]) * 0.5));
  // the roll uses this path: the 2.0 branch goes through rollSampler2 with the block's channels
  const source = readFileSync(new URL('../../app/roll-preview.js', import.meta.url), 'utf8');
  assert.match(source, /rollSampler2\(\{[^}]*channels: params\.channels \}\)/);
});

test('the sections key of the roll is read once per song text, and a change of a section gives another key (reviewer P3)', async () => {
  const { createSectionsKeys } = await import('../clientside-sampler-two.mjs');
  const { blockSections } = await import('../synth-editing.mjs');
  const keys = createSectionsKeys(), text = sliced.join('\n');
  const first = keys.key(text, 0);
  assert.equal(first, JSON.stringify(blockSections(sliced, 0)));
  const lines = keys.lines(text);
  for (let i = 0; i < 50; i++) assert.equal(keys.key(text, 0), first);
  assert.equal(keys.lines(text), lines, 'the same song text is not split again');
  const changed = text.replace('count 4', 'count 8');
  assert.notEqual(keys.key(changed, 0), first);
  assert.notEqual(keys.lines(changed), lines);
  // the roll keys its voices through this cache, not a parse per scheduled note
  const source = readFileSync(new URL('../../app/roll-preview.js', import.meta.url), 'utf8');
  assert.match(source, /sections\.key\(S\.doc\.text, header\)/);
  assert.doesNotMatch(source, /JSON\.stringify\(blockSections/);
});
