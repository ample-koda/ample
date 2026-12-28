import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { sfzZones, sfzDrumKit } from '../sfz-twin.mjs';
import { EXACT } from '../sample-math.mjs';
import { sfzKeyReading, SOUND_LEGACY } from '../sound-words.mjs';
import { stepParams } from '../ample-steps.mjs';
import { blockParameters, previewSampler2 } from '../clientside-sampler-two.mjs';
import { resolveDrums } from '../../app/drum-folders.js';

// The note_offset and octave_offset of a <control> (spec-tests/sfz-paths/key-offsets.json): the C# test SfzKeyOffsetTests reads the same table.
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/sfz-paths/key-offsets.json', import.meta.url), 'utf8'));
const bytes = (text) => new TextEncoder().encode(text);
const files = (sfz, more = {}) => ({ 'k.sfz': bytes(sfz), 'a.wav': new Uint8Array(48), ...Object.fromEntries(Object.entries(more).map(([n, t]) => [n, bytes(t)])) });
const keys = (sfz, sfzKeys, more) => sfzZones({ files: files(sfz, more), rate: 44100, dry: true, maths: EXACT, sfzKeys }, 'k.sfz', 0).map((z) => [z.keyLo, z.keyHi, z.root]);
const voices = (sfz, sfzKeys, more) => sfzDrumKit({ files: files(sfz, more), rate: 44100, dry: true, sfzKeys }, 'k.sfz').regions.map((r) => r.name);

for (const c of cases) {
  test(`the keys: ${c.name}`, () => {
    const linux = c.linuxsampler ? 'linuxsampler' : 'moved';
    for (const [reading, column] of [['control', 'moved'], ['linuxsampler', linux], ['written', 'written']]) {
      assert.deepEqual(keys(c.sfz, reading, c.files), c[column], reading);
      assert.deepEqual(voices(c.sfz, reading, c.files), c[`${column}Voices`], reading);
    }
    assert.deepEqual(keys(c.sfz, undefined, c.files), c.written, 'a caller that says nothing has the reading of ample 3');
  });
}

test('a file whose regions are all off the keyboard has no usable region', () => {
  assert.throws(() => keys('<control> octave_offset=10 <region> sample=a.wav key=60', 'control'), /no usable/);
  assert.throws(() => voices('<control> octave_offset=10 <region> sample=a.wav key=60', 'control'), /no usable/);
});

test('the word of the block decides, else the version of the song', () => {
  assert.equal(sfzKeyReading({}, 4), 'control');
  assert.equal(sfzKeyReading({}, 3), 'written');
  assert.equal(sfzKeyReading({ 'sfz-keys': SOUND_LEGACY }, 4), 'written');
  assert.equal(sfzKeyReading({ 'sfz-keys': 'control' }, 3), 'control');
  assert.equal(sfzKeyReading({ 'sfz-keys': 'linuxsampler   # as my player' }, 4), 'linuxsampler');
  assert.equal(sfzKeyReading({ 'sfz-keys': 'linuxsampler' }, 3), 'linuxsampler');
  assert.equal(sfzKeyReading({ 'sfz-keys': 'other' }, 4), 'control', 'the check refuses it; it plays as the default');
  // a sampler is read from its lines
  const lines = ['composition "x" { ample 4 }', 'sampler s {', `  sfz-keys ${SOUND_LEGACY}   # kept`, '  sfz { file "k.sfz" }', '}'];
  assert.equal(sfzKeyReading(blockParameters(lines, 1), 4), 'written');
});

test('the steps from ample 3 write the word into a block that names an SFZ file', () => {
  const step = (type, params, version = 3) => stepParams(type, params, { version })['sfz-keys'];
  assert.equal(step('drums', { kit: 'samples/kit.sfz' }), SOUND_LEGACY);
  assert.equal(step('drums', { kit: '808', map: 'kick:samples/Kit.SFZ/kick' }), SOUND_LEGACY);
  assert.equal(step('bass', { set: 'samples/bass.sfz', 'sfz-keys': 'control' }), 'control');
  assert.equal(step('drums', { kit: 'samples/kit' }), undefined);
  assert.equal(step('drums', { kit: 'samples/kit.sfz' }, 4), undefined);
});

// a WAV of one channel at 8 kHz that holds one value
const wav = (value) => {
  const count = 800, bytes = new Uint8Array(44 + count * 2), view = new DataView(bytes.buffer), put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + count * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, 8000, true); view.setUint32(28, 16000, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, count * 2, true);
  for (let i = 0; i < count; i++) view.setInt16(44 + i * 2, value, true);
  return bytes;
};
const project = {
  'k.sfz': new TextEncoder().encode('<control> note_offset=2 <region> sample=a.wav key=36 <region> sample=b.wav key=38'), 'a.wav': wav(4000), 'b.wav': wav(12000),
};

// two <control>s: another pair of voices in every reading
const TWO = '<control> note_offset=2 <region> sample=a.wav key=36 <control> set_cc7=1 <region> sample=b.wav key=36';

test('the preview of a sampler moves the keys as its song says', async () => {
  const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
  const peak = async (ample, word) => {
    const lines = [`composition "s" { ample ${ample}  tempo 120 }`, 'sampler s {', ...(word ? [`  sfz-keys ${word}`] : []), '  sfz { file k.sfz }', '}'];
    const out = await previewSampler2({ lines, header: 1, block: 's', specs, notes: [{ bar: 1, beat: 0, beats: 1, pitch: 38, velocity: 127 }], rate: 8000, firstBar: 1, bars: 1,
      samplesPerBar: 16000, beatsPerBar: 4, load: async (name) => project[name] });
    return out.left.subarray(100, 700).reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  };
  const low = await peak(4), high = await peak(3);
  assert.ok(low > 0 && high > low * 2.5, `${low} ${high}`);
  assert.equal(await peak(4, SOUND_LEGACY), high);
  assert.equal(await peak(3, 'control'), low);
  // of two <control>s: control moves the last regions too, linuxsampler does not
  const kept = project['k.sfz'];
  project['k.sfz'] = bytes('<control> note_offset=2 <region> sample=a.wav key=60 <control> set_cc7=1 <region> sample=a.wav key=36 <region> sample=b.wav key=38');
  assert.equal(await peak(4), low);
  assert.equal(await peak(4, 'linuxsampler'), high);
  project['k.sfz'] = kept;
});

test('a drums block moves the keys of its kit as its song says, also when every reading is asked in turn', async (t) => {
  t.mock.method(globalThis, 'fetch', async (url) => {
    const bytes = project[new URL(url, 'http://x').searchParams.get('path')];
    return new Response(bytes ?? null, { status: bytes ? 200 : 404 });
  });
  const names = async (params, version) => (await resolveDrums({ kit: 'samples/../k.sfz', ...params }, 8000, undefined, { version })).folders[0].regions.map((r) => r.name);
  project['samples/../k.sfz'] = project['k.sfz'];
  assert.deepEqual(await names({}, 4), ['snare', 'snare']);
  assert.deepEqual(await names({}, 3), ['kick', 'snare']);
  assert.deepEqual(await names({ 'sfz-keys': SOUND_LEGACY }, 4), ['kick', 'snare']);
  assert.deepEqual(await names({}, 4), ['snare', 'snare']);
  // only the word changes: what was kept of one reading is not given to another
  project['samples/../k.sfz'] = bytes(TWO);
  for (const [word, want] of [['control', ['snare', 'snare']], ['linuxsampler', ['snare', 'kick']], [SOUND_LEGACY, ['kick', 'kick']], ['control', ['snare', 'snare']]]) {
    assert.deepEqual(await names({ 'sfz-keys': word }, 4), want, word);
  }
});
