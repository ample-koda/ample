import test from 'node:test';
import assert from 'node:assert/strict';
import { CURRENT_AMPLE } from '../drum-kit-names.mjs';
import { CURRENT_VERSION, blockVersion } from '../drum-grid.mjs';
import { MATH_LEGACY, MATH_TYPES, mathIsExact, playedParams, stepParams } from '../ample-steps.mjs';
import { CEILING, KNEE_START, LIMIT_LEGACY, llamaKnee, llamaSettings, llamaVersion, outputStage, renderLlama } from '../clientside-delay-llama.mjs';
import { LlamaStream } from '../llama-stream.mjs';
import { PLATFORM } from '../sample-math.mjs';
import { LITE_AMPLE, songTemplate } from '../../remix/lite-templates.mjs';

// AMPLE 3 in the browser (twin of AmpleVersions, LlamaLimit and DelayLlama.OutputStage; tests/Ample.Language.Tests/AmpleThreeTests.cs)

test('the current version is the same everywhere the browser writes or reads it (ample 4)', () => {
  assert.equal(CURRENT_AMPLE, 4);
  assert.equal(CURRENT_VERSION, CURRENT_AMPLE);
  assert.equal(LITE_AMPLE, CURRENT_AMPLE);
  assert.match(songTemplate('x'), /\{ ample 4 {2}tempo/);
});

test('a block with sections reads as at least ample 2, else as its song', () => {
  assert.equal(blockVersion({ tpl: 'distortion', hasSections: true }, 1), 2);
  assert.equal(blockVersion({ tpl: 'distortion', hasSections: true }, 3), 3);
  assert.equal(blockVersion({ tpl: 'trim', hasSections: true }, 1), 1);
  assert.equal(blockVersion({ tpl: 'delay-llama' }, 2), 2);
});

test('the step from ample 2 writes the knee into every llama, also one that is off; ample 3 and a written limit stay', () => {
  assert.equal(stepParams('delay-llama', { gain: '-6 dB' }, { version: 2 }).limit, LIMIT_LEGACY);
  assert.equal(stepParams('delay-llama', { gain: '-6 dB' }, { version: 1 }).limit, LIMIT_LEGACY);
  assert.equal(stepParams('delay-llama', { enabled: 'off' }, { version: 2 }).limit, LIMIT_LEGACY);
  assert.equal(stepParams('delay-llama', { limit: 'clean' }, { version: 2 }).limit, 'clean');
  assert.equal(stepParams('delay-llama', { gain: '-6 dB' }, { version: 3 }).limit, undefined);
  assert.equal(playedParams({ tpl: 'delay-llama', params: {} }, {}, 2).limit, LIMIT_LEGACY);
  // the ample 1 steps still run only for a block that reads as ample 1
  assert.equal(stepParams('master', {}, { version: 2 }).tail, undefined);
  assert.equal(stepParams('master', {}, { version: 1 }).tail, 'off');
});

test('the limit of a llama follows its line, else its version', () => {
  assert.equal(llamaKnee('', 2), true);
  assert.equal(llamaKnee(undefined, 3), false);
  assert.equal(llamaKnee('"clean"', 1), false);
  assert.equal(llamaKnee('ample-legacy-v0.2.2  # the old sound', 3), true);
  assert.equal(llamaSettings({}, 2).knee, true);
  assert.equal(llamaSettings({}, 3).knee, false);
  assert.throws(() => llamaSettings({}), /version of the block/);
});

// every browser caller reads a llama by its block version (llamaVersion): a component or module file of ample 2 keeps the knee in an ample 3 song, as the build
test('a llama from an ample 2 component or module file plays the knee in an ample 3 song; one of the song plays clean', () => {
  const song = { ample: 3 }, loud = { voice: '50', mouth: '100' };
  const fromComponent = { id: 'llama', template: 'delay-llama', ampleVersion: 2 }, ofTheSong = { id: 'llama', template: 'delay-llama' };
  assert.equal(llamaVersion(fromComponent, song), 2);
  assert.equal(llamaVersion(ofTheSong, song), 3);
  assert.equal(llamaVersion({ tpl: 'delay-llama', ampleVersion: 2 }, song), 2);   // a block of a module file in the song graph
  assert.equal(llamaVersion(undefined, { ample: 2 }), 2);   // no node yet: the song's version
  assert.equal(llamaSettings(loud, llamaVersion(fromComponent, song)).knee, true);
  assert.equal(llamaSettings(loud, llamaVersion(ofTheSong, song)).knee, false);
  assert.equal(llamaSettings({ ...loud, limit: 'clean' }, llamaVersion(fromComponent, song)).knee, false);
});

test('the clean limit stops at -0.5 dBFS, holds its gain and lets go; the knee bends from 0.8', () => {
  const clean = outputStage(false, 22050, PLATFORM);
  assert.deepEqual(clean.next(0.5, -0.5), [0.5, -0.5]);
  assert.ok(Math.abs(clean.next(2, 0)[0] - CEILING) < 1e-12);
  for (let i = 0; i < 1100; i++) clean.next(0.1, 0.1);
  assert.ok(Math.abs(clean.next(0.1, 0.1)[0] - 0.1 * CEILING / 2) < 1e-12);
  const knee = outputStage(true, 22050, PLATFORM);
  assert.equal(knee.next(0.5, 0)[0], 0.5);
  assert.ok(knee.next(1.5, 0)[0] < 1);
  assert.equal(knee.kneePeak, 1.5);
  assert.ok(KNEE_START < CEILING);
});

test('a loud note: the clean render never passes the ceiling, the knee render does reach past it', () => {
  const rate = 22050, notes = [{ start: 0, length: rate, pitch: 96, velocity: 127 }];
  const loud = (knee) => renderLlama(notes, { gainDb: 0, mouth: 1, leveler: 0, knee }, rate, rate, 1).left;
  const peak = (x) => x.reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  assert.ok(peak(loud(false)) <= CEILING + 1e-6, String(peak(loud(false))));
  assert.ok(peak(loud(true)) > CEILING, String(peak(loud(true))));
});

test('the live voice plays the clean limit unless its settings ask for the knee', () => {
  const play = (knee) => {
    const voice = new LlamaStream(22050, 1);
    voice.settings({ gainDb: 12, mouth: 1, leveler: 0, knee });
    voice.noteOn(84, 127, 0);
    const left = new Float32Array(8192), right = new Float32Array(8192);
    voice.render(left, right, 8192, 0);
    return left.reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  };
  assert.ok(play(false) <= CEILING + 1e-6, String(play(false)));
  assert.ok(play(true) > CEILING, String(play(true)));
});

test('2 -> 3: a bass, piano or guitar on a shifted pack or a project folder keeps the old reading of its file names (SetTuning.KeepLegacy)', () => {
  for (const set of ['pack:free/growlybass/sustain', 'pack:free\\GrowlyBass\\sustain', '"samples/growly"  # copy', 'pack:free/black-and-green-guitars/green-electric']) {
    for (const type of ['bass', 'piano', 'guitar']) assert.equal(stepParams(type, { set }, { version: 2 }).tuning, 'ample-legacy-v0.2.2', set);
  }
  for (const set of ['pack:free/meatbass/pizzicato', 'samples/keys.sfz', 'analog-808', undefined]) assert.equal(stepParams('bass', { set }, { version: 2 }).tuning, undefined, String(set));
  assert.equal(stepParams('bass', { set: 'samples/growly', tuning: 'exact' }, { version: 2 }).tuning, 'exact');
  // an ample 3 block gets no word of ample 2; a project folder may be a copy of violin-pizzicato, so the step to ample 4 keeps ample 3's names
  assert.equal(stepParams('bass', { set: 'samples/growly' }, { version: 3 }).tuning, 'ample-legacy-v0.3.0');
  assert.equal(stepParams('bass', { set: 'pack:free/growlybass/sustain' }, { version: 3 }).tuning, undefined);
});

test('drums: humanize on the built-in beats keeps its ample 2 reading through the step (DrumFeel, #2601)', async () => {
  const { stepParams, drumFeelMoves } = await import('../ample-steps.mjs');
  const { builtinDrumSongSupported } = await import('../clientside-drums.mjs');
  const legacy = { kit: 'ample-legacy-v0.1.32', humanize: '40' };
  assert.equal(stepParams('drums', legacy, { version: 2 }).feel, 'ample-legacy-v0.2.2');
  assert.equal(stepParams('drums', legacy, { version: 3 }).feel, undefined);
  assert.equal(stepParams('drums', { kit: '909', humanize: '40' }, { version: 2 }).feel, undefined);
  assert.equal(stepParams('drums', { kit: 'builtin', humanize: '0' }, { version: 2 }).feel, undefined);
  assert.equal(stepParams('drums', { kit: 'builtin', swing: '50' }, { version: 2 }).feel, undefined);
  assert.equal(drumFeelMoves({ feel: '"ample-legacy-v0.2.2"' }), false);
  // the browser plays the beats on the step only: a humanized beat of ample 3 is built by the server, the ample 2 reading stays in the browser
  assert.equal(builtinDrumSongSupported(legacy), false);
  assert.equal(builtinDrumSongSupported({ ...legacy, feel: 'ample-legacy-v0.2.2' }), true);
  assert.equal(builtinDrumSongSupported({ kit: 'ample-legacy-v0.1.32', swing: '50' }), true);
});

test('2 -> 3: a block of the maths types keeps the platform maths of ample 2 through the step; ample 3 and a written word stay (MathReading, #2515)', () => {
  for (const type of MATH_TYPES) assert.equal(stepParams(type, {}, { version: 2, sections: true }).math, MATH_LEGACY, type);
  assert.equal(stepParams('normalize', {}, { version: 3 }).math, undefined);
  assert.equal(stepParams('normalize', { math: 'exact' }, { version: 2, sections: true }).math, 'exact');
  assert.equal(stepParams('volume', {}, { version: 2, sections: true }).math, undefined);
  assert.equal(mathIsExact({}), true);
  assert.equal(mathIsExact({ math: MATH_LEGACY }), false);
});
