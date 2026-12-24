// Import and export in the browser: the words of the dialogs (spec-tests/tracker-ui/import.json, shared with TrackerExchangeCorpusTests.cs), the files an export makes, the sound
// as a file, and the tracker blocks of a song text in Remix.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { trackerFormats, trackerImport, trackerText } from '../tracker/index.mjs';
import { TrackerFormat, trackerWriteOptions } from '../tracker/model/enums.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { lossCount, lossLine, planExport, TARGETS, writeExport } from '../tracker-host/export-plan.mjs';
import { choicesFor, describeModule, describeSubsong, factsOf, lostText, songAround } from '../tracker-host/import-model.mjs';
import { prepareTracker } from '../tracker-host/prepared.mjs';
import { renderTracker } from '../tracker-host/render.mjs';
import { trackerSoundFiles } from '../tracker-host/sound-file.mjs';
import { findTrackers } from '../../remix/lite-tracker-blocks.mjs';
import { sameSamples } from './sample-compare.mjs';
import { BAR, clockOf, fixtureSample, loadSong } from './tracker-songs.mjs';

const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker-ui/import.json', import.meta.url), 'utf8'));
const FORMATS = ['mod', 's3m', 'xm', 'it', 'mptm'];
const loaded = (name) => { const { module, names } = loadSong(name); return { module, names, missing: [] }; };
const state = (name) => ({ loaded: loaded(name), block: { params: {}, written: {}, sections: [], parts: [], notes: false }, clock: clockOf() });

for (const c of corpus.describe) {
  test(`W-UI-01 the dialog says what a module is: ${c.name}`, () => {
    assert.deepEqual(describeModule(c.file, c.facts), c.lines);
    assert.deepEqual(c.facts.subsongs.map(describeSubsong), c.subsongs);
  });
}

for (const c of corpus.losses) test(`W-UI-52 a loss: ${c.name}`, () => assert.equal(lossLine(c.loss), c.line));

test('W-UI-52 the line above the losses counts what is heard', () => {
  for (const c of corpus.counts) assert.equal(lossCount({ losses: c.losses.map((changesSound) => ({ changesSound })) }), c.text);
});

test('W-UI-04 the facts of a module are those of the Studio', () => {
  for (const c of corpus.facts) {
    const facts = factsOf({ module: loadSong(c.module).module });
    assert.deepEqual([facts.channels, facts.patterns, facts.samples], [c.channels, c.patterns, c.samples]);
    assert.equal(facts.subsongs.length, c.subsongs.length);
    facts.subsongs.forEach(({ seconds, ...rest }, i) => {
      const { seconds: wanted, ...others } = c.subsongs[i];
      assert.ok(Math.abs(seconds - wanted) < 1e-6);
      assert.deepEqual(rest, others);
    });
  }
});

test('W-UI-01 what does not go with a mode is off', () => {
  assert.deepEqual(choicesFor('original', true), { song: true, subsong: true, lanes: true, takeTempo: true, inline: false, flac: false, button: 'Import' });
  assert.deepEqual(choicesFor('edit', false), { song: true, subsong: true, lanes: true, takeTempo: false, inline: true, flac: true, button: 'Import' });
  assert.equal(choicesFor('tracks', true).lanes, false);
  assert.deepEqual(choicesFor('inspect', true), { song: false, subsong: false, lanes: false, takeTempo: false, inline: false, flac: false, button: 'Open' });
  assert.equal(lostText([]), '');
  assert.equal(lostText(['a', 'b']), ' Not taken over: a; b.');
});

test('I-03 a module goes to each format and comes back, or says what it loses', () => {
  const music = loaded('tiny');
  for (const target of FORMATS) {
    const plan = planExport(music, null, 'My song.ampletracker', target);
    assert.deepEqual(plan.refusals, [], target);
    assert.equal(plan.fileName, `My-song.${target}`);
    const [file] = writeExport(music, null, plan), read = trackerFormats.read(file.bytes);
    assert.ok(read.module, target);
    assert.equal(read.module.profile.format, FORMATS.indexOf(target));
    assert.equal(read.module.patterns[0].rows, ['mod', 's3m'].includes(target) ? 64 : 16, target);
  }
});

test('I-04 a plan for other music is refused', () => {
  const music = loaded('tiny'), plan = planExport(music, null, 'tiny', 'it');
  assert.throws(() => writeExport(loaded('two'), null, plan), /AMP7122/);
});

test('I-02 the original is the file itself, and a text has none', () => {
  const music = loaded('tiny'), bytes = Uint8Array.of(1, 2, 3);
  const plan = planExport(music, { bytes, extension: '.it' }, 'trackers/a tune.it', 'original');
  assert.equal(plan.fileName, 'a-tune.it');
  assert.equal(writeExport(music, { bytes, extension: '.it' }, plan)[0].bytes, bytes);
  const none = planExport(music, null, 'tiny', 'original');
  assert.equal(none.refusals.length, 1);
  assert.throws(() => writeExport(music, null, none), /no original file/);
});

test('I-03 the text export has its samples next to it and reads as the same music', () => {
  const music = loaded('tiny'), files = writeExport(music, null, planExport(music, null, 'tiny', 'ampletracker'));
  assert.equal(files[0].path, 'tiny.ampletracker');
  assert.equal(files.length, 4);
  const at = new Map(files.map((f) => [f.path, f.bytes]));
  const again = trackerText.parse(new TextDecoder().decode(files[0].bytes), (path) => (at.has(path) ? { wav: at.get(path), sha256: '' } : fixtureSample(path)));
  assert.ok(again.module, again.issues.map((i) => i.message).join('; '));
  assert.equal(again.module.samples.length, 3);
});

test('a file that is not there stops an export to a module', () => {
  const plan = planExport({ ...loaded('tiny'), missing: [{ sentence: 'Sample 2 is not there.' }] }, null, 'tiny', 'it');
  assert.equal(plan.refusals[0], 'Sample 2 is not there.');
  assert.throws(() => planExport(loaded('tiny'), null, 'tiny', 'ogg'), /There is no export "ogg"/);
  assert.equal(TARGETS.length, 7);
});

async function soundOf(file, floats) {
  const bytes = new Uint8Array(await new Blob(file.parts).arrayBuffer()), view = new DataView(bytes.buffer);
  assert.equal(new TextDecoder().decode(bytes.slice(0, 4)), 'RIFF');
  assert.equal(view.getUint32(4, true), bytes.length - 8);
  assert.equal(view.getUint32(40, true), bytes.length - 44);
  assert.equal(view.getUint16(20, true), floats ? 3 : 1);
  return floats ? new Float32Array(bytes.buffer.slice(44)) : new Int16Array(bytes.buffer.slice(44));
}

test('W-UI-53 the sound is as long as the module, or whole bars', async () => {
  const [exact] = await trackerSoundFiles(state('tiny'), { name: 'tiny' });
  assert.equal(exact.name, 'tiny.wav');
  assert.equal((await soundOf(exact, true)).length, 2 * BAR);
  const slow = { ...state('tiny'), clock: clockOf(100_000) }, bar = clockOf(100_000).samplesPerBar;
  const [bars] = await trackerSoundFiles(slow, { name: 'tiny', wholeBars: true, floats: false });
  assert.equal((await soundOf(bars, false)).length, 2 * bar);
});

test('W-UI-53 the files of the channels add up to the mix', async () => {
  const [mix] = await trackerSoundFiles(state('two'), { name: 'two' }), whole = await soundOf(mix, true);
  assert.ok(whole.some((s) => Math.abs(s) > 0.01), 'the mix is not silent');
  const parts = await trackerSoundFiles(state('two'), { name: 'two', stems: 'channels' });
  assert.deepEqual(parts.map((p) => p.name), ['two channel 01 Lead.wav', 'two channel 02 Bass.wav', 'two channel 03 Drum.wav']);
  const sounds = await Promise.all(parts.map((p) => soundOf(p, true)));
  for (const sound of sounds) assert.ok(sound.some((s) => Math.abs(s) > 0.001), 'no part is silent');
  // the mix is 32-bit float of a sum, so a part can be a rounding apart
  const worst = whole.reduce((most, s, i) => Math.max(most, Math.abs(s - sounds.reduce((sum, one) => sum + one[i], 0))), 0);
  assert.ok(worst < 1e-5, `the sum is ${worst} off`);
});

test('W-UI-53 16 bits are the rounded floats, a half away from zero', async () => {
  const [a] = await trackerSoundFiles(state('tiny'), { name: 'tiny' }), [b] = await trackerSoundFiles(state('tiny'), { name: 'tiny', floats: false });
  const floats = await soundOf(a, true), whole = await soundOf(b, false);
  sameSamples(whole, Int16Array.from(floats, (s) => Math.max(-32768, Math.min(32767, Math.sign(s) * Math.floor(Math.abs(s) * 32768 + 0.5)))));
});

test('W-UI-53 a stopped export makes nothing', async () => {
  const stop = new AbortController();
  await assert.rejects(trackerSoundFiles(state('two'), { name: 'two' }, () => stop.abort(new Error('stop')), stop.signal).then(() => { throw new Error('stop'); }), /stop/);
});

test('a song around a module in Remix has its tempo, its subsong and a master', () => {
  const facts = { title: 'My "tune" {1}', subsongs: [{ bpm: 125, beats: 4 }, { bpm: 142.857142, beats: 3 }] };
  const song = songAround({ title: '2 fast', file: 'trackers/2 fast.it', subsong: 2, facts });
  assert.match(song, /^composition "My tune 1" \{ ample 4 {2}tempo 142\.857 {2}meter 3\/4 {2}master-seed 1 \}\n/);
  const [block] = findTrackers(song);
  assert.equal(block.name, 'fast');
  assert.deepEqual(block.params, { file: 'trackers/2 fast.it', subsong: '1' });
  assert.match(song, /from fast\.audio -> audio/);
  assert.match(songAround({ title: '', file: 'x.it', facts: { title: '', subsongs: [{ bpm: 900, beats: 4 }] } }), /composition "x" \{ ample 4 {2}tempo 300 {2}master-seed 1 \}/);
});

test('the tracker blocks of a song text: settings, sections, places and comments', () => {
  const song = [
    'composition "x" { ample 4  tempo 125 }',
    'tracker "my one" at 1 for 4, 9 for 2 as "end, 3 for 1" {',
    '  file "trackers/a b.it"   # the file', '  gain -3 dB', '  channel 2 {', '    pan 20 %', '  }', '}',
    'tracker inside {', '  source {', '    tracker 1', '    speed 6  tempo 125', '  }', '  mute 2', '}', '# tracker off {', '',
  ].join('\n');
  const [one, two, ...rest] = findTrackers(song);
  assert.equal(rest.length, 0);
  assert.deepEqual([one.name, one.line, one.source, one.parts], ['my one', 1, false, [{ at: 1, length: 4 }, { at: 9, length: 2 }]]);
  assert.equal(one.params.file, 'trackers/a b.it');
  assert.equal(song.slice(one.lines.file.from, one.lines.file.to), '"trackers/a b.it"');
  assert.deepEqual(one.sections, [{ kind: 'channel', label: '2', params: { pan: '20 %' } }]);
  assert.deepEqual([two.name, two.source, two.params], ['inside', true, { mute: '2' }]);
});

test('a tracker block with placements sounds in its player in Remix, and is still between them', () => {
  const [block] = findTrackers('composition "x" { ample 4  tempo 125 }\ntracker t at 5 for 1, 7 for 1 {\n  file two.it\n  placements restart\n}\n');
  const prepared = prepareTracker({ ...block, notes: false }, loaded('two'), clockOf(), 1, null, TrackerLimitsK.Default);
  const [left] = renderTracker(prepared, { frames: 3 * BAR }).mix, loud = (bar) => left.subarray(bar * BAR, (bar + 1) * BAR).some((v) => Math.abs(v) > 0.001);
  assert.deepEqual([loud(0), loud(1), loud(2)], [true, false, true]);
});

test('KM-02 nothing, a parameter alone, a command with 00 and volume 0 are four things', () => {
  const text = 'tracker 1\nformat s3m\npattern 0 rows 64 {\n0 1 C-4 01 ... ...\n1 1 ... .. ... .05\n2 1 ... .. ... G00\n3 1 ... .. v00 ...\n}\n';
  const wordsOf = (m) => [0, 1, 2, 3, 4].map((row) => m.patterns[0].cells[row * m.patterns[0].channels])
    .map((c) => [c.note, c.instrument, c.volumeCommand, c.volume, c.effect, c.param].join(' '));
  const module = trackerText.parse(text, () => null).module, cells = wordsOf(module);
  assert.equal(cells[1], '0 0 0 0 0 5');
  assert.equal(cells[3], '0 0 1 0 0 0');
  assert.equal(cells[4], '0 0 0 0 0 0');
  assert.equal(new Set(cells.slice(1)).size, 4);
  assert.deepEqual(wordsOf(trackerText.parse(trackerImport.toText(module, 'sounds').text, () => null).module), cells);
  const options = trackerWriteOptions(TrackerFormat.S3m), file = trackerFormats.write(module, options, trackerFormats.planWrite(module, options).planId);
  assert.deepEqual(wordsOf(trackerFormats.read(file).module), cells);
});
