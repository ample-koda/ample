import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { playParams } from '../drum-grid.mjs';
import { sourcesOf } from '../drum-sources.mjs';
import { kitReference, explicitKit, kitVoiceTexts, kitGainDb } from '../drum-kit-names.mjs';
import { KIT_VOICES, KIT_GAIN_DB } from '../drum-kits-table.mjs';

// The twin of DrumKitCatalog.Reference/Explicit and AmpleVersions.KeepClassicKitNames; the shared cases are spec-tests/kit-names/cases.json
// (tests/Ample.Language.Tests/KitNamesTests.cs reads the same file).
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/kit-names/cases.json', import.meta.url), 'utf8'));

test('the shared cases: kit, name and version of a reference, and its warnings', () => {
  for (const c of corpus.reference) {
    const ref = kitReference(c.value, c.ample);
    assert.equal(ref?.key ?? null, c.key, `${c.value} (ample ${c.ample})`);
    assert.equal(ref?.warnings.length ?? 0, c.warnings, `${c.value}: ${ref?.warnings}`);
    for (const w of ref?.warnings ?? []) assert.match(w, /^AMP1149: kit /);
  }
});

test('the shared cases: an ample 1 value written out for ample 2', () => {
  for (const c of corpus.explicit) assert.equal(explicitKit(c.value, c.ample), c.expected, `${c.value} (ample ${c.ample})`);
});

test('chip has only classic: modern is a warning that names it and plays classic', () => {
  const ref = kitReference('chip modern');
  assert.deepEqual(ref.warnings, ['AMP1149: kit chip: no name "modern" (known: classic); plays classic.']);
  assert.deepEqual(kitVoiceTexts('chip modern'), KIT_VOICES.chip);
});

test('a voice plays its own name and version; the others the kit\'s', () => {
  const classic = kitVoiceTexts('808 classic'), modern = kitVoiceTexts('808'), mixed = kitVoiceTexts('808 classic { crash modern }');
  assert.deepEqual(classic, KIT_VOICES['808']);
  assert.notEqual(modern.crash, classic.crash);
  assert.notEqual(modern.ride, classic.ride);
  assert.deepEqual(Object.keys(mixed), Object.keys(classic));
  for (const voice of Object.keys(classic)) assert.equal(mixed[voice], voice === 'crash' ? modern.crash : classic[voice], voice);
  assert.equal(kitGainDb('808 classic { crash modern }'), KIT_GAIN_DB['808']);
});

test('an ample 1 drums block names the classic kit, an ample 2 or 3 block only writes out the 909, an ample 4 block keeps its kit', () => {
  const rows = [['ample-circuit', 'ample-circuit classic'], ['808', '808 classic'], ['909', '909 classic'], ['chip', 'chip'], ['"808"', '"808 classic"'],
    ['808 modern', '808 modern'], ['samples/808', 'samples/808'], ['pack:big-rusty', 'pack:big-rusty'], ['ample-legacy-v0.1.32', 'ample-legacy-v0.1.32']];
  for (const [kit, expected] of rows) {
    assert.equal(playParams({ kit, pattern: 'crash:x...' }, 1).kit, expected, kit);
    for (const version of [2, 3]) assert.equal(playParams({ kit, pattern: 'crash:x...' }, version).kit, kit === '909' ? '909 modern' : kit, kit);
    assert.equal(playParams({ kit, pattern: 'crash:x...' }, 4).kit, kit, kit);
  }
});

test('fallback and the folders of map are written out too', () => {
  const out = playParams({ kit: 'samples/mine', fallback: '909', map: '"crash:808/crash; ride:samples/x/ride; hat:chip/hat"', pattern: 'crash:x...' }, 1);
  assert.equal(out.fallback, '909 classic');
  assert.equal(out.map, '"crash:808 classic/crash; ride:samples/x/ride; hat:chip/hat"');
  assert.equal(out.kit, 'samples/mine');
});

test('a drum-voice block without sections in an ample 1 song reads the classic kit', () => {
  const song = (v, kit = '808') => `composition "c" { ample ${v}  tempo 120  master-seed 7 }\ndrum-voice k {\n  kit ${kit}\n  pattern "crash:x..."\n}\n`;
  const crash = (v, kit) => sourcesOf(song(v, kit)).voicesOf('synth:k', 'd').get('crash');
  assert.deepEqual(crash(1), crash(2, '808 classic'));
  assert.deepEqual(crash(2, '808 { version 1 }'), crash(2, '808 classic'));
  assert.deepEqual(crash(2), crash(2, '808 modern'));
  assert.notDeepEqual(crash(1), crash(2));
});
