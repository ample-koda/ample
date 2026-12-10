// play next to zone or sfz sections: the zones play their own files whole, so play does nothing there. An ample 2 song ignores it with the warning AMP2106
// (SamplerVersions.PlayBesideZones); the browser preview ignores it the same way. An ample 1 song keeps reading it as before (ignored, no warning).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { playBesideZones, PLAY_BESIDE_ZONES } from '../voice-sampler-patch.mjs';
import { previewSampler2 } from '../clientside-sampler-two.mjs';
import { sectionsOfText } from '../effect-sections.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;

test('play next to zones or an SFZ file is found in ample 2 only', () => {
  const zones = sectionsOfText('play { reverse on }\nzone 1 { file a.wav }');
  assert.equal(playBesideZones(zones, 2)?.kind, 'play');
  assert.equal(playBesideZones(sectionsOfText('play { fit 1 bar }\nsfz { file kit.sfz }'), 2)?.kind, 'play');
  assert.equal(playBesideZones(zones, 1), null);
  assert.equal(playBesideZones(sectionsOfText('zone 1 { file a.wav }'), 2), null);
  assert.equal(playBesideZones(sectionsOfText('play { reverse on }\nslices { count 4 }'), 2), null);
});

test('the browser preview ignores play next to zones in an ample 2 song and goes on to load the files', async () => {
  const song = (version) => [`composition "x" { ample ${version}  tempo 120  master-seed 1 }`, '', 'sampler fx {', '  play { reverse on }',
    '  zone 1 { file a.wav }', '}'];
  let loads = 0;
  const load = async () => { loads++; throw new Error('not here'); };
  const args = { header: 2, block: 'fx', specs, notes: [], rate: 8000, firstBar: 1, bars: 1, samplesPerBar: 16000, beatsPerBar: 4, load };
  // ample 2: the play section is ignored, so no refusal: the preview loads the file of the zone (the missing file here ends it)
  await assert.rejects(previewSampler2({ ...args, lines: song(2) }), (e) => e.message !== PLAY_BESIDE_ZONES);
  assert.equal(loads, 1);
  // ample 1: no refusal; whatever happens next is the old path (the missing file here)
  await assert.rejects(previewSampler2({ ...args, lines: song(1) }), (e) => e.message !== PLAY_BESIDE_ZONES);
});
