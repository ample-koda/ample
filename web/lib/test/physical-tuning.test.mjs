// The tuning of the physical block (PhysicalTuning of src/Ample.Language): the word or the version decides, the step from ample 2 writes the legacy word, an
// old song plays the samples of 0.2.2 and an ample 3 block the exact tuning. The pins are the same numbers as tests/Ample.Engine.Tests/PhysicalTuningPinTests.cs
// (the first 16 hex digits of the SHA-256 of the 16-bit samples of the model's tuning case, seed 7), so the C# and this twin give the same samples.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { tuningExact, TUNING_EXACT, TUNING_LEGACY } from '../stk/stk-core.mjs';
import { blockText, withTuning, PHYSICAL_DEFAULTS } from '../physical-stream.mjs';
import { playerOf, renderSongPhysical } from '../physical-song.mjs';
import { synthOneVoices } from '../synth-one.mjs';
import { songNotes } from '../dsp-song-render.mjs';
import { stepParams, TUNING_MODELS } from '../ample-steps.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 44100, BAR = 2 * RATE;
const template = JSON.parse(readFileSync(new URL('../../../spec/templates/physical.json', import.meta.url), 'utf8'));
const defaults = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));

const LEGACY_PINS = {
  stifkarp: '53db623c879c04a0', flute: '15b3bc5796ec96ec', saxofony: '154fa3f9367ad0ad', blowhole: '9a1949ea9e4a37fb', bowed: '3d30ecb7b0cb5873',
  plucked: '405b3d64638d6a23', sitar: '2aa171b58bf2184a', mandolin: 'a6853496e8d74a59', guitar: '8fee31bd7469f30d', percflut: 'b22e32e3c9de5bdf',
};
const EXACT_PINS = {
  stifkarp: 'ca8593d886579987', flute: '106cceaa6afe9354', saxofony: '78f5944d4ec8b53c', blowhole: '4acdbe980ad22352', bowed: '55e281e8003196fb',
  plucked: 'd9a474c719ceb13e', sitar: '4042634f6a66380c', mandolin: '3a5729bf6110c6a5', guitar: 'b1ec4968e78aaaa9', percflut: '82b094bbc1f9dc2f',
};

const notesOf = (model) => (['sitar', 'plucked', 'mandolin', 'guitar', 'stifkarp'].includes(model) ? [36, 48, 60, 72, 84]
  : model === 'flute' ? [55, 60, 69, 76, 84] : [48, 55, 60, 69, 76]);

function pin(model, version, word) {
  const pitches = notesOf(model);
  const text = pitches.map((p, i) => `${i + 1}:0:3:${p}:100`).join(' ');
  const song = `composition "t" { ample ${version}  tempo 120  master-seed 7 }\n\nmidi-clip notes at 1 for ${pitches.length} {\n  notes "${text}"\n}\n`;
  const { voices } = synthOneVoices(songNotes(song), { firstBar: 1, barCount: pitches.length, samplesPerBar: BAR, beatsPerBar: 4, rate: RATE });
  const notes = voices.map((n) => ({ start: n.start, held: n.held, pitch: n.pitch + (n.fine / 100.0), velocity: n.velocity }));
  const written = withTuning(word === undefined ? { model } : { model, tuning: word }, version);
  const length = pitches.length * BAR, pcm = new Int16Array(length);
  const player = playerOf(blockText(written, defaults), notes, { rate: RATE, samplesPerBar: BAR, length, seed: 7n });
  for (let i = 0; i < length; i++) pcm[i] = player.nextSample();
  return createHash('sha256').update(Buffer.from(pcm.buffer)).digest('hex').slice(0, 16);
}

test('the tuning of a physical block follows its line, else its version', () => {
  for (const [written, version, exact] of [[undefined, 1, false], [undefined, 2, false], [undefined, 3, true], ['exact', 2, true], ['"exact"', 1, true],
    ['ample-legacy-v0.2.2', 3, false], ['ample-legacy-v0.2.2  # the old sound', 3, false], ['"ample-legacy-v0.2.2"', 3, false]]) {
    assert.equal(tuningExact(written, version), exact, `${written} ${version}`);
  }
  assert.throws(() => tuningExact(undefined, undefined));
  assert.equal(withTuning({ model: 'plucked' }, 2).tuning, TUNING_LEGACY);
  assert.equal(withTuning({ model: 'plucked' }, 3).tuning, TUNING_EXACT);
  assert.equal(PHYSICAL_DEFAULTS.tuning, defaults.tuning);
});

test('the step from ample 2 writes the legacy word into the models the tuning changes only (PhysicalTuning.KeepLegacy)', () => {
  assert.deepEqual([...TUNING_MODELS].sort(), ['blowhole', 'bowed', 'flute', 'guitar', 'mandolin', 'percflut', 'plucked', 'saxofony', 'sitar', 'stifkarp']);
  assert.equal(stepParams('physical', { model: 'plucked' }, { version: 2 }).tuning, TUNING_LEGACY);
  assert.equal(stepParams('physical', { model: '"flute"' }, { version: 1 }).tuning, TUNING_LEGACY);
  assert.equal(stepParams('physical', { model: 'clarinet' }, { version: 2 }).tuning, undefined);
  assert.equal(stepParams('physical', {}, { version: 2 }).tuning, undefined);
  assert.equal(stepParams('physical', { model: 'sitar', tuning: 'exact' }, { version: 2 }).tuning, 'exact');
  assert.equal(stepParams('physical', { model: 'plucked' }, { version: 3 }).tuning, undefined);
});

test('an old song plays the samples of 0.2.2, an ample 3 block the exact tuning, the same samples as the C# (PhysicalTuningPinTests)', () => {
  for (const model of TUNING_MODELS) {
    assert.equal(pin(model, 2), LEGACY_PINS[model], `${model} ample 2`);
    assert.equal(pin(model, 3, TUNING_LEGACY), LEGACY_PINS[model], `${model} ample 3 with the legacy word`);
    assert.equal(pin(model, 3), EXACT_PINS[model], `${model} ample 3`);
  }
});

test('the song twin reads the version of the song for a block without a tuning line', () => {
  const song = (v, line = '') => `composition "t" { ample ${v}  tempo 120  master-seed 7 }\n\nmidi-clip notes at 1 for 1 {\n  notes "1:0:3:84:100"\n}\n\nphysical fx {\n  model plucked\n${line}}\n`;
  const take = (text) => renderSongPhysical(text, template, RATE, 1).channels[0];
  sameSamples(take(song(2)), take(song(3, '  tuning ample-legacy-v0.2.2\n')), 'ample 2 against ample 3 with the legacy word');
  assert.notDeepEqual(take(song(2)), take(song(3)));
  sameSamples(take(song(3)), take(song(1, '  tuning exact\n')), 'ample 3 against ample 1 with tuning exact');
});
