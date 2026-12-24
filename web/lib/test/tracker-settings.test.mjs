// The settings of a tracker block, against the corpus the C# reader has too (tests/Ample.Audio.Tests/TrackerSettingsTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { TempoMode } from '../tracker/model/profile.mjs';
import { optionRulesText } from '../tracker/playing/option-rules.mjs';
import { CONTROL, TrackerControls } from '../tracker-host/controls.mjs';
import { beside, folderOf, samplesOf } from '../tracker-host/paths.mjs';
import { hundredthsOf, readTrackerSettings } from '../tracker-host/settings.mjs';
import { fitRational } from '../tracker-host/tempo.mjs';
import { BAR, clockOf, corpus, loadSong, numbersOf } from './tracker-songs.mjs';

const fraction = (r) => `${r.numerator}/${r.denominator}`;
const FIELDS = {
  sequence: (r) => r.options.sequence, start: (r) => [r.options.startOrder, r.options.startRow], end: (r) => [r.options.endOrder, r.options.endRow],
  repeats: (r) => r.options.repeats, maxFrames: (r) => r.options.maxFrames, tail: (r) => (r.options.tail === 0 ? 'cut' : 'ring'), tailSeconds: (r) => r.options.tailSeconds,
  profile: (r) => r.options.profile, interpolation: (r) => r.options.interpolation, ramping: (r) => r.options.ramping, ticks: (r) => r.options.ticks, separation: (r) => r.options.stereoSeparation,
  seed: (r) => String(r.options.seed), tempoFactor: (r) => fraction(r.options.tempoFactor), pitchFactor: (r) => fraction(r.options.pitchFactor),
  patterns: (r) => r.options.playPatterns, silent: (r) => numbersOf(r.options.silentInstruments), muted: (r) => numbersOf(r.options.mutedChannels),
  solo: (r) => numbersOf(r.options.soloChannels), lanes: (r) => r.options.laneOfChannel, insLanes: (r) => r.options.laneOfInstrument,
  gain: (r) => r.gain, gainCurve: (r) => r.gainText !== null, placement: (r) => r.placement, firstTempo: (r) => r.firstTempo, instrument: (r) => r.instrument,
  controls: (r) => r.controls.map((c) => [c.channel, ['gain', 'pan', 'pitch', 'cutoff'][c.what], c.value, c.text]), plugins: (r) => r.plugins.map((p) => p.slot),
  mono: (r) => r.mono, silentWhenMissing: (r) => r.silentWhenMissing, pluginsOn: (r) => r.pluginsOn,
  problems: (r) => r.problems.map((p) => [p.code, p.parameter]), warnings: (r) => r.warnings.map((p) => p.code),
};

for (const c of corpus('settings.json').cases) {
  test(`F-05 ${c.name}`, () => {
    const block = { params: c.params, sections: c.sections ?? [], notes: c.notes === true };
    const read = readTrackerSettings(block, loadSong(c.module), clockOf(c.tempoMilli, c.beats), c.frames ?? 0, TrackerLimitsK.Default);
    if (!c.expect.problems) assert.deepEqual(read.problems, []);
    for (const [name, wanted] of Object.entries(c.expect)) {
      assert.ok(FIELDS[name], `the corpus has a field this test does not know: ${name}`);
      assert.deepEqual(FIELDS[name](read), wanted, name);
    }
  });
}

test('F-03 a tempo out of reach names the range', () => {
  const read = readTrackerSettings({ params: { tempo: '20' } }, loadSong('two'), clockOf(), 0, TrackerLimitsK.Default);
  assert.match(read.problems[0].message, /125 bpm.*31\.25 to 500 bpm/);
});

test('F-14 ticks of OpenMPT say how far they run ahead, and the modern tempo does not', () => {
  const two = loadSong('two'), params = { ticks: 'openmpt', tempo: 'song' };
  const read = (loaded, own = params) => readTrackerSettings({ params: own }, loaded, clockOf(137_000), 0, TrackerLimitsK.Default);
  const [said, ...more] = read(two).warnings;
  assert.deepEqual([said.code, said.parameter, more.length], ['AMP7117', 'ticks', 0]);
  assert.match(said.message, /0\.09 % ahead/);   // 804 frames of 804.74 a tick
  const modern = { ...two, module: { ...two.module, profile: { ...two.module.profile, tempo: TempoMode.Modern } } };
  assert.deepEqual(read(modern).warnings, []);
  // unset is the identity of before there was a choice, so every take stays
  assert.doesNotMatch(optionRulesText(read(two, {}).options), /ticks/);
  assert.match(optionRulesText(read(two).options), /; ticks 1; /);
});

test('F-05 a fraction over the bound is the nearest one inside it', () => {
  assert.equal(fraction(fitRational(5_000_000_000n, 15_000_000_000n)), '1/3');
  const pi = fitRational(3_141_592_653_590n, 1_000_000_000_000n);
  assert.ok(Math.abs(pi.numerator / pi.denominator - 3.14159265359) < 1e-12);
  assert.equal(fraction(fitRational(1n, 10n ** 12n)), '1/1');
});

test('F-05 hundredths round half away from zero, as the engine', () => {
  const cases = [['1.005', 101], ['-1.005', -101], ['-0.004', 0], ['.5', 50], ['5.', 500], ['12 dB', 1200], ['12 st', null], ['', null], ['1e3', null], ['2000000', null]];
  for (const [text, value] of cases) assert.equal(hundredthsOf(text, 'dB'), value, text);
});

test('N-10 the controls give the core factors, places and cents', () => {
  const values = [
    { channel: 0, what: CONTROL.Pitch, text: null, value: 1250, min: -2400, max: 2400 },
    { channel: 1, what: CONTROL.Gain, text: 'auto(1: 0, 2: -20)', value: 0, min: -6000, max: 1200 },
    { channel: 1, what: CONTROL.Pan, text: null, value: -5000, min: -10000, max: 10000 },
    { channel: 2, what: CONTROL.Pitch, text: null, value: 1250, min: -240000, max: 240000 },
    { channel: 9, what: CONTROL.Gain, text: null, value: 100, min: -6000, max: 1200 },
  ];
  const controls = new TrackerControls(values, 4, clockOf()), got = new Float32Array(3);
  const at = (channel, what, frame) => { controls.fill(channel, what, frame, got); return got[0]; };
  assert.equal(at(0, CONTROL.Pitch, 0), 1250);
  assert.equal(at(2, CONTROL.Pitch, 0), 12.5);
  assert.equal(at(1, CONTROL.Pan, 500), -0.5);
  assert.equal(at(1, CONTROL.Gain, 0), 1);
  assert.equal(at(1, CONTROL.Gain, BAR), Math.fround(0.1));
  controls.offset = BAR;
  assert.equal(at(1, CONTROL.Gain, 0), Math.fround(0.1));
  assert.equal(controls.has(9, CONTROL.Gain), false);
  assert.equal(controls.has(2, CONTROL.Gain), false);
  assert.equal(controls.has(0, CONTROL.Pitch), true);
});

test('F-02 the paths of a tracker stay in the project', () => {
  const cases = [['a/b', 'c.wav', 'a/b/c.wav'], ['a/b', '../c.wav', 'a/c.wav'],
    ['a', '../../c.wav', null], ['', './x//y.wav', 'x/y.wav'], ['a', '/c.wav', null], ['a', 'C:\\c.wav', null], ['', '..', null]];
  for (const [folder, path, wanted] of cases) assert.equal(beside(folder, path), wanted, `${folder} + ${path}`);
  assert.equal(folderOf('a\\b\\c.it'), 'a/b');
  assert.equal(samplesOf('trackers/v1.2/song.it'), 'trackers/v1.2/song-samples');
  assert.equal(samplesOf('trackers/v1.2/song'), 'trackers/v1.2/song-samples');
});
