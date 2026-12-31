// A block of an older song that says nothing keeps its sound in the browser: the reading is tested by leaving the word out, not by writing it (a test that writes the word itself passes
// with a reader that never looks at the version). The list of words is that of the build (SoundWords in src/Ample.Language).
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { readFileSync, readdirSync } from 'node:fs';
import { playedParams, stepParams } from '../ample-steps.mjs';
import { limiterAudio } from '../clientside-limiter.mjs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { VOICE_OPTIONS, VOICE_OPTIONS_SINCE, hasVoiceOptions } from '../drum-grid.mjs';
import { truePeakTaps, SOUND_LEGACY } from '../sound-words.mjs';

const root = new URL('../../../', import.meta.url);
const sections = [{ kind: 'detector', name: '', line: 1, params: [{ name: 'true-peak', value: 'on', line: 2 }], sections: [] }];
const node = (params = {}) => ({ tpl: 'limiter', hasSections: true, params });

test('a limiter that does not say the word has the filter of its version', () => {
  for (const [version, taps] of [[1, 16], [2, 16], [3, 16], [4, 32]]) {
    assert.equal(truePeakTaps(playedParams(node(), {}, version)), taps, `ample ${version}`);
    assert.equal(truePeakTaps(stepParams('limiter', {}, { sections: true, version })), taps, `ample ${version}, steps`);
    assert.equal(truePeakTaps(playedParams(node({ 'true-peak-filter': SOUND_LEGACY }), {}, version)), 16, `ample ${version} with the word`);
    assert.equal(truePeakTaps(playedParams(node({ 'true-peak-filter': 'long' }), {}, version)), 32, `ample ${version} with long`);
  }
});

test('a limiter of ample 1 to 3 without the word gives the samples of the one with it', async () => {
  const specs = JSON.parse(readFileSync(new URL('spec/templates/limiter.json', root), 'utf8')).sections;
  const x = Float32Array.from({ length: 6000 }, (_, i) => Math.sin(i * 2.9) * Math.sin(i * 0.004));
  const play = async (written, version) => {
    const params = playedParams(node({ ceiling: '-6 dB', ...written }), {}, version);
    return Array.from((await limiterAudio({ sampleRate: 44100, channels: [x] }, params, undefined, null, 120, 1, { sections, specs })).channels[0]);
  };
  const old = await play({ 'true-peak-filter': SOUND_LEGACY }, 4), now = await play({}, 4);
  assert.notDeepEqual(old, now, 'the two filters give the same sound here: it proves nothing');
  for (const version of [1, 2, 3]) assert.deepEqual(await play({}, version), old, `ample ${version}`);
});

// what the browser does with a word that the steps do not write: it reads the version where it plays the block, or it has no twin of what the word changes
// These 11 words are held by this list, read from the code, and NOT by their sound. Who touches one of them adds a test of the sound without the word (as for the limiter above) and
// takes it off the list where the browser plays it.
const ELSEWHERE = {
  'open-length': 'the bars of a block come from the server',
  'input-place': 'placesSounds and placesKeys of a block come from the server (range-take.mjs); held by its sound in late-block-browser.spec.ts',
  'note-steps': 'exactNoteSteps(params, version)',
  'long-time': 'the step writes it for a long time only (keepDelayTimeLegacy)',
  'long-notes': 'listen-highlight.mjs reads the version of the text',
  'last-notes': 'an instrument that rings on after the last bar has no twin',
  'free-phase': 'freePhaseBar(params, version, origin)',
  'clap-render': 'a CLAP plugin plays on the server',
  'sfz-keys': 'sfzKeyReading(params, version); the step writes it next to an .sfz file',
  'pulse-offset': 'pulseIsCentred(params, version)',
  'voice-peaks': 'keepsVoicePeaks(params, version) in web/lib/drum-kits.mjs',
  'gap-notes': 'gapBars(node, version) and playedNotes; held by their sound in played-notes.test.mjs',
  'tied-notes': 'tiesByPitch(params, version); held by its notes in clip-note-events.test.mjs',
};

test('every word that keeps the sound of ample 3 is written by a step of the browser, or it says who reads the version', () => {
  const folder = new URL('src/Ample.Language/', root);
  const all = readFileSync(new URL('SoundWord.cs', folder), 'utf8').match(/All \{ get; \} = \[([^\]]*)\]/)[1].match(/\w+(?=\.Word)/g);
  assert.ok(all.length >= 16, `only ${all.length} words found`);
  const met = new Set();
  const files = readdirSync(folder).filter((f) => f.endsWith('.cs')).map((f) => readFileSync(new URL(f, folder), 'utf8'));
  for (const name of all) {
    const text = files.find((t) => new RegExp(`(class|record) ${name}\\b`).test(t)), parameter = text.match(/const string Parameter = "([^"]+)"/)[1];
    met.add(parameter);
    const list = text.match(/HashSet<string>\(StringComparer\.Ordinal\)\s*\{([^}]*)\}/);
    if (ELSEWHERE[parameter]) continue;
    assert.ok(list, `${name}: the types of ${parameter} are not found`);
    for (const type of list[1].match(/[\w-]+(?=")/g)) {
      const written = [false, true].some((has) => stepParams(type, {}, { sections: has, version: 3 })?.[parameter] === SOUND_LEGACY);
      assert.ok(written, `a ${type} of ample 3 gets no ${parameter} ${SOUND_LEGACY} in web/lib/ample-steps.mjs`);
      assert.equal([false, true].some((has) => parameter in stepParams(type, {}, { sections: has, version: 4 })), false, `${type} of ample 4 gets ${parameter}`);
    }
  }
  assert.deepEqual(Object.keys(ELSEWHERE).filter((name) => !met.has(name)), [], 'a name in the list that is no word of SoundWords.All');
});

// The build reads a synth or a sampler with a voice option that came with ample 4 (new-note, tuning, ...) as ample 4 in every song (AmpleVersions.OfBlock), so its words are read so too.
// Measured: the build gives `synth` of ample 3 with new-note the same bytes as with pulse-offset none, and other bytes than with the older word.
const specsOf = (type) => JSON.parse(readFileSync(new URL(`spec/templates/${type}.json`, root), 'utf8')).sections;
const NEWER = '  voice { new-note cut }', near = (a, b) => a.every((v, i) => v === b[i]);
const synth = (ample, body, word = '') => renderSynth2Channels({
  lines: [`composition "s" { ample ${ample}  tempo 120 }`, 'synth lead {', ...(word ? [`  ${word}`] : []), ...body, '}'], header: 1, block: 'lead', specs: specsOf('synth'),
  notes: [{ bar: 1, beat: 0, beats: 3, pitch: 57, velocity: 100 }], rate: 22050, firstBar: 1, bars: 1, samplesPerBar: 44100, beatsPerBar: 4, bpm: 120, origin: 4 }).left;

for (const [name, now, body] of [
  ['pulse-offset', 'none', ['  osc 1 { wave pulse  pulse-width 22 % }']],
  ['free-phase', 'song', ['  osc 1 { wave saw }', '  lfo 1 { shape sine  rate 0.3 Hz  retrigger free }', '  mod 1 { from lfo1  to amp.level  amount 80 % }']],
]) {
  test(`${name} without the word: an ample 3 synth has the old reading, and one with a voice option of ample 4 the new one`, () => {
    const old = synth(4, body, `${name} ${SOUND_LEGACY}`);
    assert.ok(!near(old, synth(4, body, `${name} ${now}`)), 'the two readings give the same sound here: it proves nothing');
    assert.ok(near(synth(3, body), old));
    const newer = [NEWER, ...body];
    assert.ok(near(synth(3, newer), synth(3, newer, `${name} ${now}`)));
  });
}

test('sfz-keys and free-phase of a sampler follow the version of the block too', () => {
  const source = readFileSync(new URL('web/lib/clientside-sampler-two.mjs', root), 'utf8');
  for (const reader of ['freePhaseBar', 'sfzKeyReading']) assert.match(source, new RegExp(`${reader}\\(blockParameters\\(lines, header\\), version`));
});

const PLAYERS = ['clientside-preview.js', 'keys-drums.js', 'live-local.js', 'value-audition.js'];

test('every player of a drums block says the version of the block to resolveDrums', () => {
  for (const file of PLAYERS) {
    const calls = readFileSync(new URL(`web/app/${file}`, root), 'utf8').split('\n').filter((line) => /resolveDrums\(/.test(line));
    assert.ok(calls.length > 0, `${file} calls it no more: take it off the list`);
    for (const line of calls) assert.match(line, /drumSong\(|, song\)/, file);
  }
  assert.match(readFileSync(new URL('web/app/drum-song.js', root), 'utf8'), /return \{ text, block: name, version,/);
  // a new player: git looks in its index, one process and no file opened (reading all of web/app took 14 seconds on a Windows PC); a file not added yet is seen by CI
  const named = execFileSync('git', ['grep', '--cached', '-lw', 'resolveDrums', '--', 'web/app'], { cwd: fileURLToPath(root), encoding: 'utf8' }).trim().split('\n');
  const known = [...PLAYERS, 'drum-folders.js', 'drum-song.js'].map((f) => `web/app/${f}`);   // the function itself, and the maker of its song
  assert.deepEqual(named.filter((f) => !known.includes(f)), [], 'a new player of drums: put it in PLAYERS');
});

test('the browser knows the voice options of the build, and since when they count', () => {
  const source = readFileSync(new URL('src/Ample.Language/VoiceOptions.cs', root), 'utf8');
  const names = [...source.match(/HashSet<string> Names = new\(\[([^\]]+)\]/)[1].matchAll(/"([^"]+)"/g)].map((m) => m[1]);
  assert.ok(names.length >= 6, `only ${names.length} names read`);
  assert.deepEqual([...VOICE_OPTIONS].sort(), names.sort());
  assert.equal(VOICE_OPTIONS_SINCE, Number(source.match(/const int Since = (\d+)/)[1]));
  const loop = source.match(/const string SustainLoop = "([^"]+)"/)[1];
  for (const type of ['synth', 'sampler']) {
    for (const name of names) assert.ok(hasVoiceOptions(type, [{ kind: 'voice', params: [{ name }] }]), `${type} ${name}`);
    assert.ok(hasVoiceOptions(type, [{ kind: loop }]), `${type} ${loop}`);
  }
});

// A module is one node in the browser and its sound comes from the server, so no browser reader meets a block with the version of a module file.
test('the blocks of a module are not played by the browser', () => {
  assert.match(readFileSync(new URL('web/app/graph.js', root), 'utf8'), /isModule: true, moduleName: u\.module/);
});
