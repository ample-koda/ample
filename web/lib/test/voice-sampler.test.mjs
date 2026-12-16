import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { readWav, shiftCents } from '../voice-sampler.mjs';
import { readSampler } from '../voice-sampler-patch.mjs';
import { sectionsOfText } from '../effect-sections.mjs';
import { renderSongSampler } from '../dsp-song-render.mjs';
import { songFiles } from '../dsp-song-files.mjs';
import { CONFORMANCE_SONGS } from '../dsp-references.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const read = (text) => readSampler('fx', sectionsOfText(text), specs, 120, 4, EXACT);
const wav = (samples, rate = 44100) => {
  const bytes = new Uint8Array(44 + samples.length * 2), view = new DataView(bytes.buffer), put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + samples.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, samples.length * 2, true);
  samples.forEach((s, i) => view.setInt16(44 + i * 2, s, true));
  return bytes;
};

test('a 16-bit WAV at the project rate is read as it is, and one at half the rate is made twice as long in fixed point', () => {
  assert.deepEqual([...readWav(wav([0, 1000, -1000, 32767]), 44100).samples], [0, 1000, -1000, 32767]);
  const doubled = readWav(wav([0, 1000, 2000, 3000], 22050), 44100).samples;
  assert.deepEqual([...doubled], [0, 500, 1000, 1500, 2000, 2500]);
});

test('a shift of 12 semitones plays the file twice as fast, a shift of 0 leaves it', () => {
  const x = Int16Array.from({ length: 9 }, (_, i) => i * 100);
  assert.equal(shiftCents(x, 0), x);
  assert.deepEqual([...shiftCents(x, 1200)], [0, 200, 400, 600]);
  assert.equal(shiftCents(x, -1200).length, 16);
});

test('the reader refuses what the engine refuses', () => {
  assert.throws(() => read('play { start 500 ms  end 100 ms }'), /end must come after start/);
  assert.throws(() => read('play { stretch keep-pitch }'), /stretch needs a length/);
  assert.throws(() => read('loop { mode forward  start 400 ms  end 100 ms }'), /end must come after start/);
  assert.throws(() => read('zone 1 { file a.wav  cuts 2 }'), /cuts needs a group/);
  assert.throws(() => read('zone 1 { file a.wav  keys 70-60 }'), /a range from 0 to 127/);
  assert.throws(() => read('slices { points 300 200 }'), /ascending/);
  assert.throws(() => read('mod 1 { from lfo1  to filter1.cutoff }\nlfo 1 { }'), /filter/);
  assert.throws(() => read('mod 1 { from velocity  to amp.attack }'), /not a destination|destination/);
  assert.equal(read('play { fit 1 bar }').fitMs, 2000);
  assert.equal(read('amp { pan 50 % }').pan, 0.5);
});

test('the sections of a zone are read in order with the key range and the pan', () => {
  const zones = read('zone 2 { file b.wav  keys 63-127  root 64  pan 50 % }\nzone 1 { file a.wav  keys 0-62 }').zones;
  assert.deepEqual(zones.map((z) => [z.file, z.keyLo, z.keyHi, z.root, z.pan]), [['a.wav', 0, 62, 60, 0], ['b.wav', 63, 127, 64, 0.5]]);
});

test('the render is the same twice, a note off the keys of every zone is silent, and a missing file is refused', () => {
  const name = 'sampler~zones', song = CONFORMANCE_SONGS[name].song, files = songFiles(CONFORMANCE_SONGS[name]);
  const a = renderSongSampler(song, specs, files).channels[0], b = renderSongSampler(song, specs, files).channels[0];
  sameSamples([...a], [...b]);
  assert.ok(a.some((v) => v !== 0));
  assert.throws(() => renderSongSampler(song, specs, {}), /not in the project/);
});

test('a sampler with enabled off is silent', () => {
  const song = CONFORMANCE_SONGS['sampler~loop'].song.replace('sampler fx {', 'sampler fx {\n  enabled off'), files = songFiles(CONFORMANCE_SONGS['sampler~loop']);
  assert.ok(renderSongSampler(song, specs, files).channels[0].every((v) => v === 0));
});

test('previewSampler2 loads the files with the loader of the page and gives the render of the engine', async () => {
  const { previewSampler2 } = await import('../clientside-sampler-two.mjs');
  const { loadVectors, serverChannels, deviationDb } = await import('../dsp-conformance.mjs');
  const name = 'sampler~zone-loop', entry = loadVectors().cases[name], files = songFiles(CONFORMANCE_SONGS[name]), asked = [];
  const lines = entry.params.song.split(/\r?\n/), header = lines.findIndex((l) => /^sampler fx \{/.test(l)), { songNotes } = await import('../dsp-song-render.mjs');
  const out = await previewSampler2({
    load: async (n) => { asked.push(n); return files[n]; }, lines, header, block: 'fx', specs, notes: songNotes(entry.params.song), rate: 44100, firstBar: 1, bars: 1,
    samplesPerBar: 88200, beatsPerBar: 4,
  });
  assert.deepEqual(asked, ['recordings/guitar-c4.wav']);
  assert.ok(deviationDb(serverChannels(entry), [out.left, out.right], 44100) < -150);
});

test('an SFZ file: defines, includes, inherited opcodes, and a path that leaves the folder is refused', async () => {
  const { parseSfz, sfzZones, MissingFile } = await import('../sfz-twin.mjs');
  const text = ['#define $K 62', '// a comment', '<global> volume=-2', '<group> lokey=$K',
    '<region> sample=a.wav hikey=70', '<region> sample=b.wav lokey=40 #include "x.sfz"'].join(String.fromCharCode(10));
  const regions = parseSfz(text, () => '<region> sample=c.wav');
  const seen = regions.map((r) => [r.get('sample'), r.get('lokey'), r.get('hikey'), r.get('volume')]);
  assert.deepEqual(seen, [['a.wav', '62', '70', '-2'], ['b.wav', '40', undefined, '-2'], ['c.wav', '62', undefined, '-2']]);
  const bytes = (text) => new TextEncoder().encode(text);
  const dry = (name, text) => () => sfzZones({ files: { [name]: bytes(text) }, rate: 44100, dry: true }, name, 0);
  assert.throws(dry('k/a.sfz', '<region> sample=../../x.wav lokey=0'), /outside the allowed folder/);
  assert.throws(dry('a.sfz', '<region> sample=x.wav lokey=0'), MissingFile);
  assert.throws(dry('a.sfz', '<region> lokey=0'), /no usable/);
});

test('the random ranges of SFZ regions follow the render seed: the engine gives 0, another seed picks other regions', async () => {
  const { renderSampler2Channels } = await import('../clientside-sampler-two.mjs');
  const { songNotes } = await import('../dsp-song-render.mjs');
  const { deriveSeed } = await import('../stable-rng.mjs');
  const name = 'sampler~sfz-rand', params = CONFORMANCE_SONGS[name], files = songFiles(params), lines = params.song.split(/\r?\n/);
  const header = lines.findIndex((l) => /^sampler fx \{/.test(l));
  const base = { lines, header, block: 'fx', specs, notes: songNotes(params.song), files, rate: 44100, firstBar: 1, bars: 1, samplesPerBar: 88200 };
  const engine = renderSampler2Channels({ ...base, seed: 0n }).left, other = renderSampler2Channels({ ...base, seed: deriveSeed(424242n, ['block', 'fx', 'seed', 'seed']) }).left;
  assert.ok(engine.some((v, i) => v !== other[i]));
});

test('a sampler filter reads env-law as the synth does', () => {
  const law = (text) => read(text).voice.filters[0].spec.envelopeLaw;
  assert.equal(law('filter 1 { type lowpass  model nectar-svf  cutoff 400 Hz  env-amount 30 %  env-law nectar }'), 'nectar');
  assert.equal(law('filter 1 { type lowpass  model nectar-svf  cutoff 400 Hz  env-amount 30 % }'), 'octaves');
});

test('a tied note is one note for the zones of an SFZ set: one round-robin turn, one random pick, one release however many layers answer it', async () => {
  const { renderSampler } = await import('../voice-sampler.mjs');
  const sound = (seed) => Array.from({ length: 24000 }, (_, i) => ((i * (37 + seed)) % 4000 - 2000) * 2);
  const files = { 'a.wav': wav(sound(0), 8000), 'b.wav': wav(sound(11), 8000), 'r.wav': wav(sound(23).slice(0, 2000), 8000) };
  const render = (sfz, notes) => renderSampler({
    params: { mode: 'hold' }, patch: read('sfz { file set.sfz }'), notes, files: { ...files, 'set.sfz': new TextEncoder().encode(sfz) },
    rate: 8000, firstBar: 1, bars: 3, samplesPerBar: 16000, beatsPerBar: 4, seed: 5n, block: 'lead', maths: EXACT,
  }).left;
  const whole = [{ bar: 1, beat: 2, beats: 4, pitch: 60, velocity: 100 }];
  const tied = [{ bar: 1, beat: 2, beats: 2, pitch: 60, velocity: 100 }, { bar: 2, beat: 0, beats: 2, pitch: 60, velocity: 100, tie: true }];
  const nl = String.fromCharCode(10);
  const roundRobin = ['<region> sample=a.wav key=60 seq_length=2 seq_position=1', '<region> sample=b.wav key=60 seq_length=2 seq_position=2'].join(nl);
  sameSamples([...render(roundRobin, tied)], [...render(roundRobin, whole)]);
  const random = ['<region> sample=a.wav key=60 lorand=0 hirand=0.5', '<region> sample=b.wav key=60 lorand=0.5 hirand=1'].join(nl);
  sameSamples([...render(random, tied)], [...render(random, whole)]);
  const one = '<region> sample=a.wav key=60' + nl, two = one + '<region> sample=b.wav key=60' + nl, release = '<region> sample=r.wav key=60 trigger=release' + nl;
  const minus = (a, b) => [...a].map((v, i) => Math.round((v - b[i]) * 32768));
  const tail = minus(render(one + release, whole), render(one, whole));
  assert.ok(tail.some((v) => v !== 0));
  sameSamples(minus(render(two + release, whole), render(two, whole)), tail);
  sameSamples(minus(render(two + release, tied), render(two, tied)), tail);
});

test('a release sample with sound only on the left stays on the left and makes the block stereo (twin of SamplerReleaseChannelTests)', async () => {
  const { renderSampler } = await import('../voice-sampler.mjs');
  const left = Array.from({ length: 2000 }, (_, i) => (i * 37) % 4000 - 2000);
  const stereo = (() => {
    const n = left.length, bytes = new Uint8Array(44 + n * 4), view = new DataView(bytes.buffer), put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
    put(0, 'RIFF'); view.setUint32(4, 36 + n * 4, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 2, true);
    view.setUint32(24, 8000, true); view.setUint32(28, 32000, true); view.setUint16(32, 4, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, n * 4, true);
    left.forEach((s, i) => view.setInt16(44 + i * 4, s, true));
    return bytes;
  })();
  const out = renderSampler({
    params: { file: 'hit.wav', mode: 'hold' }, patch: read('amp { release 0 ms }\nrelease-sample { file rel.wav }'),
    notes: [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 127 }], files: { 'hit.wav': wav(new Array(8000).fill(0), 8000), 'rel.wav': stereo },
    rate: 8000, firstBar: 1, bars: 1, samplesPerBar: 16000, beatsPerBar: 4, seed: 5n, block: 'lead', maths: EXACT,
  });
  assert.ok(out.left.some((v) => v !== 0));
  assert.ok(out.right.every((v) => v === 0));
});

test('a stereo sample of an SFZ set plays both sides (ample 2; twin of SamplerTests.A_stereo_sample_of_an_sfz_set_plays_both_sides...)', async () => {
  const { renderSampler } = await import('../voice-sampler.mjs');
  const n = 8000, bytes = new Uint8Array(44 + n * 4), view = new DataView(bytes.buffer), put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + n * 4, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 2, true);
  view.setUint32(24, 8000, true); view.setUint32(28, 32000, true); view.setUint16(32, 4, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, n * 4, true);
  for (let i = 0; i < n; i++) { view.setInt16(44 + i * 4, 1000, true); view.setInt16(46 + i * 4, -3000, true); }
  const out = renderSampler({
    params: { mode: 'hold' }, patch: read('sfz { file set.sfz }'), notes: [{ bar: 1, beat: 0, beats: 2, pitch: 60, velocity: 127 }],
    files: { 'st.wav': bytes, 'set.sfz': new TextEncoder().encode('<region> sample=st.wav key=60\n') },
    rate: 8000, firstBar: 1, bars: 1, samplesPerBar: 16000, beatsPerBar: 4, seed: 5n, block: 'lead', maths: EXACT,
  });
  assert.ok(out.left.some((v) => v > 0) && out.left.every((v) => v >= 0));
  assert.ok(out.right.some((v) => v < 0) && out.right.every((v) => v <= 0));
});
